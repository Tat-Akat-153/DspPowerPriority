using System;
using System.Collections.Generic;

namespace DspPowerPriority
{
    internal sealed class DispatchState
    {
        public PowerSystem PowerSystem;
        public int NetworkId = -1;
        public long Demand;
        public bool Prepared;
        public readonly List<FacilitySnapshot> Facilities = new List<FacilitySnapshot>(256);
        public PriorityPlanner Planner;

        public void Begin(PowerSystem ps)
        {
            PowerSystem = ps;
            NetworkId = -1;
            Demand = 0;
            Prepared = false;
            Facilities.Clear();
            Planner = null;
        }
    }

    internal static class DispatchContext
    {
        [ThreadStatic] private static DispatchState current;

        public static DispatchState Current
        {
            get
            {
                if (current == null) current = new DispatchState();
                return current;
            }
        }

        public static void BeginTick(PowerSystem ps)
        {
            Current.Begin(ps);
        }

        /// <summary>
        /// Initializes the single cross-kind plan at the first active exchanger.
        /// The demand is vanilla's remaining allocation budget before any exchanger
        /// is paid. Later generator calls deliberately reuse these ratios: execution
        /// order inside GameTick must not override the user's cross-kind priorities.
        /// </summary>
        public static void BeginExchangers(PowerSystem ps, ref PowerExchangerComponent e, long demand)
        {
            BeginNetwork(ps, e.networkId, demand);
        }

        /// <summary>Initializes the plan for networks without active exchangers.</summary>
        public static void BeginGenerators(PowerSystem ps, ref PowerGeneratorComponent g, long remainingDemand)
        {
            BeginNetwork(ps, g.networkId, remainingDemand);
        }

        private static void BeginNetwork(PowerSystem ps, int networkId, long demand)
        {
            DispatchState s = Current;
            if (s.PowerSystem != ps)
            {
                s.Begin(ps);
            }
            if (s.Prepared && s.NetworkId == networkId) return;
            s.NetworkId = networkId;
            s.Demand = demand > 0 ? demand : 0;
            s.Prepared = false;
            s.Planner = null;
            s.Facilities.Clear();
        }

        public static double GetGeneratorRatio(double vanillaRatio, PowerSystem ps, ref PowerGeneratorComponent g, long remainingDemand)
        {
            return GetRatio(vanillaRatio, ps, g.entityId, g.networkId, g.capacityCurrentTick, FacilityKind.Generator, remainingDemand);
        }

        public static double GetExchangerRatio(double vanillaRatio, PowerSystem ps, ref PowerExchangerComponent e, long remainingDemand)
        {
            return GetRatio(vanillaRatio, ps, e.entityId, e.networkId, e.capsCurrentTick, FacilityKind.Exchanger, remainingDemand);
        }

        private static double GetRatio(double vanillaRatio, PowerSystem ps, int entityId,
            int networkId, long capacity, FacilityKind kind, long remainingDemand)
        {
            DispatchState s = Current;
            if (!Plugin.DispatchPatchHealthy || !Plugin.ModEnabled || capacity <= 0) return vanillaRatio;
            try
            {
                // PowerSystem.GameTick may dispatch networks on worker threads.
                // ThreadStatic state starts empty there, so initialize lazily
                // instead of requiring the main-thread prefix to have run.
                if (s.PowerSystem != ps) s.Begin(ps);
                EnsurePrepared(ps, networkId);
                if (!s.Prepared || s.Planner == null) return vanillaRatio;
                int planetId = ps.factory != null ? ps.factory.planetId : (ps.planet != null ? ps.planet.id : 0);
                int protoId = GetProtoId(ps, entityId);
                int priority = Plugin.Store.Get(planetId, kind, entityId, protoId);
                return s.Planner.GetRatioAndConsume(priority, capacity, remainingDemand);
            }
            catch (Exception ex)
            {
                Plugin.LogWarning("Priority ratio fallback: " + ex.Message);
                return vanillaRatio;
            }
        }

        private static int GetProtoId(PowerSystem ps, int entityId)
        {
            if (ps.factory != null && ps.factory.entityPool != null && entityId > 0 && entityId < ps.factory.entityPool.Length)
                return ps.factory.entityPool[entityId].protoId;
            return 0;
        }

        private static void EnsurePrepared(PowerSystem ps, int networkId)
        {
            DispatchState s = Current;
            if (s.Prepared && s.NetworkId == networkId) return;
            s.Facilities.Clear();
            PowerNetwork network = networkId > 0 && networkId < ps.netPool.Length ? ps.netPool[networkId] : null;
            if (network == null || network.id != networkId) { s.Prepared = false; return; }
            int planetId = ps.factory != null ? ps.factory.planetId : (ps.planet != null ? ps.planet.id : 0);

            List<int> exchangers = network.exchangers;
            for (int i = 0; i < exchangers.Count; i++)
            {
                int id = exchangers[i];
                if (id <= 0 || id >= ps.excPool.Length) continue;
                ref PowerExchangerComponent e = ref ps.excPool[id];
                if (e.id == id && e.state <= -1f && e.capsCurrentTick > 0)
                    Add(s, ps, planetId, e.entityId, id, e.networkId, e.capsCurrentTick, FacilityKind.Exchanger);
            }

            List<int> generators = network.generators;
            for (int i = 0; i < generators.Count; i++)
            {
                int id = generators[i];
                if (id <= 0 || id >= ps.genPool.Length) continue;
                ref PowerGeneratorComponent g = ref ps.genPool[id];
                // productId != 0 units use a separate special-production path and
                // do not enter vanilla's final GenEnergyByFuel allocation block.
                if (g.id == id && g.productId == 0 && g.capacityCurrentTick > 0 && HasUsableFuel(ref g))
                    Add(s, ps, planetId, g.entityId, id, g.networkId, g.capacityCurrentTick, FacilityKind.Generator);
            }

            s.Planner = new PriorityPlanner();
            s.Planner.Prepare(s.Facilities, s.Facilities.Count);
            s.NetworkId = networkId;
            s.Prepared = true;
        }

        private static bool HasUsableFuel(ref PowerGeneratorComponent g)
        {
            // fuelMask == 0 marks renewable / ray-receiver style generators.
            if (g.fuelMask <= 0) return true;
            return g.fuelCount > 0 || g.fuelId > 0 || g.curFuelId > 0 || g.fuelEnergy > 0;
        }

        private static void Add(DispatchState s, PowerSystem ps, int planetId, int entityId,
            int componentId, int networkId, long capacity, FacilityKind kind)
        {
            int protoId = GetProtoId(ps, entityId);
            int priority = Plugin.Store.Get(planetId, kind, entityId, protoId);
            s.Facilities.Add(new FacilitySnapshot
            {
                ComponentId = componentId,
                EntityId = entityId,
                ProtoId = protoId,
                NetworkId = networkId,
                Capacity = capacity,
                Kind = kind,
                Priority = priority
            });
        }
    }
}
