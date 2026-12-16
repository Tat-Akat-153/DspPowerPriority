using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace DspPowerPriority
{
    /// <summary>
    /// Replaces only the two ratio operands used by the final per-facility energy
    /// allocation. The discovery is signature based rather than IL-offset based.
    /// </summary>
    internal static class PowerSystemGameTickPatch
    {
        private static readonly FieldInfo GenPool = AccessTools.Field(typeof(PowerSystem), "genPool");
        private static readonly FieldInfo ExcPool = AccessTools.Field(typeof(PowerSystem), "excPool");
        private static readonly FieldInfo GenCapacity = AccessTools.Field(typeof(PowerGeneratorComponent), "capacityCurrentTick");
        private static readonly FieldInfo ExcCapacity = AccessTools.Field(typeof(PowerExchangerComponent), "capsCurrentTick");
        private static readonly MethodInfo GenFuel = FindMethod(typeof(PowerGeneratorComponent), "GenEnergyByFuel");
        private static readonly MethodInfo ExcOutput = FindMethod(typeof(PowerExchangerComponent), "OutputUpdate");
        private static readonly MethodInfo GetGeneratorRatio = AccessTools.Method(typeof(DispatchContext), "GetGeneratorRatio");
        private static readonly MethodInfo GetExchangerRatio = AccessTools.Method(typeof(DispatchContext), "GetExchangerRatio");
        private static readonly MethodInfo BeginExchangers = AccessTools.Method(typeof(DispatchContext), "BeginExchangers");
        private static readonly MethodInfo BeginGenerators = AccessTools.Method(typeof(DispatchContext), "BeginGenerators");

        private static MethodInfo FindGameTick()
        {
            MethodInfo best = null;
            foreach (MethodInfo m in typeof(PowerSystem).GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            {
                if (m.Name != "GameTick" || m.GetMethodBody() == null) continue;
                ParameterInfo[] ps = m.GetParameters();
                if (ps.Length < 3 || ps[0].ParameterType != typeof(long) ||
                    ps[1].ParameterType != typeof(bool) || ps[2].ParameterType != typeof(bool)) continue;
                if (best != null) return null;
                best = m;
            }
            return best;
        }

        private static MethodInfo FindMethod(Type type, string name)
        {
            // GameLibs may publicize optional parameters differently from the
            // shipping assembly. Match by name and be explicit if overloaded.
            MethodInfo[] methods = type.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            MethodInfo found = null;
            foreach (MethodInfo m in methods)
            {
                if (m.Name != name) continue;
                if (found != null) return null;
                found = m;
            }
            return found;
        }

        public static bool Install(Harmony harmony)
        {
            MethodInfo target = FindGameTick();
            if (target == null)
            {
                // Some game versions expose the tick wrapper separately from the
                // threaded implementation; select the sole body with dispatch IL.
                foreach (MethodInfo m in typeof(PowerSystem).GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
                {
                    if (m.Name != "GameTick" || m.GetMethodBody() == null) continue;
                    if (FindUniqueCall(new List<CodeInstruction>(PatchProcessor.GetOriginalInstructions(m)), GenFuel) >= 0)
                    {
                        if (target != null) { target = null; break; }
                        target = m;
                    }
                }
            }
            if (target == null || GenPool == null || ExcPool == null || GenCapacity == null ||
                ExcCapacity == null || GenFuel == null || ExcOutput == null)
            {
                Plugin.LogError("Required power API fields/methods are missing.");
                return false;
            }

            HarmonyMethod prefix = new HarmonyMethod(typeof(PowerSystemGameTickPatch), nameof(Prefix));
            HarmonyMethod transpiler = new HarmonyMethod(typeof(PowerSystemGameTickPatch), nameof(Transpile));
            harmony.Patch(target, prefix, null, transpiler);
            return true;
        }

        private static void Prefix(PowerSystem __instance)
        {
            DispatchContext.BeginTick(__instance);
        }

        private static IEnumerable<CodeInstruction> Transpile(IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            List<CodeInstruction> code = new List<CodeInstruction>(instructions);
            try
            {
                MethodBody body = original.GetMethodBody();
                if (body == null) throw new InvalidOperationException("GameTick has no IL body");
                if (!TryFindGeneratorSite(code, body, out PatchSite generator))
                    throw new InvalidOperationException("generator allocation pattern not found");
                if (!TryFindExchangerSite(code, body, out PatchSite exchanger))
                    throw new InvalidOperationException("exchanger allocation pattern not found");

                // Higher IL offsets first: each replacement changes list count, so
                // the other site's original index stays valid.
                if (exchanger.RatioLoad > generator.RatioLoad)
                {
                    ReplaceRatio(code, exchanger, false);
                    ReplaceRatio(code, generator, true);
                }
                else
                {
                    ReplaceRatio(code, generator, true);
                    ReplaceRatio(code, exchanger, false);
                }

                Plugin.LogInfo("PowerSystem.GameTick priority transpiler installed (capacity-proportional, signed int32).");
                return code;
            }
            catch (Exception ex)
            {
                Plugin.LogError("Priority dispatch pattern validation failed; using vanilla ratios. " + ex.Message);
                // Returning the original instruction list means Harmony applies no
                // changes from this transpiler. Prefix remains harmless.
                return instructions;
            }
        }

        private struct PatchSite
        {
            public int RatioLoad;
            public int RatioStore;
            public int DemandLoad;
            public CodeInstruction ComponentLoad;
        }

        private static bool TryFindGeneratorSite(List<CodeInstruction> code, MethodBody body, out PatchSite site)
        {
            site = default(PatchSite);
            int call = FindUniqueCall(code, GenFuel);
            if (call < 0) return false;
            int capacity = FindPreviousFieldLoad(code, call, GenCapacity, 30);
            if (capacity < 0) return false;

            int ratio = FindPreviousLocalLoadOfType(code, body, capacity, typeof(double), 12);
            if (ratio < 0) return false;
            int component = FindPreviousLdelema(code, capacity, typeof(PowerGeneratorComponent), 12);
            if (component < 1 || !IsLoadLocal(code[component - 1])) return false;

            int demand = FindFirstLongLoadAfter(code, body, capacity, call);
            if (demand < 0) return false;

            site.RatioLoad = ratio;
            site.DemandLoad = demand;
            site.ComponentLoad = new CodeInstruction(code[component - 1]);
            return true;
        }

        private static bool TryFindExchangerSite(List<CodeInstruction> code, MethodBody body, out PatchSite site)
        {
            site = default(PatchSite);
            int call = FindUniqueCall(code, ExcOutput);
            if (call < 0) return false;
            int capacity = FindPreviousFieldLoad(code, call, ExcCapacity, 40);
            if (capacity < 0) return false;
            int ratio = FindPreviousLocalLoadOfType(code, body, capacity, typeof(double), 16);
            if (ratio < 0) return false;
            int ratioLocal = GetLocalIndex(code[ratio]);
            if (ratioLocal < 0) return false;
            int store = FindPreviousStoreToLocal(code, ratio, ratioLocal);
            if (store < 0) return false;

            int component = FindPreviousLdelema(code, capacity, typeof(PowerExchangerComponent), 12);
            if (component < 1 || !IsLoadLocal(code[component - 1])) return false;

            // The demand local is the long immediately before the min/cap call. It is
            // discovered by type near the conversion feeding OutputUpdate.
            int demand = FindFirstLongLoadAfter(code, body, capacity, call);
            if (demand < 0) return false;

            site.RatioLoad = ratio;
            site.RatioStore = store;
            site.DemandLoad = demand;
            site.ComponentLoad = new CodeInstruction(code[component - 1]);
            return true;
        }

        private static void ReplaceRatio(List<CodeInstruction> code, PatchSite site, bool generator)
        {
            int index = site.RatioLoad;
            CodeInstruction original = code[index];
            FieldInfo pool = generator ? GenPool : ExcPool;
            MethodInfo getter = generator ? GetGeneratorRatio : GetExchangerRatio;
            MethodInfo begin = generator ? BeginGenerators : BeginExchangers;
            Type componentType = generator ? typeof(PowerGeneratorComponent) : typeof(PowerExchangerComponent);

            List<CodeInstruction> replacement = new List<CodeInstruction>
            {
                // Initialize the cross-kind plan on the first eligible facility.
                new CodeInstruction(OpCodes.Ldarg_0),
                new CodeInstruction(OpCodes.Ldarg_0),
                new CodeInstruction(OpCodes.Ldfld, pool),
                new CodeInstruction(site.ComponentLoad.opcode, site.ComponentLoad.operand),
                new CodeInstruction(OpCodes.Ldelema, componentType),
                new CodeInstruction(code[site.DemandLoad].opcode, code[site.DemandLoad].operand),
                new CodeInstruction(OpCodes.Call, begin),
                // Original vanilla ratio remains on the stack as a safe fallback.
                new CodeInstruction(original.opcode, original.operand),
                new CodeInstruction(OpCodes.Ldarg_0),
                new CodeInstruction(OpCodes.Ldarg_0),
                new CodeInstruction(OpCodes.Ldfld, pool),
                new CodeInstruction(site.ComponentLoad.opcode, site.ComponentLoad.operand),
                new CodeInstruction(code[site.DemandLoad].opcode, code[site.DemandLoad].operand),
                new CodeInstruction(OpCodes.Call, getter)
            };
            MoveLabelsAndBlocks(original, replacement[0]);
            code.RemoveAt(index);
            code.InsertRange(index, replacement);
        }

        private static int FindUniqueCall(List<CodeInstruction> code, MethodInfo method)
        {
            int found = -1;
            for (int i = 0; i < code.Count; i++)
            {
                if ((code[i].opcode == OpCodes.Call || code[i].opcode == OpCodes.Callvirt) &&
                    Equals(code[i].operand, method))
                {
                    if (found >= 0) return -1;
                    found = i;
                }
            }
            return found;
        }

        private static int FindPreviousFieldLoad(List<CodeInstruction> code, int start, FieldInfo field, int range)
        {
            for (int i = start - 1; i >= 0 && i >= start - range; i--)
                if (code[i].opcode == OpCodes.Ldfld && Equals(code[i].operand, field)) return i;
            return -1;
        }

        private static int FindFirstLongLoadAfter(List<CodeInstruction> code, MethodBody body, int start, int end)
        {
            // In the allocation expression the remaining network budget is loaded
            // after capacity and before the per-facility allocation local. It must
            // be a direct local load of type Int64, not a call result or constant.
            for (int i = start + 1; i < end; i++)
                if (IsLoadLocal(code[i]) && GetLocalType(body, code[i]) == typeof(long)) return i;
            return -1;
        }

        private static int FindPreviousLocalLoadOfType(List<CodeInstruction> code, MethodBody body, int start, Type type, int range)
        {
            for (int i = start - 1; i >= 0 && i >= start - range; i--)
                if (IsLoadLocal(code[i]) && GetLocalType(body, code[i]) == type) return i;
            return -1;
        }

        private static int FindPreviousStoreToLocal(List<CodeInstruction> code, int start, int localIndex)
        {
            for (int i = start - 1; i >= 0; i--)
                if (IsStoreLocal(code[i]) && GetLocalIndex(code[i]) == localIndex) return i;
            return -1;
        }

        private static int FindPreviousLdelema(List<CodeInstruction> code, int start, Type type, int range)
        {
            for (int i = start - 1; i >= 0 && i >= start - range; i--)
                if (code[i].opcode == OpCodes.Ldelema && Equals(code[i].operand, type)) return i;
            return -1;
        }

        private static Type GetLocalType(MethodBody body, CodeInstruction instruction)
        {
            int index = GetLocalIndex(instruction);
            if (index < 0 || index >= body.LocalVariables.Count) return null;
            return body.LocalVariables[index].LocalType;
        }

        private static bool IsLoadLocal(CodeInstruction i)
        {
            return i.opcode == OpCodes.Ldloc || i.opcode == OpCodes.Ldloc_S ||
                   i.opcode == OpCodes.Ldloc_0 || i.opcode == OpCodes.Ldloc_1 ||
                   i.opcode == OpCodes.Ldloc_2 || i.opcode == OpCodes.Ldloc_3;
        }

        private static bool IsStoreLocal(CodeInstruction i)
        {
            return i.opcode == OpCodes.Stloc || i.opcode == OpCodes.Stloc_S ||
                   i.opcode == OpCodes.Stloc_0 || i.opcode == OpCodes.Stloc_1 ||
                   i.opcode == OpCodes.Stloc_2 || i.opcode == OpCodes.Stloc_3;
        }

        private static int GetLocalIndex(CodeInstruction i)
        {
            if (i.opcode == OpCodes.Ldloc_0 || i.opcode == OpCodes.Stloc_0) return 0;
            if (i.opcode == OpCodes.Ldloc_1 || i.opcode == OpCodes.Stloc_1) return 1;
            if (i.opcode == OpCodes.Ldloc_2 || i.opcode == OpCodes.Stloc_2) return 2;
            if (i.opcode == OpCodes.Ldloc_3 || i.opcode == OpCodes.Stloc_3) return 3;
            if (i.operand is LocalBuilder b) return b.LocalIndex;
            if (i.operand is byte) return (byte)i.operand;
            if (i.operand is ushort) return (ushort)i.operand;
            if (i.operand is int) return (int)i.operand;
            return -1;
        }

        private static void MoveLabelsAndBlocks(CodeInstruction from, CodeInstruction to)
        {
            if (from.labels != null && from.labels.Count > 0)
            {
                to.labels.AddRange(from.labels);
                from.labels.Clear();
            }
            if (from.blocks != null && from.blocks.Count > 0)
            {
                to.blocks.AddRange(from.blocks);
                from.blocks.Clear();
            }
        }
    }
}
