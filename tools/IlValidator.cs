using System;
using System.Collections.Generic;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

public static class IlValidator
{
    public static int Main(string[] args)
    {
        try
        {
            string path = args[0];
            var asm = AssemblyDefinition.ReadAssembly(path);
            var ps = asm.MainModule.Types.First(t => t.FullName == "PowerSystem");
            var tick = ps.Methods.First(m => m.Name == "GameTick");
            Console.WriteLine("GameTick IL instructions: " + tick.Body.Instructions.Count);
            int gen = tick.Body.Instructions.Count(i => i.OpCode == OpCodes.Call && i.Operand is MethodReference m && m.Name == "GenEnergyByFuel");
            int exc = tick.Body.Instructions.Count(i => i.OpCode == OpCodes.Call && i.Operand is MethodReference m && m.Name == "OutputUpdate");
            int cap = tick.Body.Instructions.Count(i => i.OpCode == OpCodes.Ldfld && i.Operand is FieldReference f && f.Name == "capacityCurrentTick");
            int ecap = tick.Body.Instructions.Count(i => i.OpCode == OpCodes.Ldfld && i.Operand is FieldReference f && f.Name == "capsCurrentTick");
            Console.WriteLine("GenEnergyByFuel calls: " + gen + "; OutputUpdate calls: " + exc);
            Console.WriteLine("capacityCurrentTick loads: " + cap + "; capsCurrentTick loads: " + ecap);
            if (gen != 1 || exc != 1) return 2;

            int ratioPatterns = 0;
            for (int i = 0; i + 10 < tick.Body.Instructions.Count; i++)
            {
                var b = tick.Body.Instructions[i + 1];
                if (b.OpCode == OpCodes.Ldfld && b.Operand is FieldReference fr &&
                    (fr.Name == "capacityCurrentTick" || fr.Name == "capsCurrentTick"))
                {
                    var slice = string.Join(" | ", tick.Body.Instructions.Skip(Math.Max(0, i - 4)).Take(16).Select(x => x.OpCode.Name));
                    if (slice.Contains("conv.r8") && slice.Contains("mul") && slice.Contains("conv.i8"))
                    {
                        ratioPatterns++;
                        Console.WriteLine("RATIO SITE near IL_" + b.Offset.ToString("X4") + ": " + slice);
                    }
                }
            }
            Console.WriteLine("Ratio allocation sites found: " + ratioPatterns);
            return ratioPatterns >= 2 ? 0 : 3;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            return 1;
        }
    }
}
