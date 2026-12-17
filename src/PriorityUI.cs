using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace DspPowerPriority
{
    /// <summary>
    /// Self-contained IMGUI manager. Avoids relying on prefab hierarchy paths and is
    /// therefore robust across game UI revisions and UI overhaul mods.
    /// </summary>
    public sealed class PriorityUI : MonoBehaviour
    {
        public static PriorityUI Instance { get; private set; }

        private bool visible;
        private Rect windowRect = new Rect(60, 70, 840, 560);
        private Vector2 typeScroll;
        private Vector2 facilityScroll;
        private int tab;
        private string search = "";
        private string status = "";
        private float statusUntil;
        private string inputText = "0";
        private int editingEntity;
        private FacilityKind editingKind;
        private int editingProto;
        private int editingPlanet;
        private bool selectedEditing;
        private bool applyToProtoDefault;
        private bool includeOffline = true;
        private bool showOnlyOverridden;
        private float nextScan;
        private List<FacilityRef> facilities = new List<FacilityRef>();
        private readonly List<TypeGroup> groups = new List<TypeGroup>();
        private readonly List<FacilityRef> filtered = new List<FacilityRef>();
        private PlanetPriorities undoSnapshot;
        private int undoPlanet;
        private bool hasUndo;
        private string selectedLabel = "";
        private long lastSelectionEntity;
        private bool stylesReady;
        private GUISkin styleSkin;
        private readonly Dictionary<string, string> rowInputs = new Dictionary<string, string>();
        private readonly Dictionary<long, string> groupInputs = new Dictionary<long, string>();
        private bool setGameInputFlag;
        private string allKindInput = "0";
        private GUIStyle windowStyle, headerStyle, labelStyle, smallStyle, boldStyle, buttonStyle, textStyle, fieldStyle, boxStyle;
        private Texture2D background;
        private Texture2D headerBackground;

        private sealed class TypeGroup
        {
            public int ProtoId;
            public FacilityKind? Kind;
            public string Name;
            public int Count;
            public int MinPriority;
            public int MaxPriority;
            public long Capacity;
            public string Input = "0";
        }

        private void Awake()
        {
            Instance = this;
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            if (background != null) Destroy(background);
            if (headerBackground != null) Destroy(headerBackground);
        }

        private void Update()
        {
            if (Input.GetKeyDown(Plugin.ToggleKey))
            {
                visible = !visible;
                if (visible) Refresh(true);
            }
            if (visible && Time.unscaledTime >= nextScan)
            {
                nextScan = Time.unscaledTime + 0.5f;
                Refresh(false);
            }
            if (selectedEditing && GUI.GetNameOfFocusedControl() == "dpp_selected_input")
            {
                // Movement keys are read by the game's input system; consuming Unity
                // events in OnGUI prevents typing from triggering game hotkeys.
            }
        }

        private void OnGUI()
        {
            bool typing = IsAnyTextFieldFocused();
            if (typing)
            {
                VFInput.inputing = true;
                setGameInputFlag = true;
                Event current = Event.current;
                // Let IMGUI consume editing keys. Only swallow function/hotkey keys
                // that would otherwise reach the game while the field is focused.
                if (current != null && current.type == EventType.KeyDown &&
                    (current.keyCode == KeyCode.F1 || current.keyCode == KeyCode.F2 ||
                     current.keyCode == KeyCode.F3 || current.keyCode == KeyCode.F4 ||
                     current.keyCode == KeyCode.F5 || current.keyCode == KeyCode.F6 ||
                     current.keyCode == KeyCode.F7 || current.keyCode == KeyCode.F9 ||
                     current.keyCode == KeyCode.F10 || current.keyCode == KeyCode.F11 ||
                     current.keyCode == KeyCode.F12))
                    current.Use();
            }
            else if (setGameInputFlag)
            {
                VFInput.inputing = false;
                setGameInputFlag = false;
            }

            if (!visible)
            {
                if (Plugin.ShowSelectedPanel) DrawSelectedFacilityEditor();
                return;
            }
            EnsureStyles();
            GUI.depth = -1000;
            windowRect = GUI.Window(0xD50_0001, windowRect, DrawWindow, "", windowStyle);
            if (Plugin.ShowSelectedPanel) DrawSelectedFacilityEditor();
        }

        public bool IsPointerOverWindow
        {
            get
            {
                if (Event.current != null)
                {
                    Vector2 p = Event.current.mousePosition;
                    return visible && windowRect.Contains(p);
                }
                // Input.mousePosition uses bottom-left origin while IMGUI uses
                // top-left origin. Flip Y before hit testing.
                Vector3 mouse = Input.mousePosition;
                Vector2 guiPoint = new Vector2(mouse.x, Screen.height - mouse.y);
                return (visible && windowRect.Contains(guiPoint)) ||
                       (Plugin.ShowSelectedPanel && selectedEditing && new Rect(Screen.width - 374f, Screen.height - 229f, 350f, 112f).Contains(guiPoint));
            }
        }

        public void SyncSelection()
        {
            FacilityRef f;
            bool got = GameBridge.TryGetSelectedGenerator(out f) || GameBridge.TryGetSelectedExchanger(out f);
            if (!got)
            {
                selectedEditing = false;
                return;
            }
            long key = ((long)f.Kind << 32) ^ (uint)f.EntityId;
            if (!selectedEditing || key != lastSelectionEntity || editingPlanet != f.PlanetId)
            {
                BeginEdit(f, true);
                lastSelectionEntity = key;
            }
            selectedLabel = f.Name + "  #" + f.EntityId + "  ·  " + L("电网", "Grid") + " " + f.NetworkId;
        }

        private void DrawSelectedFacilityEditor()
        {
            // The embedded editor is intentionally placed above the bottom power
            // window rather than modifying its prefab. It follows the selected
            // facility and remains usable if another UI mod changes the original.
            // Styles must exist before the text field is drawn: a null style makes
            // Unity throw inside TextEditor.UpdateScrollOffset.
            EnsureStyles();
            FacilityRef f;
            bool got = GameBridge.TryGetSelectedGenerator(out f) || GameBridge.TryGetSelectedExchanger(out f);
            if (!got)
            {
                selectedEditing = false;
                return;
            }
            long key = ((long)f.Kind << 32) ^ (uint)f.EntityId;
            if (!selectedEditing || lastSelectionEntity != key) BeginEdit(f, true);
            selectedLabel = f.Name + " #" + f.EntityId;
            string selectedCapacity = GameBridge.FormatPower(f.Capacity);
            float width = 350f;
            float x = Mathf.Clamp(Screen.width - width - 24f, 12f, Screen.width - width - 12f);
            float y = Mathf.Clamp(Screen.height - 205f, 80f, Screen.height - 120f);
            Rect rect = new Rect(x, y, width, 104f);
            GUI.Box(rect, "", boxStyle);
            GUI.Label(new Rect(rect.x + 10, rect.y + 7, width - 20, 20), L("发电优先级", "Power priority") + " · " + selectedLabel, boldStyle);
            GUI.Label(new Rect(rect.x + 10, rect.y + 29, 110, 22), L("整数（越小越先）", "Integer (lower first)"), smallStyle);
            GUI.SetNextControlName("dpp_selected_input");
            inputText = GUI.TextField(new Rect(rect.x + 122, rect.y + 28, 82, 24), inputText, 12, fieldStyle);
            if (GUI.Button(new Rect(rect.x + 211, rect.y + 27, 60, 25), L("应用", "Apply"), buttonStyle))
                ApplyCurrent(false);
            if (GUI.Button(new Rect(rect.x + 276, rect.y + 27, 62, 25), L("同类", "Type"), buttonStyle))
                ApplyCurrent(true);
            if (GUI.Button(new Rect(rect.x + 12, rect.y + 53, 92, 22), L("恢复默认", "Use default"), buttonStyle))
                ResetSelected();
            applyToProtoDefault = GUI.Toggle(new Rect(rect.x + 110, rect.y + 56, 226, 20), applyToProtoDefault,
                L("同时作为本星球该建筑的新默认值", "Also use as this planet's default for this building"), smallStyle);
            GUI.Label(new Rect(rect.x + 10, rect.y + 80, width - 20, 18),
                L("当前出力/容量", "Current capacity") + ": " + selectedCapacity + "  ·  " + L("负值允许", "negative allowed"), smallStyle);
            HandleEnter(rect);
        }

        private void DrawWindow(int id)
        {
            EnsureStyles();
            Rect r = new Rect(12, 10, windowRect.width - 24, 32);
            GUI.Label(r, "⚡ " + L("电力调度优先级", "Power Dispatch Priority"), headerStyle);
            GUI.Label(new Rect(windowRect.width - 245, 16, 150, 20), GameBridge.LocalPlanetName + "  #" + GameBridge.LocalPlanetId, smallStyle);
            if (GUI.Button(new Rect(windowRect.width - 82, 12, 62, 25), "×", buttonStyle)) visible = false;

            GUI.Label(new Rect(16, 43, windowRect.width - 32, 20),
                L("数值越小越先发电；相同优先级按可用容量比例分担。支持 int32 正数、0、负数。",
                  "Lower integers dispatch first; equal priorities share load by available capacity. Full signed int32 range."), smallStyle);

            int oldTab = tab;
            tab = GUI.Toolbar(new Rect(16, 68, 330, 28), tab, new[] { L("按建筑类型", "By building type"), L("逐台设施", "Facilities"), L("帮助 / 关于", "Help / About") }, buttonStyle);
            if (oldTab != tab) status = "";

            if (tab == 0) DrawTypeTab();
            else if (tab == 1) DrawFacilityTab();
            else DrawHelpTab();

            if (status.Length > 0 && Time.unscaledTime >= statusUntil) status = "";
            GUI.Label(new Rect(16, windowRect.height - 30, windowRect.width - 32, 22), status, smallStyle);
            GUI.DragWindow(new Rect(0, 0, windowRect.width - 100, 42));
        }

        private void DrawTypeTab()
        {
            float y = 106;
            includeOffline = GUI.Toggle(new Rect(18, y, 170, 22), includeOffline, L("包含当前无容量设施", "Include zero-capacity"), smallStyle);
            showOnlyOverridden = GUI.Toggle(new Rect(190, y, 180, 22), showOnlyOverridden, L("仅显示已覆盖", "Only overridden"), smallStyle);
            GUI.Label(new Rect(388, y + 2, 48, 20), L("搜索", "Search"), smallStyle);
            GUI.SetNextControlName("dpp_search_types");
            search = GUI.TextField(new Rect(434, y, 190, 23), search, fieldStyle);
            if (GUI.Button(new Rect(632, y - 1, 100, 25), L("刷新", "Refresh"), buttonStyle)) Refresh(true);

            y += 32;
            GUI.Label(new Rect(20, y, 230, 20), L("建筑 / 类型", "Building / type"), boldStyle);
            GUI.Label(new Rect(278, y, 70, 20), L("数量", "Count"), boldStyle);
            GUI.Label(new Rect(348, y, 120, 20), L("优先级范围", "Priority range"), boldStyle);
            GUI.Label(new Rect(474, y, 116, 20), L("可用容量", "Capacity"), boldStyle);
            GUI.Label(new Rect(596, y, 140, 20), L("设为（整数）并批量应用", "Set integer & apply"), boldStyle);
            y += 23;

            List<TypeGroup> visibleGroups = new List<TypeGroup>();
            for (int i = 0; i < groups.Count; i++)
            {
                TypeGroup g = groups[i];
                FacilityKind gk = g.Kind ?? FacilityKind.Generator;
                if (showOnlyOverridden && g.MinPriority == g.MaxPriority &&
                    g.MinPriority == Plugin.GetDefault(gk) && !Plugin.Store.HasProtoDefault(GameBridge.LocalPlanetId, gk, g.ProtoId)) continue;
                if (!string.IsNullOrEmpty(search) && g.Name.IndexOf(search, StringComparison.CurrentCultureIgnoreCase) < 0 &&
                    g.ProtoId.ToString(CultureInfo.InvariantCulture).IndexOf(search, StringComparison.Ordinal) < 0) continue;
                visibleGroups.Add(g);
            }
            Rect view = new Rect(12, y, windowRect.width - 24, windowRect.height - y - 82);
            Rect content = new Rect(0, 0, view.width - 18, Mathf.Max(view.height, visibleGroups.Count * 43 + 8));
            typeScroll = GUI.BeginScrollView(view, typeScroll, content, false, true);
            for (int i = 0; i < visibleGroups.Count; i++)
            {
                TypeGroup g = visibleGroups[i];
                Rect row = new Rect(6, 5 + i * 43, content.width - 18, 37);
                GUI.Box(row, "", boxStyle);
                GUI.Label(new Rect(row.x + 8, row.y + 3, 250, 18), g.Name, labelStyle);
                GUI.Label(new Rect(row.x + 8, row.y + 20, 250, 15),
                    (g.Kind == FacilityKind.Exchanger ? L("能量枢纽放电", "Exchanger discharge") : L("发电站", "Generator")) + " · ID " + g.ProtoId, smallStyle);
                GUI.Label(new Rect(row.x + 266, row.y + 10, 54, 20), g.Count.ToString(), labelStyle);
                GUI.Label(new Rect(row.x + 336, row.y + 10, 130, 20), g.MinPriority == g.MaxPriority ? g.MinPriority.ToString() : g.MinPriority + " … " + g.MaxPriority, labelStyle);
                GUI.Label(new Rect(row.x + 462, row.y + 10, 128, 20), GameBridge.FormatPower(g.Capacity), smallStyle);
                long groupKey = ((long)g.Kind << 32) ^ (uint)g.ProtoId;
                if (!groupInputs.TryGetValue(groupKey, out string groupText))
                {
                    groupText = PriorityData.Format(g.MinPriority == g.MaxPriority ? g.MinPriority : Plugin.GetDefault(g.Kind ?? FacilityKind.Generator));
                    groupInputs[groupKey] = groupText;
                }
                GUI.SetNextControlName("dpp_group_" + groupKey);
                groupText = GUI.TextField(new Rect(row.x + 588, row.y + 6, 62, 24), groupText, 12, fieldStyle);
                groupInputs[groupKey] = groupText;
                g.Input = groupText;
                if (GUI.Button(new Rect(row.x + 656, row.y + 5, 76, 26), L("应用", "Apply"), buttonStyle))
                    ApplyGroup(g, false);
            }
            GUI.EndScrollView();

            float by = windowRect.height - 65;
            if (GUI.Button(new Rect(18, by, 130, 27), L("撤销上次批量", "Undo last batch"), buttonStyle)) UndoBatch();
            GUI.SetNextControlName("dpp_all_kind");
            allKindInput = GUI.TextField(new Rect(156, by + 1, 58, 25), allKindInput, 12, fieldStyle);
            if (GUI.Button(new Rect(220, by, 140, 27), L("全部电站设为", "All generators ="), buttonStyle)) SetAllOfKind(FacilityKind.Generator);
            if (GUI.Button(new Rect(367, by, 140, 27), L("全部枢纽设为", "All exchangers ="), buttonStyle)) SetAllOfKind(FacilityKind.Exchanger);
            if (GUI.Button(new Rect(514, by, 210, 27), L("恢复本星球全部默认", "Reset planet to defaults"), buttonStyle)) ResetPlanet();
        }

        private void DrawFacilityTab()
        {
            float y = 106;
            GUI.Label(new Rect(18, y + 2, 50, 20), L("筛选", "Filter"), smallStyle);
            GUI.SetNextControlName("dpp_search_facilities");
            search = GUI.TextField(new Rect(70, y, 220, 23), search, fieldStyle);
            includeOffline = GUI.Toggle(new Rect(306, y + 2, 160, 22), includeOffline, L("包含无容量", "Zero capacity"), smallStyle);
            showOnlyOverridden = GUI.Toggle(new Rect(472, y + 2, 170, 22), showOnlyOverridden, L("仅已覆盖", "Only overridden"), smallStyle);
            if (GUI.Button(new Rect(650, y - 1, 84, 25), L("刷新", "Refresh"), buttonStyle)) Refresh(true);
            y += 32;
            GUI.Label(new Rect(20, y, 230, 20), L("设施", "Facility"), boldStyle);
            GUI.Label(new Rect(276, y, 60, 20), L("实体", "Entity"), boldStyle);
            GUI.Label(new Rect(342, y, 55, 20), L("电网", "Grid"), boldStyle);
            GUI.Label(new Rect(402, y, 116, 20), L("容量", "Capacity"), boldStyle);
            GUI.Label(new Rect(526, y, 190, 20), L("优先级（输入后点应用）", "Priority (enter then apply)"), boldStyle);
            y += 23;

            Rect view = new Rect(12, y, windowRect.width - 24, windowRect.height - y - 48);
            Rect content = new Rect(0, 0, view.width - 18, Mathf.Max(view.height, filtered.Count * 39 + 8));
            facilityScroll = GUI.BeginScrollView(view, facilityScroll, content, false, true);
            for (int i = 0; i < filtered.Count; i++)
            {
                FacilityRef f = filtered[i];
                string control = "dpp_row_" + (int)f.Kind + "_" + f.EntityId;
                if (!rowInputs.TryGetValue(control, out string rowText))
                {
                    rowText = PriorityData.Format(f.Priority);
                    rowInputs[control] = rowText;
                }
                Rect row = new Rect(6, 4 + i * 39, content.width - 18, 33);
                GUI.Box(row, "", boxStyle);
                GUI.Label(new Rect(row.x + 8, row.y + 7, 258, 20), f.Name, labelStyle);
                GUI.Label(new Rect(row.x + 264, row.y + 7, 72, 20), "#" + f.EntityId, smallStyle);
                GUI.Label(new Rect(row.x + 338, row.y + 7, 54, 20), f.NetworkId.ToString(), labelStyle);
                GUI.Label(new Rect(row.x + 398, row.y + 7, 126, 20), GameBridge.FormatPower(f.Capacity), smallStyle);
                GUI.SetNextControlName(control);
                rowText = GUI.TextField(new Rect(row.x + 526, row.y + 4, 74, 24), rowText, 12, fieldStyle);
                rowInputs[control] = rowText;
                if (GUI.Button(new Rect(row.x + 608, row.y + 3, 62, 26), L("应用", "Apply"), buttonStyle))
                    ApplyRow(f, rowText, false);
                if (GUI.Button(new Rect(row.x + 675, row.y + 3, 64, 26), L("同类", "Type"), buttonStyle))
                    ApplyRow(f, rowText, true);
            }
            GUI.EndScrollView();
        }

        private void DrawHelpTab()
        {
            float x = 22, y = 112, w = windowRect.width - 48;
            GUI.Label(new Rect(x, y, w, 26), L("使用方法", "How to use"), boldStyle); y += 30;
            string[] lines =
            {
                L("1. 选中发电站或能量枢纽，在其旁的小面板输入整数并应用。", "1. Select a generator or energy exchanger and set its integer in the small panel."),
                L("2. 点击“同类”会把数值应用到当前星球、相同建筑原型的所有对应设施。", "2. “Type” applies the value to every matching building prototype on this planet."),
                L("3. 按 F8（可在配置中修改）打开星球管理器，按类型或逐台批量设置。", "3. Press F8 (configurable) for the planet manager and per-type/facility tools."),
                L("4. 数值越小越优先；相同数值共享当前电网负载，不会反复启停。", "4. Lower values run first; equal values share the grid load proportionally."),
                L("5. 支持 -2147483648 至 2147483647。修改后下一个电力逻辑帧生效。", "5. Full signed int32 range. Changes take effect on the next power simulation tick."),
                L("6. 优先级随存档保存；自动存档、另存为、最后退出均有独立侧车文件。", "6. Settings follow saves, including autosave, save-as and last-exit sidecar files."),
                L("7. 卸载本模组不会破坏原版存档；删除 .dpprio 侧车会丢失本模组设置。", "7. Removing this mod leaves vanilla saves readable; deleting .dpprio loses settings."),
                L("8. 与其他电力 mod 共用时，若其完全重写 PowerSystem.GameTick，可能需调整兼容设置。", "8. Mods that fully replace PowerSystem.GameTick may require a compatibility update."),
            };
            foreach (string line in lines)
            {
                GUI.Label(new Rect(x, y, w, 42), line, labelStyle);
                y += 38;
            }
            y += 8;
            string dispatchState = !Plugin.ModEnabled ? L("已在配置中停用（原版比例）", "disabled in config (vanilla ratios)") :
                Plugin.DispatchPatchHealthy ? L("调度补丁已安装，进入电网后按优先级分配", "dispatch hook installed; active when a grid ticks") :
                L("调度补丁未生效，正在使用原版比例；请查看 LogOutput.log", "dispatch hook unavailable; vanilla ratios (see LogOutput.log)");
            GUI.color = Plugin.DispatchPatchHealthy && Plugin.ModEnabled ? new Color(0.65f, 1f, 0.7f) : new Color(1f, 0.78f, 0.55f);
            GUI.Label(new Rect(x, y, w, 22), dispatchState, smallStyle); y += 23;
            GUI.color = Color.white;
            GUI.Label(new Rect(x, y, w, 24), L("配置默认：电站", "Defaults: generators") + " " + Plugin.GeneratorDefault + " / " + L("枢纽放电", "exchanger discharge") + " " + Plugin.ExchangerDefault, smallStyle); y += 28;
            GUI.Label(new Rect(x, y, w, 24), "DspPowerPriority v" + Plugin.PluginVersion + " · " + Plugin.Author, smallStyle);
        }

        private void ResetSelected()
        {
            if (editingEntity <= 0 || editingPlanet <= 0)
            {
                SetStatus(L("请先选择一座设施。", "Select a facility first."));
                return;
            }
            PushUndo(editingPlanet);
            Plugin.Store.Reset(editingPlanet, editingKind, editingEntity, editingProto, false);
            inputText = Plugin.Store.Get(editingPlanet, editingKind, editingEntity, editingProto).ToString(CultureInfo.InvariantCulture);
            SetStatus(L("已清除单体覆盖；使用原型或全局默认值。", "Per-facility override cleared; prototype/global default used."));
            Refresh(true);
        }

        private void ApplyCurrent(bool wholeType)
        {
            int value;
            if (!PriorityData.TryParse(inputText, out value))
            {
                SetStatus(L("请输入有效整数（-2147483648 ~ 2147483647）。", "Enter a valid int32 integer."));
                return;
            }
            if (!GameBridge.GameReady)
            {
                SetStatus(L("请先进入一个有工厂的星球。", "Enter a planet with a factory first."));
                return;
            }
            Refresh(true);
            if (wholeType)
            {
                // Re-read the live selection so a stale editor cannot apply a
                // batch to the previously inspected building.
                FacilityRef selected;
                if (GameBridge.TryGetSelectedGenerator(out selected) || GameBridge.TryGetSelectedExchanger(out selected))
                {
                    editingPlanet = selected.PlanetId;
                    editingProto = selected.ProtoId;
                    editingKind = selected.Kind;
                    editingEntity = selected.EntityId;
                }
                facilities = GameBridge.ScanLocalPlanet(true);
                int beforeCount = CountMatching(editingPlanet, editingProto, editingKind);
                PushUndo(editingPlanet);
                int count = CaptureBatch(editingPlanet, editingProto, editingKind, value);
                if (applyToProtoDefault && editingProto > 0)
                    Plugin.Store.Set(editingPlanet, editingKind, editingEntity, editingProto, value, true);
                SetStatus(string.Format(L("已将 {0} 台同类设施设为 {1}。", "Applied {0} matching facilities = {1}."), count > 0 ? count : beforeCount, value));
            }
            else
            {
                int old = Plugin.Store.Get(editingPlanet, editingKind, editingEntity, editingProto);
                Plugin.Store.Set(editingPlanet, editingKind, editingEntity, editingProto, value, applyToProtoDefault);
                SetStatus(string.Format(L("实体 #{0}：{1} → {2}", "Entity #{0}: {1} → {2}"), editingEntity, old, value));
            }
            SyncAfterEdit();
        }

        private void ApplyRow(FacilityRef f, string text, bool wholeType)
        {
            int value;
            if (!PriorityData.TryParse(text, out value))
            {
                SetStatus(L("请输入有效整数。", "Enter a valid integer."));
                return;
            }
            editingPlanet = f.PlanetId;
            editingEntity = f.EntityId;
            editingKind = f.Kind;
            editingProto = f.ProtoId;
            inputText = text;
            if (wholeType)
            {
                PushUndo(f.PlanetId);
                int count = CaptureBatch(f.PlanetId, f.ProtoId, f.Kind, value);
                SetStatus(string.Format(L("已将 {0} 台同类设施设为 {1}。", "Applied {0} matching facilities = {1}."), count, value));
            }
            else
            {
                Plugin.Store.Set(f.PlanetId, f.Kind, f.EntityId, f.ProtoId, value, false);
                SetStatus(string.Format(L("实体 #{0} → {1}", "Entity #{0} → {1}"), f.EntityId, value));
            }
            rowInputs["dpp_row_" + (int)f.Kind + "_" + f.EntityId] = PriorityData.Format(value);
            Refresh(true);
        }

        private void ApplyGroup(TypeGroup g, bool allKinds)
        {
            int value;
            if (!PriorityData.TryParse(g.Input, out value))
            {
                SetStatus(L("该类型包含无效整数。", "Invalid integer for this type."));
                return;
            }
            int planetId = GameBridge.LocalPlanetId;
            facilities = GameBridge.ScanLocalPlanet(true);
            PushUndo(planetId);
            int count = CaptureBatch(planetId, g.ProtoId, g.Kind, value);
            SetStatus(string.Format(L("已更新 {0} 台：{1} = {2}", "Updated {0} facilities: {1} = {2}"), count, g.Name, value));
            Refresh(true);
        }

        private int CountMatching(int planetId, int protoId, FacilityKind? kind)
        {
            int count = 0;
            for (int i = 0; i < facilities.Count; i++)
            {
                FacilityRef f = facilities[i];
                if (f.PlanetId == planetId && f.ProtoId == protoId && (!kind.HasValue || f.Kind == kind.Value)) count++;
            }
            return count;
        }

        private int CaptureBatch(int planetId, int protoId, FacilityKind? kind, int newValue)
        {
            int count = 0;
            for (int i = 0; i < facilities.Count; i++)
            {
                FacilityRef f = facilities[i];
                if (f.PlanetId != planetId || f.ProtoId != protoId) continue;
                if (kind.HasValue && f.Kind != kind.Value) continue;
                Plugin.Store.Set(planetId, f.Kind, f.EntityId, f.ProtoId, newValue, false);
                count++;
            }
            return count;
        }

        private void SetAllOfKind(FacilityKind kind)
        {
            string title = kind == FacilityKind.Generator ? L("所有发电站", "all generators") : L("所有能量枢纽", "all exchangers");
            if (!PriorityData.TryParse(allKindInput, out int value))
            {
                SetStatus(L("请先在底部输入有效的批量整数。", "Enter a valid batch integer at the bottom first."));
                return;
            }
            int planetId = GameBridge.LocalPlanetId;
            facilities = GameBridge.ScanLocalPlanet(true);
            PushUndo(planetId);
            int count = 0;
            for (int i = 0; i < facilities.Count; i++)
            {
                FacilityRef f = facilities[i];
                if (f.PlanetId != planetId || f.Kind != kind) continue;
                Plugin.Store.Set(planetId, f.Kind, f.EntityId, f.ProtoId, value, false);
                count++;
            }
            SetStatus(string.Format(L("已将 {0} 台{1}设为 {2}。", "Set {0} {1} to {2}."), count, title, value));
            Refresh(true);
        }

        private void ResetPlanet()
        {
            int planetId = GameBridge.LocalPlanetId;
            PlanetPriorities p = Plugin.Store.GetPlanet(planetId, false);
            if (p == null) { SetStatus(L("本星球没有已保存的覆盖。", "No overrides on this planet.")); return; }
            PushUndo(planetId);
            Plugin.Store.RestorePlanet(planetId, null);
            SetStatus(L("已恢复本星球默认值。", "Planet defaults restored."));
            Refresh(true);
        }

        private void PushUndo(int planetId)
        {
            undoSnapshot = Plugin.Store.ClonePlanet(planetId);
            undoPlanet = planetId;
            hasUndo = true;
        }

        private void UndoBatch()
        {
            if (!hasUndo) { SetStatus(L("没有可撤销的批量操作。", "No batch to undo.")); return; }
            Plugin.Store.RestorePlanet(undoPlanet, undoSnapshot);
            undoSnapshot = null;
            hasUndo = false;
            SetStatus(L("已撤销上一次批量操作。", "Reverted the last batch operation."));
            Refresh(true);
        }

        private void BeginEdit(FacilityRef f, bool selected)
        {
            editingEntity = f.EntityId;
            editingKind = f.Kind;
            editingProto = f.ProtoId;
            editingPlanet = f.PlanetId;
            inputText = PriorityData.Format(f.Priority);
            selectedEditing = selected;
        }

        private void SyncAfterEdit()
        {
            Refresh(true);
            FacilityRef f;
            if (GameBridge.TryGetSelectedGenerator(out f) || GameBridge.TryGetSelectedExchanger(out f))
            {
                lastSelectionEntity = ((long)f.Kind << 32) ^ (uint)f.EntityId;
                BeginEdit(f, true);
            }
        }

        private void Refresh(bool force)
        {
            if (!GameBridge.GameReady)
            {
                facilities.Clear();
                groups.Clear();
                filtered.Clear();
                return;
            }
            facilities = GameBridge.ScanLocalPlanet(true);
            RebuildGroups();
            RebuildFiltered();
        }

        private void RebuildGroups()
        {
            groups.Clear();
            Dictionary<long, TypeGroup> map = new Dictionary<long, TypeGroup>();
            int planetId = GameBridge.LocalPlanetId;
            for (int i = 0; i < facilities.Count; i++)
            {
                FacilityRef f = facilities[i];
                long key = ((long)f.Kind << 32) ^ (uint)f.ProtoId;
                TypeGroup g;
                if (!map.TryGetValue(key, out g))
                {
                    g = new TypeGroup { ProtoId = f.ProtoId, Kind = f.Kind, Name = f.Name, MinPriority = int.MaxValue, MaxPriority = int.MinValue };
                    g.Input = PriorityData.Format(Plugin.GetDefault(f.Kind));
                    map[key] = g;
                    groups.Add(g);
                }
                int p = Plugin.Store.Get(planetId, f.Kind, f.EntityId, f.ProtoId);
                g.Count++;
                g.Capacity += Math.Max(0, f.Capacity);
                if (p < g.MinPriority) g.MinPriority = p;
                if (p > g.MaxPriority) g.MaxPriority = p;
            }
            groups.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCulture));
        }

        private void RebuildFiltered()
        {
            filtered.Clear();
            string q = search == null ? "" : search.Trim();
            int planetId = GameBridge.LocalPlanetId;
            for (int i = 0; i < facilities.Count; i++)
            {
                FacilityRef f = facilities[i];
                if (!includeOffline && f.Capacity <= 0) continue;
                int p = Plugin.Store.Get(planetId, f.Kind, f.EntityId, f.ProtoId);
                if (showOnlyOverridden && !Plugin.Store.IsOverridden(planetId, f.Kind, f.EntityId) &&
                    !Plugin.Store.HasProtoDefault(planetId, f.Kind, f.ProtoId)) continue;
                if (q.Length > 0 && f.Name.IndexOf(q, StringComparison.CurrentCultureIgnoreCase) < 0 &&
                    f.EntityId.ToString(CultureInfo.InvariantCulture).IndexOf(q, StringComparison.Ordinal) < 0 &&
                    f.ProtoId.ToString(CultureInfo.InvariantCulture).IndexOf(q, StringComparison.Ordinal) < 0) continue;
                f.Priority = p;
                filtered.Add(f);
            }
            filtered.Sort((a, b) =>
            {
                int c = a.ProtoId.CompareTo(b.ProtoId);
                return c != 0 ? c : a.EntityId.CompareTo(b.EntityId);
            });
        }

        private bool IsAnyTextFieldFocused()
        {
            string focused = GUI.GetNameOfFocusedControl();
            if (string.IsNullOrEmpty(focused)) return false;
            return focused == "dpp_selected_input" || focused == "dpp_all_kind" ||
                   focused.StartsWith("dpp_row_", StringComparison.Ordinal) ||
                   focused.StartsWith("dpp_group_", StringComparison.Ordinal) ||
                   focused == "dpp_search_types" || focused == "dpp_search_facilities";
        }

        private void HandleEnter(Rect rect)
        {
            Event e = Event.current;
            if (e.type == EventType.KeyDown && (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter))
            {
                if (GUI.GetNameOfFocusedControl() == "dpp_selected_input")
                {
                    ApplyCurrent(false);
                    e.Use();
                }
            }
        }

        private void SetStatus(string text)
        {
            status = text;
            statusUntil = Time.unscaledTime + 6f;
        }

        private static string L(string zh, string en)
        {
            try
            {
                int lcid = Localization.CurrentLanguageLCID;
                // 2052 = zh-CN, 3076 = zh-HK, 1028 = zh-TW.
                return lcid == 2052 || lcid == 1028 || lcid == 3076 ? zh : en;
            }
            catch { return zh; }
        }

        private void EnsureStyles()
        {
            // Rebuild when the active skin changes or a cached texture was destroyed:
            // text fields must never receive a style whose font or background is gone.
            if (stylesReady && ReferenceEquals(styleSkin, GUI.skin) && background != null && headerBackground != null) return;
            stylesReady = true;
            styleSkin = GUI.skin;
            if (background != null) Destroy(background);
            if (headerBackground != null) Destroy(headerBackground);
            background = MakeTexture(2, 2, new Color(0.055f, 0.075f, 0.095f, 0.97f));
            headerBackground = MakeTexture(2, 2, new Color(0.10f, 0.20f, 0.27f, 0.98f));
            windowStyle = new GUIStyle(GUI.skin.window) { normal = { background = background }, onNormal = { background = background }, padding = new RectOffset(8, 8, 8, 8) };
            headerStyle = new GUIStyle(GUI.skin.label) { fontSize = 17, fontStyle = FontStyle.Bold, normal = { textColor = new Color(0.45f, 0.85f, 1f) } };
            labelStyle = new GUIStyle(GUI.skin.label) { fontSize = 12, wordWrap = true, normal = { textColor = new Color(0.88f, 0.92f, 0.95f) } };
            smallStyle = new GUIStyle(GUI.skin.label) { fontSize = 11, wordWrap = true, normal = { textColor = new Color(0.66f, 0.75f, 0.80f) } };
            boldStyle = new GUIStyle(labelStyle) { fontStyle = FontStyle.Bold };
            buttonStyle = new GUIStyle(GUI.skin.button) { fontSize = 11, fixedHeight = 0, normal = { textColor = Color.white }, hover = { textColor = new Color(0.55f, 0.9f, 1f) } };
            textStyle = new GUIStyle(labelStyle);
            fieldStyle = new GUIStyle(GUI.skin.textField) { fontSize = 12, alignment = TextAnchor.MiddleLeft };
            boxStyle = new GUIStyle(GUI.skin.box) { normal = { background = headerBackground } };
        }

        private static Texture2D MakeTexture(int w, int h, Color color)
        {
            Texture2D t = new Texture2D(w, h, TextureFormat.RGBA32, false);
            Color[] pixels = new Color[w * h];
            for (int i = 0; i < pixels.Length; i++) pixels[i] = color;
            t.SetPixels(pixels);
            t.Apply();
            return t;
        }
    }
}
