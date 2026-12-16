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

    private static void DispatchTests()
    {
        var p = new PriorityPlanner();
        var list = new List<FacilitySnapshot>
        {
            F(1, 101, 1000, FacilityKind.Generator, 0),
            F(2, 102, 2000, FacilityKind.Generator, 0),
            F(3, 201, 3000, FacilityKind.Exchanger, -1)
        };

        p.Prepare(list, list.Count);
        p.SetDemand(4500);
        Near(1.0, p.GetRatio(-1, 3000), "exchanger full");
        Near(0.5, p.GetRatio(0, 1000), "gen1 0.5");
        Near(0.5, p.GetRatio(0, 2000), "gen2 0.5");

        p.SetDemand(3500);
        Near(1.0, p.GetRatio(-1, 3000), "exchanger full at 3500");
        Near(1.0 / 6.0, p.GetRatio(0, 1000), "gen1 1/6 at 3500");
        Near(1.0 / 6.0, p.GetRatio(0, 2000), "gen2 1/6 at 3500");

        list[0] = F(1, 101, 1000, FacilityKind.Generator, -10);
        list[1] = F(2, 102, 2000, FacilityKind.Generator, 5);
        list[2] = F(3, 201, 3000, FacilityKind.Exchanger, -10);
        p.Prepare(list, list.Count);
        p.SetDemand(7200);
        Near(1.0, p.GetRatio(-10, 1000), "first full");
        Near(1.0, p.GetRatio(-10, 3000), "second full");
        Near(1.0, p.GetRatio(5, 2000), "last full when demand enough");

        p.SetDemand(5000);
        Near(0.5, p.GetRatio(5, 2000), "last partial");

        p.SetDemand(3000);
        Near(0.0, p.GetRatio(5, 2000), "higher priority off");

        list[0] = F(1, 101, 1000, FacilityKind.Generator, int.MaxValue);
        list[1] = F(2, 102, 2000, FacilityKind.Generator, int.MinValue);
        p.Prepare(list, 2);
        p.SetDemand(3000);
        Near(1.0, p.GetRatio(int.MaxValue, 1000), "max runs after min exhausted");
        Near(1.0, p.GetRatio(int.MinValue, 2000), "min first");
        p.SetDemand(1000);
        Near(0.0, p.GetRatio(int.MaxValue, 1000), "max waits after min");

        p.SetDemand(100);
        Near(0, p.GetRatio(0, 0), "zero capacity");

        // Very large capacities must not overflow when aggregating a bucket.
        var huge = new List<FacilitySnapshot>
        {
            F(1, 1, long.MaxValue / 2, FacilityKind.Generator, 0),
            F(2, 2, long.MaxValue / 2, FacilityKind.Generator, 0)
        };
        p.Prepare(huge, 2);
        p.SetDemand(long.MaxValue);
        Near(1.0, p.GetRatio(0, long.MaxValue / 2), "large capacities no overflow");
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
        if (Math.Abs(expected - actual) > 1e-9) { failures++; Console.WriteLine("FAIL " + name + ": expected " + expected + " got " + actual); }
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
