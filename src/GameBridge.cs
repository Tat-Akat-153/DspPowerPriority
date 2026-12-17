using System;
using System.Collections.Generic;
using UnityEngine;

namespace DspPowerPriority
{
    /// <summary>All direct game-object access is concentrated here.</summary>
    public static class GameBridge
    {
        public static bool GameReady
        {
            get
            {
                try
                {
                    return GameMain.data != null && GameMain.localPlanet != null &&
                           GameMain.localPlanet.factory != null && GameMain.localPlanet.factory.powerSystem != null;
                }
                catch { return false; }
            }
        }

        public static int LocalPlanetId
        {
            get
            {
                try { return GameMain.localPlanet != null ? GameMain.localPlanet.id : 0; }
                catch { return 0; }
            }
        }

        public static string LocalPlanetName
        {
            get
            {
                try
                {
                    PlanetData p = GameMain.localPlanet;
                    if (p == null) return "";
                    if (!string.IsNullOrEmpty(p.overrideName)) return p.overrideName;
                    return p.name ?? ("Planet " + p.id);
                }
                catch { return ""; }
            }
        }

        public static PlanetFactory LocalFactory
        {
            get
            {
                try { return GameMain.localPlanet != null ? GameMain.localPlanet.factory : null; }
                catch { return null; }
            }
        }

        public static string GetProtoName(int protoId)
        {
            try
            {
                ItemProto proto = LDB.items.Select(protoId);
                if (proto != null)
                {
                    if (!string.IsNullOrEmpty(proto.name)) return proto.name;
                    if (!string.IsNullOrEmpty(proto.Name)) return proto.Name;
                }
            }
            catch { }
            return "ID " + protoId;
        }

        public static int GetEntityProtoId(PlanetFactory factory, int entityId)
        {
            if (factory == null || factory.entityPool == null || entityId <= 0 || entityId >= factory.entityPool.Length) return 0;
            return factory.entityPool[entityId].protoId;
        }

        public static bool TryGetSelectedGenerator(out FacilityRef facility)
        {
            facility = default(FacilityRef);
            try
            {
                UIRoot root = UIRoot.instance;
                if (root == null || root.uiGame == null || root.uiGame.generatorWindow == null) return false;
                UIPowerGeneratorWindow w = root.uiGame.generatorWindow;
                if (!w.active || w.generatorId <= 0 || w.powerSystem == null) return false;
                int id = w.generatorId;
                PowerGeneratorComponent[] pool = w.powerSystem.genPool;
                if (id <= 0 || id >= pool.Length || pool[id].id != id || pool[id].entityId <= 0) return false;
                ref PowerGeneratorComponent g = ref pool[id];
                facility = CreateGenerator(w.factory, w.powerSystem, id, ref g);
                return true;
            }
            catch { return false; }
        }

        public static bool TryGetSelectedExchanger(out FacilityRef facility)
        {
            facility = default(FacilityRef);
            try
            {
                UIRoot root = UIRoot.instance;
                if (root == null || root.uiGame == null || root.uiGame.exchangerWindow == null) return false;
                UIPowerExchangerWindow w = root.uiGame.exchangerWindow;
                if (!w.active || w.exchangerId <= 0 || w.powerSystem == null) return false;
                int id = w.exchangerId;
                PowerExchangerComponent[] pool = w.powerSystem.excPool;
                if (id <= 0 || id >= pool.Length || pool[id].id != id || pool[id].entityId <= 0) return false;
                ref PowerExchangerComponent e = ref pool[id];
                facility = CreateExchanger(w.factory, w.powerSystem, id, ref e);
                return true;
            }
            catch { return false; }
        }

        private static FacilityRef CreateGenerator(PlanetFactory factory, PowerSystem ps, int id, ref PowerGeneratorComponent g)
        {
            int planetId = factory != null ? factory.planetId : (ps.planet != null ? ps.planet.id : 0);
            int protoId = GetEntityProtoId(factory, g.entityId);
            return new FacilityRef
            {
                PlanetId = planetId,
                EntityId = g.entityId,
                ComponentId = id,
                ProtoId = protoId,
                NetworkId = g.networkId,
                Kind = FacilityKind.Generator,
                Name = GetProtoName(protoId),
                Capacity = g.capacityCurrentTick,
                Priority = Plugin.Store.Get(planetId, FacilityKind.Generator, g.entityId, protoId)
            };
        }

        private static FacilityRef CreateExchanger(PlanetFactory factory, PowerSystem ps, int id, ref PowerExchangerComponent e)
        {
            int planetId = factory != null ? factory.planetId : (ps.planet != null ? ps.planet.id : 0);
            int protoId = GetEntityProtoId(factory, e.entityId);
            return new FacilityRef
            {
                PlanetId = planetId,
                EntityId = e.entityId,
                ComponentId = id,
                ProtoId = protoId,
                NetworkId = e.networkId,
                Kind = FacilityKind.Exchanger,
                Name = GetProtoName(protoId),
                Capacity = e.capsCurrentTick,
                Priority = Plugin.Store.Get(planetId, FacilityKind.Exchanger, e.entityId, protoId)
            };
        }

        public static List<FacilityRef> ScanLocalPlanet(bool includeZeroCapacity)
        {
            List<FacilityRef> result = new List<FacilityRef>(256);
            PlanetFactory factory = LocalFactory;
            if (factory == null || factory.powerSystem == null) return result;
            PowerSystem ps = factory.powerSystem;
            int planetId = factory.planetId;
            for (int i = 1; i < ps.genCursor; i++)
            {
                if (i >= ps.genPool.Length) break;
                ref PowerGeneratorComponent g = ref ps.genPool[i];
                if (g.id != i || g.entityId <= 0) continue;
                if (!includeZeroCapacity && g.capacityCurrentTick <= 0) continue;
                result.Add(CreateGenerator(factory, ps, i, ref g));
            }
            for (int i = 1; i < ps.excCursor; i++)
            {
                if (i >= ps.excPool.Length) break;
                ref PowerExchangerComponent e = ref ps.excPool[i];
                if (e.id != i || e.entityId <= 0) continue;
                if (!includeZeroCapacity && e.capsCurrentTick <= 0) continue;
                result.Add(CreateExchanger(factory, ps, i, ref e));
            }
            return result;
        }

        public static string FormatPower(long energyPerTick)
        {
            // Power component capacities use the game's internal milli-kW-like
            // integer scale. Vanilla's generator window divides by 5 and then
            // formats kW; keep the same display convention.
            double watts = energyPerTick / 5.0;
            if (Math.Abs(watts) >= 1e9) return (watts / 1e9).ToString("0.##") + " GW";
            if (Math.Abs(watts) >= 1e6) return (watts / 1e6).ToString("0.##") + " MW";
            if (Math.Abs(watts) >= 1e3) return (watts / 1e3).ToString("0.##") + " kW";
            return watts.ToString("0") + " W";
        }

        public static bool IsPointerOverPriorityUI()
        {
            try { return PriorityUI.Instance != null && PriorityUI.Instance.IsPointerOverWindow; }
            catch { return false; }
        }
    }
}
