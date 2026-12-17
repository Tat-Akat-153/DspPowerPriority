# DSP Power Priority / 戴森球计划：电力调度优先级

**作者 / Author:** [Tat-Akat-153](https://github.com/Tat-Akat-153)  
**版本 / Version:** 1.1.0  
**加载器 / Loader:** BepInEx 5.4.17+（5.x）  
**游戏 / Game:** Dyson Sphere Program / 戴森球计划  
**许可证 / License:** MIT

为所有发电站和能量枢纽放电提供**逐设施、可正可负的整数优先级**。数值越小越先发电；同一优先级的机组按当前可用容量比例分担电网负载。支持当前星球同建筑类型批量设置、全部电站/枢纽批量设置、逐台管理和撤销。

Set **signed integer priorities for every generator and energy exchanger**. Lower values dispatch first; equal priorities share the grid load proportionally by current available capacity. Includes selected-facility controls, planet-wide per-type and per-entity tools, batch undo, search/filtering and save-linked persistence.

> 不需要 LDBTool、CommonAPI 或 DSPModSave。它们可以共存，但不是必需依赖。  
> No hard dependency on LDBTool, CommonAPI or DSPModSave. They are supported as optional companions, not requirements.

---

## 功能 / Features

- **完整 int32 范围**：`-2147483648` 到 `2147483647`，可以输入负数、`0` 和正数。
- **统一调度发电站与能量枢纽放电**：可以决定普通电站和枢纽谁先供电，而不只是分别调整同类电站。
- **容量比例分配**：相同优先级的发电机不会按列表顺序一台灌满再开下一台，而是按天气、燃料、射线接收、透镜和储能状态计算出的当前容量比例分担。
- **单体设置**：打开发电站或能量枢纽面板，在旁边的“发电优先级”小面板输入整数并应用；回车也可应用。
- **同类批量**：点击“同类 / Type”，把数值应用到**当前星球、相同建筑原型、相同设施类型**的所有设施，包括当前离线、无容量或被筛选隐藏的设施。
- **星球管理器**：按 **F8** 打开，可在“按建筑类型”和“逐台设施”页查看电网编号、当前容量、优先级范围并修改。
- **全部电站 / 全部枢纽**：在管理器底部输入整数后一键应用到当前星球该大类的全部设施。
- **搜索与筛选**：按建筑名、原型 ID、实体 ID 搜索；可选择是否包含零容量设施、是否只看显式覆盖。
- **撤销上一次批量操作**：整星球快照，能够完整恢复显式优先级和类型默认值。
- **随存档保存**：优先级写入与存档同名的 `.dpprio` 侧车文件；手动保存、另存为、自动存档和最后退出均会处理。
- **拆除清理**：拆除设施时清除该实体的显式设置，降低实体 ID 复用造成的继承风险。
- **安全回退**：如果游戏更新导致 IL 匹配失败，会记录错误并保留原版调度；也可以在配置中关闭模组功能。
- **中英文界面**：根据游戏语言自动选择中文或英文；建筑名称使用游戏当前本地化文本。

---

## 安装 / Installation

### 方式一：Thunderstore / r2modman

使用 Thunderstore 兼容的 mod manager 安装 `TatAkat153-DspPowerPriority`。唯一必需依赖是 `xiaoye97-BepInEx-5.4.17`。

### 方式二：手动安装

1. 安装 BepInEx 5.x（推荐 5.4.17 或更新的 5.x）。
2. 解压 `DspPowerPriority.zip`。
3. 将 `DspPowerPriority` 文件夹放入：

   ```text
   Dyson Sphere Program/BepInEx/plugins/
   ```

4. 最终结构应类似：

   ```text
   BepInEx/
     plugins/
       DspPowerPriority/
         DspPowerPriority.dll
         info.json
         manifest.json
         icon.png
         README.md
         CHANGELOG.md
   ```

5. 启动游戏。第一次运行后会生成配置：

   ```text
   BepInEx/config/tat.akat153.dsppowerpriority.cfg
   ```

---

## 使用 / Usage

### 单座设施

1. 在星球上选中一座发电站或能量枢纽。
2. 在旁边的优先级面板中输入整数。
3. 点击“应用 / Apply”或按回车。
4. 若希望以后在该星球新建的同类型建筑也使用这个值，勾选“同时作为本星球该建筑的新默认值”。

### 当前星球同类批量设置

- 在选中设施的小面板点击“同类 / Type”；或
- 按 **F8** → “按建筑类型”，找到对应建筑，输入整数并点击“应用”。

批量范围始终是**当前所在星球**，不会修改其他星球。即使设施当前无容量、离线或被搜索条件隐藏，也会包含在同原型批量操作中。

### 逐台修改

按 **F8** → “逐台设施”。每一行都有独立输入框和“应用 / 同类”按钮。

### 优先级规则

```text
-100  先发电
  -1  较先
   0  默认电站
  10  较后
 100  最后
```

- 数值越小越先使用。
- 同一电网内，低优先级组的可用容量不足以承担剩余负载时，才会使用更高数值组。
- 同一数值组按各设施当前可用容量比例分配。
- 修改后在下一次电力逻辑结算生效，通常无需重新进入游戏。
- 电力隔离的不同电网分别计算，不会跨电网调配。

### 默认值

BepInEx 配置中的默认值是全局初始值：

| 配置项 | 默认值 | 含义 |
|---|---:|---|
| `Priorities/GeneratorDefault` | `0` | 普通发电站的初始优先级 |
| `Priorities/ExchangerDefault` | `-1` | 能量枢纽放电的初始优先级，尽量保持原版先使用枢纽的行为 |
| `General/Enabled` | `true` | 是否启用优先级调度 |
| `UI/ToggleHotkey` | `F8` | 打开星球管理器的 Unity KeyCode |
| `UI/ShowSelectedFacilityEditor` | `true` | 是否显示选中设施的小面板 |
| `Debug/VerboseLogging` | `false` | 输出更多诊断信息 |

已经保存到设施或建筑原型的显式值优先于配置默认值。修改配置默认值不会批量覆盖已有存档中的显式设置。

---

## 存档与卸载 / Saves and uninstall

优先级保存在存档相同目录下的独立侧车文件中：

```text
<存档名>.save
<存档名>.dpprio
```

- 不需要修改原版 `.save` 的二进制结构。
- 删除本模组后，原版存档仍可正常读取；只是不再应用优先级。
- 如果要彻底删除某套存档的模组设置，请在删除存档时一并删除对应 `.dpprio`。
- 自动存档会同步轮转 `_autosave_0` 至 `_autosave_3` 的侧车。
- 请不要在游戏正在写入存档时手动复制或重命名 `.dpprio`。
- 如需迁移存档，请同时复制 `.save` 与 `.dpprio`。

---

## 兼容性 / Compatibility

- 编译参考版本：DysonSphereProgram.GameLibs `0.10.35.29659-r.0`。
- **验证范围**：Release 编译、核心调度/随机顺序/存档测试已通过；当前构建环境没有 Windows 游戏本体，因此未进行实机启动和画面操作验证。NuGet 游戏参考程序集的 `GameTick` 只有方法占位体，真实 IL 结构检查会在游戏内打补丁前执行。
- 使用签名识别 `PowerSystem.GameTick` 中发电站与能量枢纽的最终分配点，不使用固定 IL 偏移。
- 与 LDBTool、CommonAPI、DSPModSave **无硬依赖**。
- 若其他模组只是增量修改同一方法，Harmony 通常可以共同工作。
- 若其他模组完全替换或大幅重写 `PowerSystem.GameTick`，本模组可能检测不到预期模式。此时会保留原版调度并在 `BepInEx/LogOutput.log` 中记录原因。
- 联机模式建议所有玩家安装相同版本；主机负责实际电力模拟。未安装的客户端可能看到不同的本地界面显示。

---

## 从源码构建 / Build from source

需要 .NET SDK 8 或兼容的 MSBuild。项目通过 BepInEx NuGet 源获取游戏参考程序集。

```bash
dotnet restore
dotnet build DspPowerPriority.csproj -c Release
dotnet run --project tests/PriorityCoreTests.csproj -c Release
```

输出：

```text
bin/Release/DspPowerPriority.dll
```

可指定其他游戏库版本：

```bash
dotnet build -c Release -p:GameLibsVersion=0.10.35.29659-r.0
```

---

## 项目结构 / Project layout

```text
src/PriorityCore.cs             整数解析、容量分组与比例规划
src/DispatchState.cs            每电网的调度上下文
src/PowerSystemGameTickPatch.cs 签名校验与 Harmony IL 补丁
src/PriorityStore.cs            星球/实体/原型设置与侧车存档
src/GameBridge.cs               游戏 API 适配与设施扫描
src/PriorityUI.cs               IMGUI 管理器与选中设施编辑
src/LifecyclePatches.cs         存档、自动存档、删档与拆除清理
tests/                          无游戏依赖的算法和存档测试
```

---

## 更新日志 / Changelog

见 [CHANGELOG.md](CHANGELOG.md)。

## 问题反馈 / Issues

请在 [GitHub Issues](https://github.com/Tat-Akat-153/DspPowerPriority/issues) 提交问题，并附上：

- 游戏版本与 BepInEx 版本；
- 本模组版本；
- `BepInEx/LogOutput.log`；
- 复现步骤、建筑类型、所在星球与电网情况；
- 若涉及存档，请说明是否安装其他电力/联机 mod。

## 许可证 / License

MIT，详见 [LICENSE](LICENSE)。
