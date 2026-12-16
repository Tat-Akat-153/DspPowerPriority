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
    /// Dynamic remaining-capacity planner for one network. Lower signed integers
    /// run first. At each facility it reserves capacity for unprocessed higher-
    /// priority facilities, then shares the available budget within its own
    /// priority bucket. This works even though vanilla always visits exchangers
    /// before generators, regardless of the user's cross-kind ordering.
    /// </summary>
    public sealed class PriorityPlanner
    {
        private readonly List<int> sortedPriorities = new List<int>(32);
        private readonly Dictionary<int, long> remainingCapacity = new Dictionary<int, long>(32);

        public PriorityPlanner(Dictionary<long, int> ignored = null)
        {
        }

        public void Prepare(IList<FacilitySnapshot> facilities, int count)
        {
            sortedPriorities.Clear();
            remainingCapacity.Clear();
            if (facilities == null || count <= 0) return;

            var totals = new Dictionary<int, long>(32);
            for (int i = 0; i < count; i++)
            {
                FacilitySnapshot f = facilities[i];
                if (f.Capacity <= 0) continue;
                long old;
                totals.TryGetValue(f.Priority, out old);
                long sum = old > long.MaxValue - f.Capacity ? long.MaxValue : old + f.Capacity;
                totals[f.Priority] = sum;
            }
            foreach (var kv in totals)
            {
                sortedPriorities.Add(kv.Key);
                remainingCapacity[kv.Key] = kv.Value;
            }
            sortedPriorities.Sort();
        }

        /// <summary>
        /// Returns the current facility's ratio and removes its capacity from the
        /// unprocessed set. <paramref name="remainingDemand"/> is vanilla's live
        /// allocation budget immediately before this facility is paid, so actual
        /// shortfalls (empty batteries, fuel changes, etc.) are compensated by
        /// later facilities.
        /// </summary>
        public double GetRatioAndConsume(int priority, long facilityCapacity, long remainingDemand)
        {
            if (facilityCapacity <= 0 || remainingDemand <= 0)
            {
                Consume(priority, facilityCapacity);
                return 0;
            }

            long higherCapacity = 0;
            for (int i = 0; i < sortedPriorities.Count; i++)
            {
                int p = sortedPriorities[i];
                if (p >= priority) break;
                long c;
                if (remainingCapacity.TryGetValue(p, out c) && c > 0)
                    higherCapacity = higherCapacity > long.MaxValue - c ? long.MaxValue : higherCapacity + c;
            }

            long available = remainingDemand > higherCapacity ? remainingDemand - higherCapacity : 0;
            long sameCapacity;
            if (!remainingCapacity.TryGetValue(priority, out sameCapacity) || sameCapacity <= 0)
                sameCapacity = facilityCapacity;

            double ratio;
            if (available <= 0) ratio = 0;
            else if (available >= sameCapacity) ratio = 1.0;
            else ratio = Math.Max(0.0, Math.Min(1.0, (double)available / sameCapacity));

            Consume(priority, facilityCapacity);
            return ratio;
        }

        private void Consume(int priority, long capacity)
        {
            if (capacity <= 0) return;
            long current;
            if (!remainingCapacity.TryGetValue(priority, out current)) current = capacity;
            long next = current > capacity ? current - capacity : 0;
            remainingCapacity[priority] = next;
        }
    }

    public static class PriorityData
    {
        public const int CurrentSaveVersion = 1;
        public const int DefaultPriority = 0;

        public static long MakeKey(FacilityKind kind, int entityId)
        {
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
