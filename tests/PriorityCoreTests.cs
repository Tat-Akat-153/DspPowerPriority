using System;
using System.Collections.Generic;
using System.IO;
using DspPowerPriority;

internal static class PriorityCoreTests
{
    private static int failures;

    private static void Main()
    {
        ParseTests();
        DispatchTests();
        KeyTests();
        SaveRoundTripTests();
        Console.WriteLine(failures == 0 ? "ALL CORE TESTS PASSED" : failures + " TEST(S) FAILED");
        Environment.Exit(failures == 0 ? 0 : 1);
    }

    private static void ParseTests()
    {
        Eq(0, Parse("0"), "zero");
        Eq(-1, Parse("-1"), "negative");
        Eq(int.MaxValue, Parse("2147483647"), "int max");
        Eq(int.MinValue, Parse("-2147483648"), "int min");
        Check(!PriorityData.TryParse("2147483648", out _), "overflow rejected");
        Check(!PriorityData.TryParse("1.5", out _), "decimal rejected");
        Check(!PriorityData.TryParse("", out _), "empty rejected");
        Eq(42, Parse("  +42  "), "whitespace/plus");
    }

    private static int Parse(string s)
    {
        Check(PriorityData.TryParse(s, out int v), "parse " + s);
        return v;
    }

    private sealed class Plant
    {
        public int Id;
        public long Capacity;
        public int Priority;
        public long Output;
        public long ActualCapacity = -1;
    }

    private static void DispatchTests()
    {
        // Vanilla visits exchangers first (id 201), then generators 101/102.
        // Exchanger priority -1, generators 0, demand 4500: exchanger 3000,
        // then 1500 shared by the two generators at a common 0.5 ratio.
        var plants = new List<Plant>
        {
            new Plant { Id = 201, Capacity = 3000, Priority = -1 },
            new Plant { Id = 101, Capacity = 1000, Priority = 0 },
            new Plant { Id = 102, Capacity = 2000, Priority = 0 }
        };
        long remaining = RunGrid(plants, 4500);
        Eq(0L, remaining, "grid fully supplied 4500");
        Near(3000, plants[0].Output, "exchanger output 3000");
        Near(500, plants[1].Output, "gen1 output 500");
        Near(1000, plants[2].Output, "gen2 output 1000");

        // Generators have higher priority (-10) than exchanger (10). Even though
        // the exchanger is visited first, it must reserve generator capacity.
        plants = new List<Plant>
        {
            new Plant { Id = 201, Capacity = 3000, Priority = 10 },
            new Plant { Id = 101, Capacity = 1000, Priority = -10 },
            new Plant { Id = 102, Capacity = 2000, Priority = -10 }
        };
        remaining = RunGrid(plants, 3000);
        Near(0, plants[0].Output, "low-priority exchanger waits when demand fits priority capacity");
        Near(1000, plants[1].Output, "priority gen1 full at 3000");
        Near(2000, plants[2].Output, "priority gen2 full at 3000");

        remaining = RunGrid(plants, 3500);
        Eq(0L, remaining, "cross-kind grid supplied");
        Near(500, plants[0].Output, "low-priority exchanger takes residual 500");
        Near(1000, plants[1].Output, "priority gen1 full");
        Near(2000, plants[2].Output, "priority gen2 full");

        // Demand 5000: high-priority generators supply 3000, exchanger supplies
        // only the remaining 2000 despite being processed first.
        remaining = RunGrid(plants, 5000);
        Near(2000, plants[0].Output, "exchanger gets residual 2000");
        Near(1000, plants[1].Output, "priority gen1 full at 5000");
        Near(2000, plants[2].Output, "priority gen2 full at 5000");

        // Extreme signed priorities sort correctly.
        plants = new List<Plant>
        {
            new Plant { Id = 201, Capacity = 1000, Priority = int.MaxValue },
            new Plant { Id = 101, Capacity = 2000, Priority = int.MinValue }
        };
        RunGrid(plants, 1000);
        Near(0, plants[0].Output, "int max waits");
        Near(1000, plants[1].Output, "int min supplies");

        // Actual shortfall: exchanger was expected to supply 2000 but can only
        // output 500. The later generator must compensate using live remaining
        // demand instead of sticking to a stale precomputed ratio.
        plants = new List<Plant>
        {
            new Plant { Id = 201, Capacity = 2000, Priority = -1, ActualCapacity = 500 },
            new Plant { Id = 101, Capacity = 4000, Priority = 0 }
        };
        remaining = RunGrid(plants, 4000);
        Eq(0L, remaining, "shortfall compensated by later generator");
        Near(500, plants[0].Output, "exchanger actual output 500");
        Near(3500, plants[1].Output, "generator compensates 3500");

        // No capacity means zero ratio and no NaN.
        var p = new PriorityPlanner();
        p.Prepare(new List<FacilitySnapshot>(), 0);
        Near(0, p.GetRatioAndConsume(0, 0, 100), "zero capacity");

        // Very large capacities must not overflow aggregation.
        var huge = new List<FacilitySnapshot>
        {
            F(1, 1, long.MaxValue / 2, FacilityKind.Generator, 0),
            F(2, 2, long.MaxValue / 2, FacilityKind.Generator, 0)
        };
        p.Prepare(huge, 2);
        Near(1.0, p.GetRatioAndConsume(0, long.MaxValue / 2, long.MaxValue), "large capacities no overflow");

        RandomizedOrderTests();
        ManyPriorityPerformanceTest();
    }

    private static void RandomizedOrderTests()
    {
        var random = new Random(15301217);
        for (int trial = 0; trial < 300; trial++)
        {
            int n = 2 + random.Next(14);
            var plants = new List<Plant>(n);
            var snapshots = new List<FacilitySnapshot>(n);
            for (int i = 0; i < n; i++)
            {
                var plant = new Plant
                {
                    Id = i + 1,
                    Capacity = 1 + random.Next(20000),
                    Priority = random.Next(-3, 4)
                };
                if (random.Next(5) == 0) plant.ActualCapacity = random.Next((int)Math.Min(plant.Capacity, 5000));
                plants.Add(plant);
                snapshots.Add(F(i + 1, i + 1, plant.Capacity,
                    i % 3 == 0 ? FacilityKind.Exchanger : FacilityKind.Generator, plant.Priority));
            }
            long demand = random.Next(100000);
            plants.Sort((a, b) => random.Next(-1, 2));
            var planner = new PriorityPlanner();
            planner.Prepare(snapshots, snapshots.Count);
            long remaining = demand;
            foreach (Plant plant in plants)
            {
                double ratio = planner.GetRatioAndConsume(plant.Priority, plant.Capacity, remaining);
                Check(ratio >= 0 && ratio <= 1 && !double.IsNaN(ratio) && !double.IsInfinity(ratio),
                    "valid ratio in randomized trial " + trial);
                long wanted = (long)(plant.Capacity * ratio + 0.99999);
                if (wanted > remaining) wanted = remaining;
                long actualCap = plant.ActualCapacity >= 0 ? plant.ActualCapacity : plant.Capacity;
                if (wanted > actualCap) wanted = actualCap;
                plant.Output = wanted;
                remaining -= wanted;
                Check(remaining >= 0, "never over-generates in trial " + trial);
            }

            long totalOutput = 0;
            foreach (Plant plant in plants) totalOutput += plant.Output;
            Check(totalOutput <= demand, "random total output within demand, trial " + trial);
            Check(totalOutput + remaining == demand, "remaining demand conserved, trial " + trial);
        }
    }

    private static void ManyPriorityPerformanceTest()
    {
        const int n = 4096;
        var facilities = new List<FacilitySnapshot>(n);
        for (int i = 0; i < n; i++)
            facilities.Add(F(i + 1, i + 1, 1000 + (i % 17), FacilityKind.Generator, i - n / 2));
        var planner = new PriorityPlanner();
        planner.Prepare(facilities, n);
        long remaining = 500000;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        for (int i = 0; i < n; i++)
        {
            double ratio = planner.GetRatioAndConsume(i - n / 2, facilities[i].Capacity, remaining);
            long output = (long)(facilities[i].Capacity * ratio);
            if (output > remaining) output = remaining;
            remaining -= output;
        }
        watch.Stop();
        Check(watch.ElapsedMilliseconds < 5000, "4096 distinct priorities complete quickly");
    }

    /// <summary>Simulates vanilla exchanger-first, generator-second iteration.</summary>
    private static long RunGrid(List<Plant> plants, long demand)
    {
        var snapshots = new List<FacilitySnapshot>();
        for (int i = 0; i < plants.Count; i++)
            snapshots.Add(F(i + 1, plants[i].Id, plants[i].Capacity,
                plants[i].Id == 201 ? FacilityKind.Exchanger : FacilityKind.Generator, plants[i].Priority));
        var planner = new PriorityPlanner();
        planner.Prepare(snapshots, snapshots.Count);
        long remaining = demand;
        foreach (Plant plant in plants)
        {
            double ratio = planner.GetRatioAndConsume(plant.Priority, plant.Capacity, remaining);
            long wanted = (long)(plant.Capacity * ratio + 0.99999);
            if (wanted > remaining) wanted = remaining;
            long actualCap = plant.ActualCapacity >= 0 ? plant.ActualCapacity : plant.Capacity;
            if (wanted > actualCap) wanted = actualCap;
            plant.Output = wanted;
            remaining -= wanted;
        }
        return remaining;
    }

    private static FacilitySnapshot F(int component, int entity, long cap, FacilityKind kind, int priority)
    {
        return new FacilitySnapshot
        {
            ComponentId = component,
            EntityId = entity,
            Capacity = cap,
            Kind = kind,
            NetworkId = 1,
            Priority = priority
        };
    }

    private static void SaveRoundTripTests()
    {
        string dir = Path.Combine(Path.GetTempPath(), "dpprio-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            PriorityStore.SaveFolderProvider = () => dir;
            var s = new PriorityStore { GeneratorDefault = -2, ExchangerDefault = int.MinValue };
            s.Set(1, FacilityKind.Generator, 10, 100, int.MaxValue, false);
            s.Set(1, FacilityKind.Exchanger, 10, 200, int.MinValue, true);
            s.Set(2, FacilityKind.Generator, 10, 100, -42, true);
            s.Export("test save");
            Check(File.Exists(Path.Combine(dir, "test save.dpprio")), "sidecar written");

            var loaded = new PriorityStore { GeneratorDefault = 99, ExchangerDefault = 99 };
            Check(loaded.Import("test save"), "sidecar imported");
            Eq(int.MaxValue, loaded.Get(1, FacilityKind.Generator, 10, 100), "entity max roundtrip");
            Eq(int.MinValue, loaded.Get(1, FacilityKind.Exchanger, 10, 200), "entity min roundtrip");
            Eq(-42, loaded.Get(2, FacilityKind.Generator, 10, 100), "planet2 roundtrip");
            Eq(int.MinValue, loaded.Get(1, FacilityKind.Exchanger, 999, 200), "proto default roundtrip");
            Eq(99, loaded.GeneratorDefault, "config defaults not overwritten by save");

            File.WriteAllText(Path.Combine(dir, "broken.dpprio"), "not a valid priority file");
            var broken = new PriorityStore();
            Check(!broken.Import("broken"), "corrupt sidecar rejected safely");
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    private static void KeyTests()
    {
        long a = PriorityData.MakeKey(FacilityKind.Generator, 123);
        long b = PriorityData.MakeKey(FacilityKind.Exchanger, 123);
        Check(a != b, "kind keys distinct");
        Check(PriorityData.MakeKey(FacilityKind.Generator, int.MaxValue) != PriorityData.MakeKey(FacilityKind.Exchanger, int.MaxValue), "extreme ids distinct");
        Check(PriorityData.MakeKey(FacilityKind.Generator, 1) == PriorityData.MakeKey(FacilityKind.Generator, 1), "stable keys");

        var s = new PriorityStore { GeneratorDefault = 7, ExchangerDefault = -3 };
        Eq(7, s.Get(9, FacilityKind.Generator, 1, 10), "generator default");
        Eq(-3, s.Get(9, FacilityKind.Exchanger, 1, 10), "exchanger default");
        s.Set(9, FacilityKind.Generator, 1, 10, int.MinValue, false);
        Eq(int.MinValue, s.Get(9, FacilityKind.Generator, 1, 10), "negative stored");
        Eq(7, s.Get(10, FacilityKind.Generator, 1, 10), "planet isolation");
        s.Set(9, FacilityKind.Generator, 2, 10, 42, true);
        Eq(42, s.Get(9, FacilityKind.Generator, 3, 10), "prototype default");
        Eq(7, s.Get(9, FacilityKind.Generator, 3, 11), "other prototype unaffected");
        Check(s.IsOverridden(9, FacilityKind.Generator, 1), "override detected");
        s.Remove(9, FacilityKind.Generator, 1);
        Check(!s.IsOverridden(9, FacilityKind.Generator, 1), "override removed");
    }

    private static void Near(double expected, double actual, string name)
    {
        if (Math.Abs(expected - actual) > 1e-6) { failures++; Console.WriteLine("FAIL " + name + ": expected " + expected + " got " + actual); }
        else Console.WriteLine("PASS " + name);
    }

    private static void Eq<T>(T expected, T actual, string name)
    {
        if (!Equals(expected, actual)) { failures++; Console.WriteLine("FAIL " + name + ": expected " + expected + " got " + actual); }
        else Console.WriteLine("PASS " + name);
    }

    private static void Check(bool condition, string name)
    {
        if (!condition) { failures++; Console.WriteLine("FAIL " + name); }
        else Console.WriteLine("PASS " + name);
    }
}
