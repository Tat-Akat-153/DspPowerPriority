using System;
using HarmonyLib;

namespace DspPowerPriority
{
    /// <summary>Refreshes the selected-facility context when the game changes selection.</summary>
    internal static class PowerWindowPatches
    {
        [HarmonyPostfix]
        [HarmonyPatch(typeof(UIPowerGeneratorWindow), "OnGeneratorIdChange")]
        private static void GeneratorChanged(UIPowerGeneratorWindow __instance)
        {
            try
            {
                if (PriorityUI.Instance != null) PriorityUI.Instance.SyncSelection();
            }
            catch { }
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(UIPowerExchangerWindow), "OnExchangerIdChange")]
        private static void ExchangerChanged(UIPowerExchangerWindow __instance)
        {
            try
            {
                if (PriorityUI.Instance != null) PriorityUI.Instance.SyncSelection();
            }
            catch { }
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(UIPowerGeneratorWindow), "_OnOpen")]
        private static void GeneratorOpen()
        {
            if (PriorityUI.Instance != null) PriorityUI.Instance.SyncSelection();
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(UIPowerExchangerWindow), "_OnOpen")]
        private static void ExchangerOpen()
        {
            if (PriorityUI.Instance != null) PriorityUI.Instance.SyncSelection();
        }
    }
}
