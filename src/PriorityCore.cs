using System;
using System.Collections.Generic;

namespace DspPowerPriority
{
    /// <summary>Stable facility kind. Numeric values are part of the save format.</summary>
    public enum FacilityKind : byte
    {
        Generator = 1,
        Exchanger = 2
    }

    /// <summary>Describes one facility to the simulation-independent priority planner.</summary>
    public struct FacilitySnapshot
    {
        public int ComponentId;
        public int EntityId;
        public int ProtoId;
        public int NetworkId;
        public long Capacity;
        public FacilityKind Kind;
        public bool ProducesRayPower;
        public int Priority;
    }

    public struct PriorityChange
    {
        public int PlanetId;
        public FacilityKind Kind;
        public int EntityId;
        public int OldPriority;
        public int NewPriority;
        public bool HadOverride;
    }

    /// <summary>
    /// Demand-first, capacity-proportional dispatch for one network and one stage.
    /// Lower integer values run first. No Unity dependencies.
    /// </summary>
    public sealed class PriorityPlanner
    {
        private readonly struct Bucket : IComparable<Bucket>
        {
            public readonly int Priority;
            public readonly long Capacity;

            public Bucket(int priority, long capacity)
            {
                Priority = priority;
                Capacity = capacity;
            }

            public int CompareTo(Bucket other)
            {
                return Priority.CompareTo(other.Priority);
            }
        }

        private readonly List<Bucket> buckets = new List<Bucket>(64);
        private readonly Dictionary<int, long> capacityByPriority = new Dictionary<int, long>(64);
        private readonly Dictionary<int, double> ratios = new Dictionary<int, double>(64);
        private long pendingDemand;

        public PriorityPlanner(Dictionary<long, int> ignored = null)
        {
        }

        public long PendingDemand
        {
            get { return pendingDemand; }
            set { pendingDemand = value > 0 ? value : 0; }
        }

        public void Prepare(IList<FacilitySnapshot> facilities, int count)
        {
            buckets.Clear();
            capacityByPriority.Clear();
            ratios.Clear();
            if (facilities == null || count <= 0) return;

            for (int i = 0; i < count; i++)
            {
                FacilitySnapshot f = facilities[i];
                if (f.Capacity <= 0) continue;
                long old;
                capacityByPriority.TryGetValue(f.Priority, out old);
                long sum = old > long.MaxValue - f.Capacity ? long.MaxValue : old + f.Capacity;
                capacityByPriority[f.Priority] = sum;
            }
            foreach (var kv in capacityByPriority) buckets.Add(new Bucket(kv.Key, kv.Value));
            buckets.Sort();
        }

        /// <summary>Computes all bucket ratios for the demand at this dispatch stage.</summary>
        public void SetDemand(long demand)
        {
            pendingDemand = demand > 0 ? demand : 0;
            ratios.Clear();
            long remaining = pendingDemand;
            for (int i = 0; i < buckets.Count; i++)
            {
                Bucket b = buckets[i];
                double ratio;
                if (remaining <= 0 || b.Capacity <= 0) ratio = 0;
                else if (remaining >= b.Capacity)
                {
                    ratio = 1.0;
                    remaining -= b.Capacity;
                }
                else
                {
                    ratio = (double)remaining / b.Capacity;
                    remaining = 0;
                }
                ratios[b.Priority] = ratio;
            }
        }

        public double GetRatio(int priority, long capacity)
        {
            if (capacity <= 0 || pendingDemand <= 0) return 0;
            double ratio;
            return ratios.TryGetValue(priority, out ratio) ? Math.Max(0.0, Math.Min(1.0, ratio)) : 0;
        }
    }

    public static class PriorityData
    {
        public const int CurrentSaveVersion = 1;
        public const int DefaultPriority = 0;

        public static long MakeKey(FacilityKind kind, int entityId)
        {
            // Entity ids and prototype ids are positive ints. Widen before shifting so
            // generator/exchanger keys can never collide at the sign bit.
            return ((long)(byte)kind << 32) ^ (uint)entityId;
        }

        public static bool TryParse(string text, out int value)
        {
            value = 0;
            if (text == null) return false;
            text = text.Trim();
            if (text.Length == 0) return false;
            return int.TryParse(text, System.Globalization.NumberStyles.Integer,
                System.Globalization.CultureInfo.InvariantCulture, out value);
        }

        public static string Format(int value)
        {
            return value.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
    }
}
