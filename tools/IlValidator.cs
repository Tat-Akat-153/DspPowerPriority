using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

public static class IlValidator
{
    /// <summary>
    /// Validates the shape of a real shipping Assembly-CSharp.dll. BepInEx
    /// GameLibs reference assemblies often contain only throw-null bodies; in
    /// that case compile-time API checks are still useful but IL validation is
    /// reported as SKIP, not as a successful compatibility test.
    /// </summary>
    public static int Main(string[] args)
    {
        try
        {
            if (args.Length == 2 && args[0] == "--plugin")
                return ValidatePlugin(args[1]);
            string path = args[0];
            using var asm = AssemblyDefinition.ReadAssembly(path);
            var ps = FindType(asm.MainModule, "PowerSystem");
            if (ps == null) return Fail("PowerSystem type not found");
            var tick = ps.Methods.FirstOrDefault(m => m.Name == "GameTick" && m.Parameters.Count >= 3);
            if (tick == null) return Fail("PowerSystem.GameTick not found");
            if (!tick.HasBody || tick.Body.Instructions.Count <= 4)
            {
                Console.WriteLine("SKIP: reference assembly has no real GameTick body (" +
                    (tick.Body?.Instructions.Count ?? 0) + " instructions). Compile API only.");
                return 0;
            }

            var ins = tick.Body.Instructions;
            int gen = CountCalls(ins, "GenEnergyByFuel");
            int exc = CountCalls(ins, "OutputUpdate");
            int cap = CountFieldLoads(ins, "capacityCurrentTick");
            int ecap = CountFieldLoads(ins, "capsCurrentTick");
            Console.WriteLine("GameTick IL instructions: " + ins.Count);
            Console.WriteLine("GenEnergyByFuel calls: " + gen + "; OutputUpdate calls: " + exc);
            Console.WriteLine("capacityCurrentTick loads: " + cap + "; capsCurrentTick loads: " + ecap);
            if (gen < 1 || exc < 1) return Fail("expected generator and exchanger output calls");

            int genSites = 0, excSites = 0;
            for (int i = 0; i < ins.Count; i++)
            {
                if (!IsCapacityField(ins[i], "capacityCurrentTick") &&
                    !IsCapacityField(ins[i], "capsCurrentTick")) continue;
                bool generator = IsCapacityField(ins[i], "capacityCurrentTick");
                if (!LooksLikeAllocation(ins, i)) continue;
                if (generator) genSites++; else excSites++;
                Console.WriteLine((generator ? "GEN" : "EXC") + " ALLOCATION near IL_" +
                    ins[i].Offset.ToString("X4"));
            }
            Console.WriteLine("Allocation patterns: generator=" + genSites + ", exchanger=" + excSites);
            if (genSites < 1 || excSites < 1) return Fail("final ratio/capacity allocation pattern not found");

            // Verify all target methods/fields used by the patch resolve in this
            // exact assembly. This catches game updates before a release is cut.
            RequireField(ps, "genPool");
            RequireField(ps, "excPool");
            var genType = FindType(asm.MainModule, "PowerGeneratorComponent");
            var excType = FindType(asm.MainModule, "PowerExchangerComponent");
            if (genType == null || excType == null) return Fail("component types missing");
            RequireField(genType, "capacityCurrentTick");
            RequireField(genType, "networkId");
            RequireField(genType, "entityId");
            RequireMethod(genType, "GenEnergyByFuel");
            RequireField(excType, "capsCurrentTick");
            RequireField(excType, "networkId");
            RequireField(excType, "entityId");
            RequireMethod(excType, "OutputUpdate");
            Console.WriteLine("PASS: dispatch API and allocation IL shape validated.");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            return 1;
        }
    }

    private static int ValidatePlugin(string path)
    {
        using var asm = AssemblyDefinition.ReadAssembly(path);
        var context = asm.MainModule.Types.FirstOrDefault(t => t.Name == "DispatchContext");
        if (context == null) return Fail("DispatchContext missing from plugin");
        CheckHelper(context, "GetGeneratorRatio", "PowerGeneratorComponent");
        CheckHelper(context, "GetExchangerRatio", "PowerExchangerComponent");
        CheckBegin(context, "BeginGenerators", "PowerGeneratorComponent");
        CheckBegin(context, "BeginExchangers", "PowerExchangerComponent");
        Console.WriteLine("PASS: plugin helper signatures match emitted IL:");
        Console.WriteLine("  Get*(double, PowerSystem, ref Component, long) -> double");
        Console.WriteLine("  Begin*(PowerSystem, ref Component, long) -> void");
        return 0;
    }

    private static void CheckHelper(TypeDefinition type, string name, string component)
    {
        var m = type.Methods.FirstOrDefault(x => x.Name == name);
        if (m == null || m.ReturnType.FullName != "System.Double" || m.Parameters.Count != 4)
            throw new InvalidDataException(name + " has unexpected signature");
        if (m.Parameters[0].ParameterType.FullName != "System.Double" ||
            m.Parameters[1].ParameterType.Name != "PowerSystem" ||
            !m.Parameters[2].ParameterType.IsByReference ||
            m.Parameters[2].ParameterType.GetElementType().Name != component ||
            m.Parameters[3].ParameterType.FullName != "System.Int64")
            throw new InvalidDataException(name + " parameter order/types are wrong");
    }

    private static void CheckBegin(TypeDefinition type, string name, string component)
    {
        var m = type.Methods.FirstOrDefault(x => x.Name == name);
        if (m == null || m.ReturnType.FullName != "System.Void" || m.Parameters.Count != 3)
            throw new InvalidDataException(name + " has unexpected signature");
        if (m.Parameters[0].ParameterType.Name != "PowerSystem" ||
            !m.Parameters[1].ParameterType.IsByReference ||
            m.Parameters[1].ParameterType.GetElementType().Name != component ||
            m.Parameters[2].ParameterType.FullName != "System.Int64")
            throw new InvalidDataException(name + " parameter order/types are wrong");
    }

    private static TypeDefinition FindType(ModuleDefinition module, string name)
    {
        return module.Types.FirstOrDefault(t => t.FullName == name) ??
            module.GetTypes().FirstOrDefault(t => t.FullName == name);
    }

    private static int CountCalls(IEnumerable<Instruction> ins, string name)
    {
        return ins.Count(i => (i.OpCode == OpCodes.Call || i.OpCode == OpCodes.Callvirt) &&
            i.Operand is MethodReference m && m.Name == name);
    }

    private static int CountFieldLoads(IEnumerable<Instruction> ins, string name)
    {
        return ins.Count(i => IsCapacityField(i, name));
    }

    private static bool IsCapacityField(Instruction i, string name)
    {
        return i.OpCode == OpCodes.Ldfld && i.Operand is FieldReference f && f.Name == name;
    }

    private static bool LooksLikeAllocation(IList<Instruction> ins, int capacityIndex)
    {
        bool conv = false, mul = false, round = false, convInt = false;
        for (int i = capacityIndex + 1; i < ins.Count && i <= capacityIndex + 12; i++)
        {
            if (ins[i].OpCode == OpCodes.Conv_R8) conv = true;
            else if (ins[i].OpCode == OpCodes.Mul && conv) mul = true;
            else if (ins[i].OpCode == OpCodes.Ldc_R8 && mul)
            {
                if (ins[i].Operand is double d && Math.Abs(d - 0.99999) < 1e-8) round = true;
            }
            else if (ins[i].OpCode == OpCodes.Conv_I8 && round) convInt = true;
        }
        return mul && round && convInt;
    }

    private static void RequireField(TypeDefinition type, string name)
    {
        if (!type.Fields.Any(f => f.Name == name)) throw new MissingFieldException(type.FullName, name);
    }

    private static void RequireMethod(TypeDefinition type, string name)
    {
        if (!type.Methods.Any(m => m.Name == name)) throw new MissingMethodException(type.FullName, name);
    }

    private static int Fail(string message)
    {
        Console.Error.WriteLine("FAIL: " + message);
        return 3;
    }
}
