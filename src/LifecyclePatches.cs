using System;
using System.IO;
using HarmonyLib;

namespace DspPowerPriority
{
    /// <summary>
    /// DSPModSave-compatible optional integration plus standalone sidecar saves.
    /// Sidecars are intentionally independent of the binary save layout so removing
    /// this mod leaves the original save fully readable.
    /// </summary>
    internal static class GameLifecyclePatches
    {
        private static string currentSaveName;

        [HarmonyPostfix]
        [HarmonyPatch(typeof(GameSave), "SaveCurrentGame")]
        private static void SaveCurrentGamePostfix(string saveName, bool __result)
        {
            if (!__result || string.IsNullOrEmpty(saveName)) return;
            try
            {
                saveName = saveName.ValidFileName();
                currentSaveName = saveName;
                Plugin.Store.Export(saveName);
                Plugin.LogVerbose("Priority sidecar saved: " + saveName);
            }
            catch (Exception ex) { Plugin.LogWarning("Save postfix failed: " + ex.Message); }
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(GameSave), "LoadCurrentGame")]
        private static void LoadCurrentGamePostfix(string saveName, bool __result)
        {
            if (!__result || string.IsNullOrEmpty(saveName)) return;
            try
            {
                saveName = saveName.ValidFileName();
                currentSaveName = saveName;
                Plugin.Store.Import(saveName);
            }
            catch (Exception ex) { Plugin.LogWarning("Load postfix failed: " + ex.Message); }
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(GameSave), "AutoSave")]
        private static void AutoSavePostfix(bool __result)
        {
            if (__result) RotateSavedAutosaves();
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(GameSave), "SaveAsLastExit")]
        private static void LastExitPostfix(bool __result)
        {
            if (!__result) return;
            try
            {
                Plugin.Store.Export(GameSave.LastExit);
                currentSaveName = GameSave.LastExit;
            }
            catch (Exception ex) { Plugin.LogWarning("Last-exit priority save failed: " + ex.Message); }
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(GameSave), "AutoSaveAfterErrored")]
        private static void ErroredAutoSavePostfix(bool __result)
        {
            if (!__result) return;
            try { Plugin.Store.Export(GameSave.AutoSaveErrored); }
            catch (Exception ex) { Plugin.LogWarning("Errored autosave priority save failed: " + ex.Message); }
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(GameSave), "LoadCurrentGame")]
        private static void LoadCurrentGamePrefix()
        {
            // Never let a failed load leave the previous save's priorities active.
            currentSaveName = null;
            Plugin.Store.Clear();
        }

        private static void RotateSavedAutosaves()
        {
            // SaveCurrentGame(AutoSaveTmp) writes the new .dpprio before vanilla
            // renames the save. At this postfix the sidecars still have the pre-
            // rotation names: tmp(new), 0(old newest), 1, 2, 3. Mirror 0→1→2→3,
            // then promote tmp→0. Failed saves never reach this method.
            string folder = GameConfig.gameSaveFolder;
            string ext = PriorityStore.SidecarExtension;
            try
            {
                string last = Path.Combine(folder, "_autosave_3" + ext);
                if (File.Exists(last)) File.Delete(last);
            }
            catch (Exception ex) { Plugin.LogWarning("Autosave sidecar delete: " + ex.Message); }
            for (int i = 3; i >= 1; i--)
            {
                string src = Path.Combine(folder, "_autosave_" + (i - 1) + ext);
                string dst = Path.Combine(folder, "_autosave_" + i + ext);
                try
                {
                    if (File.Exists(src))
                    {
                        if (File.Exists(dst)) File.Delete(dst);
                        File.Move(src, dst);
                    }
                }
                catch (Exception ex) { Plugin.LogWarning("Autosave sidecar rotation " + i + ": " + ex.Message); }
            }
            try
            {
                string tmp = Path.Combine(folder, GameSave.AutoSaveTmp + ext);
                string cur = Path.Combine(folder, GameSave.AutoSave0 + ext);
                if (File.Exists(tmp))
                {
                    if (File.Exists(cur)) File.Delete(cur);
                    File.Move(tmp, cur);
                }
            }
            catch (Exception ex) { Plugin.LogWarning("Autosave sidecar promotion: " + ex.Message); }
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(PlanetFactory), "RemoveEntityWithComponents")]
        private static void RemoveEntityPrefix(PlanetFactory __instance, int id)
        {
            try
            {
                if (__instance == null || __instance.entityPool == null || id <= 0 || id >= __instance.entityPool.Length) return;
                EntityData entity = __instance.entityPool[id];
                if (entity.id != id) return;
                // Entity ids are recycled. Remove both possible kind keys; this is
                // harmless for ordinary buildings and avoids stale inherited values.
                Plugin.Store.Remove(__instance.planetId, FacilityKind.Generator, id);
                Plugin.Store.Remove(__instance.planetId, FacilityKind.Exchanger, id);
            }
            catch { }
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(UIGameSaveEntry), "DeleteSaveFile")]
        private static void DeleteSaveFilePostfix(UIGameSaveEntry __instance)
        {
            try
            {
                if (__instance != null && __instance.fileInfo != null)
                {
                    string name = __instance.fileInfo.Name;
                    if (name.EndsWith(".save", StringComparison.OrdinalIgnoreCase))
                        name = name.Substring(0, name.Length - 5);
                    else
                        name = Path.GetFileNameWithoutExtension(name);
                    Plugin.Store.Delete(name);
                }
            }
            catch (Exception ex) { Plugin.LogWarning("Delete-save cleanup: " + ex.Message); }
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(GameData), "NewGame")]
        private static void NewGamePostfix()
        {
            currentSaveName = null;
            Plugin.Store.Clear();
            Plugin.LogVerbose("New game: priority store cleared.");
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(GameData), "Import")]
        private static void GameDataImportPostfix()
        {
            // LoadCurrentGamePostfix runs after GameData.Import, so this is only a
            // safety reset for code paths that import directly.
            if (string.IsNullOrEmpty(currentSaveName)) Plugin.Store.Clear();
        }

        public static void DeleteSidecar(string saveName)
        {
            if (string.IsNullOrEmpty(saveName)) return;
            Plugin.Store.Delete(saveName.ValidFileName());
        }
    }
}
