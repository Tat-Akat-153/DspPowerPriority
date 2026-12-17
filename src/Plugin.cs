using System;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;

namespace DspPowerPriority
{
    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    public sealed class Plugin : BaseUnityPlugin
    {
        public const string PluginGuid = "tat.akat153.dsppowerpriority";
        public const string PluginName = "DSP Power Priority";
        public const string PluginVersion = "1.0.5";
        public const string Author = "Tat-Akat-153";

        internal static ManualLogSource LogSource;
        public static PriorityStore Store { get; private set; }
        public static bool DispatchPatchHealthy { get; internal set; }
        public static bool UiPatchHealthy { get; internal set; }

        private ConfigEntry<bool> configEnabled;
        private ConfigEntry<int> configGeneratorDefault;
        private ConfigEntry<int> configExchangerDefault;
        private ConfigEntry<string> configToggleHotkey;
        private ConfigEntry<bool> configShowSelectedPanel;
        private ConfigEntry<bool> configVerbose;
        private Harmony harmony;

        public static bool ModEnabled { get; private set; }
        public static int GeneratorDefault { get; private set; }
        public static int ExchangerDefault { get; private set; }
        public static bool ShowSelectedPanel { get; private set; }
        public static bool Verbose { get; private set; }
        internal static UnityEngine.KeyCode ToggleKey { get; private set; }

        private void Awake()
        {
            LogSource = Logger;
            Store = new PriorityStore();
            PriorityStore.SaveFolderProvider = () => GameConfig.gameSaveFolder;
            PriorityStore.LogInfo = m => LogInfo(m);
            PriorityStore.LogWarning = m => LogWarning(m);
            PriorityStore.LogError = m => LogError(m);
            BindConfig();
            Store.GeneratorDefault = GeneratorDefault;
            Store.ExchangerDefault = ExchangerDefault;

            harmony = new Harmony(PluginGuid);
            try
            {
                harmony.PatchAll(typeof(PowerSystemGameTickPatch));
                DispatchPatchHealthy = PowerSystemGameTickPatch.Install(harmony);
            }
            catch (Exception ex)
            {
                DispatchPatchHealthy = false;
                LogError("Power dispatch patch failed; vanilla dispatch remains active. " + ex);
            }

            try
            {
                harmony.PatchAll(typeof(GameLifecyclePatches));
                harmony.PatchAll(typeof(PowerWindowPatches));
                UiPatchHealthy = true;
            }
            catch (Exception ex)
            {
                LogError("UI/lifecycle patch failed: " + ex);
            }

            gameObject.AddComponent<PriorityUI>();
            LogInfo(PluginName + " " + PluginVersion + " by " + Author + " loaded. Dispatch patch: " + DispatchPatchHealthy);
        }

        private void BindConfig()
        {
            configEnabled = Config.Bind("General", "Enabled", true,
                "Enable priority-based power dispatch. When false, all priority patches return to vanilla ratios.");
            configGeneratorDefault = Config.Bind("Priorities", "GeneratorDefault", 0,
                "Default priority for fuel, wind, solar, ray receiver and geothermal generators. Lower integers run first. Negative values are allowed.");
            configExchangerDefault = Config.Bind("Priorities", "ExchangerDefault", -1,
                "Default discharge priority for energy exchangers. -1 preserves vanilla's tendency to discharge before ordinary generators. Lower integers run first.");
            configToggleHotkey = Config.Bind("UI", "ToggleHotkey", "F8",
                "Key used to open the planet-wide Power Priority manager. Uses Unity KeyCode names.");
            configShowSelectedPanel = Config.Bind("UI", "ShowSelectedFacilityEditor", true,
                "Show the priority editor in the selected generator / energy exchanger window.");
            configVerbose = Config.Bind("Debug", "VerboseLogging", false,
                "Enable additional diagnostics for patch installation and save loading.");

            ModEnabled = configEnabled.Value;
            GeneratorDefault = configGeneratorDefault.Value;
            ExchangerDefault = configExchangerDefault.Value;
            Verbose = configVerbose.Value;
            ShowSelectedPanel = configShowSelectedPanel.Value;
            if (!Enum.TryParse(configToggleHotkey.Value, true, out UnityEngine.KeyCode key))
            {
                key = UnityEngine.KeyCode.F8;
                LogWarning("Invalid ToggleHotkey; using F8.");
            }
            ToggleKey = key;

            configEnabled.SettingChanged += (s, e) => ModEnabled = configEnabled.Value;
            configGeneratorDefault.SettingChanged += (s, e) => { GeneratorDefault = configGeneratorDefault.Value; Store.GeneratorDefault = GeneratorDefault; };
            configExchangerDefault.SettingChanged += (s, e) => { ExchangerDefault = configExchangerDefault.Value; Store.ExchangerDefault = ExchangerDefault; };
            configShowSelectedPanel.SettingChanged += (s, e) => ShowSelectedPanel = configShowSelectedPanel.Value;
            configVerbose.SettingChanged += (s, e) => Verbose = configVerbose.Value;
        }

        public static int GetDefault(FacilityKind kind)
        {
            return kind == FacilityKind.Exchanger ? ExchangerDefault : GeneratorDefault;
        }

        public static void LogInfo(string message)
        {
            if (LogSource != null) LogSource.LogInfo(message);
        }

        public static void LogWarning(string message)
        {
            if (LogSource != null) LogSource.LogWarning(message);
        }

        public static void LogError(string message)
        {
            if (LogSource != null) LogSource.LogError(message);
        }

        public static void LogVerbose(string message)
        {
            if (Verbose && LogSource != null) LogSource.LogInfo(message);
        }
    }
}
