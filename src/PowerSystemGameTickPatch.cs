using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace DspPowerPriority
{
    /// <summary>
    /// Rewrites only the two/three ratio operands used immediately before the
    /// per-facility allocation:
    ///
    ///   allocation = min(remainingDemand, (long)(ratio * capacity + 0.99999))
    ///
    /// Capacity calculation, fuel consumption, storage transfer, statistics and
    /// animation remain in vanilla code. Matching is signature based and never
    /// depends on a fixed IL offset.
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
                if (m.Name != "GameTick") continue;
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
                foreach (MethodInfo m in typeof(PowerSystem).GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
                {
                    if (m.Name != "GameTick" || m.GetMethodBody() == null) continue;
                    if (FindCalls(new List<CodeInstruction>(PatchProcessor.GetOriginalInstructions(m)), GenFuel).Count > 0)
                    {
                        if (target != null) { target = null; break; }
                        target = m;
                    }
                }
            }
            if (target == null || GenPool == null || ExcPool == null || GenCapacity == null ||
                ExcCapacity == null || GenFuel == null || ExcOutput == null ||
                GetGeneratorRatio == null || GetExchangerRatio == null)
            {
                Plugin.LogError("Required power API fields/methods are missing; vanilla dispatch retained.");
                return false;
            }

            try
            {
                HarmonyMethod prefix = new HarmonyMethod(typeof(PowerSystemGameTickPatch), nameof(Prefix));
                HarmonyMethod transpiler = new HarmonyMethod(typeof(PowerSystemGameTickPatch), nameof(Transpile));
                harmony.Patch(target, prefix, null, transpiler);
                return true;
            }
            catch (Exception ex)
            {
                Plugin.LogError("Could not install PowerSystem.GameTick patch: " + ex.Message);
                return false;
            }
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
                List<PatchSite> generators = FindGeneratorSites(code, body);
                List<PatchSite> exchangers = FindExchangerSites(code, body);
                if (generators.Count == 0) throw new InvalidOperationException("no generator allocation pattern found");
                if (exchangers.Count == 0) throw new InvalidOperationException("no exchanger allocation pattern found");

                var all = new List<PatchSite>();
                all.AddRange(generators);
                all.AddRange(exchangers);
                all.Sort((a, b) => b.RatioLoad.CompareTo(a.RatioLoad));
                foreach (PatchSite site in all)
                    ReplaceRatio(code, site);

                Plugin.LogInfo("PowerSystem.GameTick priority transpiler installed: " +
                    generators.Count + " generator ratio branch(es), " + exchangers.Count +
                    " exchanger branch(es), signed int32 priorities.");
                return code;
            }
            catch (Exception ex)
            {
                Plugin.DispatchPatchHealthy = false;
                Plugin.LogError("Priority dispatch pattern validation failed; using vanilla ratios. " + ex);
                // Returning the original list means this transpiler changes nothing.
                return instructions;
            }
        }

        private struct PatchSite
        {
            public int RatioLoad;
            public int PoolLoad;
            public int IndexLoad;
            public CodeInstruction PoolInstruction;
            public CodeInstruction IndexInstruction;
            public CodeInstruction DemandInstruction;
            public bool Generator;
        }

        private static List<PatchSite> FindGeneratorSites(List<CodeInstruction> code, MethodBody body)
        {
            var result = new List<PatchSite>();
            foreach (int call in FindCalls(code, GenFuel))
            {
                AddSitesBeforeCall(code, body, call, GenCapacity, true, result);
            }

            // Some versions branch clean/fuel ratios but share one GenEnergyByFuel
            // call. In that case there can be two ratio loads feeding the same
            // multiplication. Also discover every capacity allocation immediately
            // followed by conv.r8, mul, +0.99999 and the same min pattern.
            int firstCount = result.Count;
            for (int i = 0; i < code.Count; i++)
            {
                if (!IsFieldLoad(code[i], GenCapacity)) continue;
                if (!LooksLikeAllocation(code, body, i, out int ratio, out int demand)) continue;
                if (ratio < i - 20 || ratio > i) continue;
                ComponentAddress address = FindComponentAddress(code, i, typeof(PowerGeneratorComponent), GenPool);
                if (!address.Valid) continue;
                var site = CreateSite(code, ratio, demand, address, true);
                if (!ContainsRatio(result, ratio)) result.Add(site);
            }
            if (result.Count == firstCount && firstCount == 0) return result;
            return result;
        }

        private static List<PatchSite> FindExchangerSites(List<CodeInstruction> code, MethodBody body)
        {
            var result = new List<PatchSite>();
            foreach (int call in FindCalls(code, ExcOutput))
            {
                AddSitesBeforeCall(code, body, call, ExcCapacity, false, result);
            }
            return result;
        }

        private static bool ContainsRatio(List<PatchSite> sites, int index)
        {
            for (int i = 0; i < sites.Count; i++) if (sites[i].RatioLoad == index) return true;
            return false;
        }

        private static void AddSitesBeforeCall(List<CodeInstruction> code, MethodBody body, int call,
            FieldInfo capacityField, bool generator, List<PatchSite> result)
        {
            int capacity = FindPreviousFieldLoad(code, call, capacityField, 80);
            if (capacity < 0) return;
            ComponentAddress address = FindComponentAddress(code, capacity,
                generator ? typeof(PowerGeneratorComponent) : typeof(PowerExchangerComponent),
                generator ? GenPool : ExcPool);
            if (!address.Valid) return;

            // Both branches of a clean/fuel conditional may load a double ratio
            // before the same capacity multiplication. Patch every double local
            // load in the expression, not just the nearest one.
            int demand = FindRemainingDemand(code, body, capacity);
            if (demand < 0) return;
            for (int i = capacity - 1; i >= capacity - 24 && i >= 0; i--)
            {
                if (!IsLoadLocal(code[i]) || GetLocalType(body, code[i]) != typeof(double)) continue;
                // Do not patch unrelated doubles before the conditional branch.
                if (i < address.IndexLoad - 12) continue;
                if (ContainsRatio(result, i)) continue;
                result.Add(CreateSite(code, i, demand, address, generator));
            }
        }

        private static PatchSite CreateSite(List<CodeInstruction> code, int ratio, int demand,
            ComponentAddress address, bool generator)
        {
            return new PatchSite
            {
                RatioLoad = ratio,
                PoolLoad = address.PoolLoad,
                IndexLoad = address.IndexLoad,
                PoolInstruction = new CodeInstruction(code[address.PoolLoad].opcode, code[address.PoolLoad].operand),
                IndexInstruction = new CodeInstruction(code[address.IndexLoad].opcode, code[address.IndexLoad].operand),
                DemandInstruction = new CodeInstruction(code[demand].opcode, code[demand].operand),
                Generator = generator
            };
        }

        private struct ComponentAddress
        {
            public bool Valid;
            public int PoolLoad;
            public int IndexLoad;
        }

        /// <summary>
        /// Finds the two instructions that push the array and component index for
        /// the nearest preceding ldelema. The getter receives the same ref value by
        /// duplicating the address at the ldelema site, so these instructions are
        /// cloned only for the optional BeginNetwork call.
        /// </summary>
        private static ComponentAddress FindComponentAddress(List<CodeInstruction> code, int before,
            Type componentType, FieldInfo poolField)
        {
            int ldelema = -1;
            for (int i = before - 1; i >= 0 && i >= before - 20; i--)
            {
                if (code[i].opcode == OpCodes.Ldelema && Equals(code[i].operand, componentType)) { ldelema = i; break; }
            }
            if (ldelema < 2) return default(ComponentAddress);

            int index = ldelema - 1;
            int pool = -1;
            // Direct form: ldarg.0; ldfld genPool; ldloc index; ldelema.
            if (index >= 1 && code[index - 1].opcode == OpCodes.Ldfld && Equals(code[index - 1].operand, poolField))
                pool = index - 1;
            else
            {
                // Alternate form keeps the array in a local: ldloc array; ldloc index;
                // ldelema. We do not clone an arbitrary local array unless its value
                // can be traced to this.genPool; direct field form is overwhelmingly
                // used by the shipping compiler. Requiring it avoids invalid stack.
                for (int i = index - 1; i >= index - 5 && i >= 0; i--)
                {
                    if (code[i].opcode == OpCodes.Ldfld && Equals(code[i].operand, poolField)) { pool = i; break; }
                }
            }
            if (pool < 0 || pool >= index) return default(ComponentAddress);
            // The instruction immediately before ldfld must load this.
            if (pool == 0 || !IsThisLoad(code[pool - 1])) return default(ComponentAddress);
            return new ComponentAddress { Valid = true, PoolLoad = pool, IndexLoad = index };
        }

        private static bool IsThisLoad(CodeInstruction i)
        {
            return i.opcode == OpCodes.Ldarg_0 || (i.opcode == OpCodes.Ldarg && i.operand is short s && s == 0);
        }

        private static bool LooksLikeAllocation(List<CodeInstruction> code, MethodBody body,
            int capacityLoad, out int ratio, out int demand)
        {
            ratio = -1;
            demand = -1;
            // Before ldfld there is the component address; before that, within a
            // few instructions, is the ratio local. The usual shape is:
            //   ldloc ratio; ldloc.0; ldfld pool; ldloc id; ldelema; ldfld capacity
            for (int i = capacityLoad - 1; i >= capacityLoad - 16 && i >= 0; i--)
            {
                if (!IsLoadLocal(code[i])) continue;
                if (GetLocalType(body, code[i]) == typeof(double)) { ratio = i; break; }
            }
            if (ratio < 0) return false;

            // After capacity: conv.r8; mul; ldc.r8 0.99999; add; conv.i8; stloc.
            bool conversion = false, multiply = false, rounding = false;
            for (int i = capacityLoad + 1; i < Math.Min(code.Count, capacityLoad + 9); i++)
            {
                if (code[i].opcode == OpCodes.Conv_R8) conversion = true;
                else if (code[i].opcode == OpCodes.Mul && conversion) multiply = true;
                else if (code[i].opcode == OpCodes.Ldc_R8 && multiply)
                {
                    object o = code[i].operand;
                    if (o is double d && Math.Abs(d - 0.99999) < 1e-8) rounding = true;
                }
            }
            if (!multiply || !rounding) return false;

            demand = FindRemainingDemand(code, body, capacityLoad);
            return demand >= 0;
        }

        private static int FindRemainingDemand(List<CodeInstruction> code, MethodBody body, int capacityLoad)
        {
            // The remaining-demand local is the first int64 local after the
            // per-facility cap local store and before the min/branch. Restrict to
            // 30 instructions to avoid selecting a later unrelated variable.
            for (int i = capacityLoad + 1; i < Math.Min(code.Count, capacityLoad + 30); i++)
            {
                if (IsLoadLocal(code[i]) && GetLocalType(body, code[i]) == typeof(long)) return i;
            }
            return -1;
        }

        private static void ReplaceRatio(List<CodeInstruction> code, PatchSite site)
        {
            int index = site.RatioLoad;
            CodeInstruction original = code[index];
            FieldInfo pool = site.Generator ? GenPool : ExcPool;
            MethodInfo getter = site.Generator ? GetGeneratorRatio : GetExchangerRatio;
            MethodInfo begin = site.Generator ? BeginGenerators : BeginExchangers;

            var replacement = new List<CodeInstruction>
            {
                // Ensure the cross-kind plan exists. Clone the complete array/index
                // address sequence from the original method; the helper takes ref
                // component and the current remaining demand.
                new CodeInstruction(OpCodes.Ldarg_0),
                new CodeInstruction(site.PoolInstruction.opcode, site.PoolInstruction.operand),
                new CodeInstruction(site.IndexInstruction.opcode, site.IndexInstruction.operand),
                new CodeInstruction(OpCodes.Ldelema, site.Generator ? typeof(PowerGeneratorComponent) : typeof(PowerExchangerComponent)),
                new CodeInstruction(site.DemandInstruction.opcode, site.DemandInstruction.operand),
                new CodeInstruction(OpCodes.Call, begin),

                // Original vanilla ratio remains as fallback input to the getter.
                new CodeInstruction(original.opcode, original.operand),
                // Rebuild PowerSystem, component ref and remaining demand for
                // the getter. There is deliberately only ONE ldarg.0 here:
                //   double getter(double vanilla, PowerSystem, ref Comp, long)
                new CodeInstruction(OpCodes.Ldarg_0),
                new CodeInstruction(site.PoolInstruction.opcode, site.PoolInstruction.operand),
                new CodeInstruction(site.IndexInstruction.opcode, site.IndexInstruction.operand),
                new CodeInstruction(OpCodes.Ldelema, site.Generator ? typeof(PowerGeneratorComponent) : typeof(PowerExchangerComponent)),
                new CodeInstruction(site.DemandInstruction.opcode, site.DemandInstruction.operand),
                new CodeInstruction(OpCodes.Call, getter)
            };
            MoveLabelsAndBlocks(original, replacement[0]);
            code.RemoveAt(index);
            code.InsertRange(index, replacement);
        }

        private static List<int> FindCalls(List<CodeInstruction> code, MethodInfo method)
        {
            var found = new List<int>();
            for (int i = 0; i < code.Count; i++)
                if ((code[i].opcode == OpCodes.Call || code[i].opcode == OpCodes.Callvirt) &&
                    Equals(code[i].operand, method)) found.Add(i);
            return found;
        }

        private static int FindPreviousFieldLoad(List<CodeInstruction> code, int start, FieldInfo field, int range)
        {
            for (int i = start - 1; i >= 0 && i >= start - range; i--)
                if (IsFieldLoad(code[i], field)) return i;
            return -1;
        }

        private static bool IsFieldLoad(CodeInstruction i, FieldInfo field)
        {
            return i.opcode == OpCodes.Ldfld && Equals(i.operand, field);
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

        private static int GetLocalIndex(CodeInstruction i)
        {
            if (i.opcode == OpCodes.Ldloc_0 || i.opcode == OpCodes.Stloc_0) return 0;
            if (i.opcode == OpCodes.Ldloc_1 || i.opcode == OpCodes.Stloc_1) return 1;
            if (i.opcode == OpCodes.Ldloc_2 || i.opcode == OpCodes.Stloc_2) return 2;
            if (i.opcode == OpCodes.Ldloc_3 || i.opcode == OpCodes.Stloc_3) return 3;
            if (i.operand is LocalBuilder b) return b.LocalIndex;
            if (i.operand is LocalVariableInfo v) return v.LocalIndex;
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
