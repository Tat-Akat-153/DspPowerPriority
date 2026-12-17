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
        private readonly Dictionary<int, int> priorityIndexes = new Dictionary<int, int>(32);
        private readonly Dictionary<int, long> remainingCapacity = new Dictionary<int, long>(32);
        private long[] segmentTree = new long[64];
        private int segmentBase;

        public PriorityPlanner(Dictionary<long, int> ignored = null)
        {
        }

        public void Prepare(IList<FacilitySnapshot> facilities, int count)
        {
            sortedPriorities.Clear();
            priorityIndexes.Clear();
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
            segmentBase = 1;
            while (segmentBase < sortedPriorities.Count) segmentBase <<= 1;
            int treeSize = segmentBase << 1;
            if (segmentTree.Length < treeSize) segmentTree = new long[treeSize];
            else Array.Clear(segmentTree, 0, treeSize);
            for (int i = 0; i < sortedPriorities.Count; i++)
            {
                priorityIndexes[sortedPriorities[i]] = i;
                segmentTree[segmentBase + i] = remainingCapacity[sortedPriorities[i]];
            }
            for (int i = segmentBase - 1; i > 0; i--)
                segmentTree[i] = SaturatingAdd(segmentTree[i << 1], segmentTree[i << 1 | 1]);
        }

        private long QueryHigherCapacity(int priorityIndex)
        {
            // Sum leaves [0, priorityIndex), i.e. strictly higher priority values.
            long sum = 0;
            int left = segmentBase;
            int right = segmentBase + priorityIndex;
            while (left < right)
            {
                if ((left & 1) != 0) sum = SaturatingAdd(sum, segmentTree[left++]);
                if ((right & 1) != 0) sum = SaturatingAdd(sum, segmentTree[--right]);
                left >>= 1;
                right >>= 1;
            }
            return sum;
        }

        private void UpdateBucket(int priorityIndex, long value)
        {
            int node = segmentBase + priorityIndex;
            segmentTree[node] = Math.Max(0, value);
            for (node >>= 1; node > 0; node >>= 1)
                segmentTree[node] = SaturatingAdd(segmentTree[node << 1], segmentTree[node << 1 | 1]);
        }

        private static long SaturatingAdd(long a, long b)
        {
            if (a <= 0 || b <= 0) return Math.Max(0, a + b);
            return a > long.MaxValue - b ? long.MaxValue : a + b;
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

            int priorityIndex;
            if (!priorityIndexes.TryGetValue(priority, out priorityIndex)) priorityIndex = 0;
            long higherCapacity = QueryHigherCapacity(priorityIndex);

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
            int index;
            if (priorityIndexes.TryGetValue(priority, out index)) UpdateBucket(index, next);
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
