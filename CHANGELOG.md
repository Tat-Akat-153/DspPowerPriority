# 更新日志 / Changelog

All notable changes to this project are documented here.

## [1.1.1] - 2026-12-18

### Fixed

- Removed an extra `ldarg.0` from the generated ratio-getter call. The emitted stack now exactly matches `Get*(double vanillaRatio, PowerSystem, ref Component, long remainingDemand)`.
- Added a release-time plugin IL signature check for both generator/exchanger getters and their Begin helpers.

## [1.1.0] - 2026-12-18

### Added

- One-click **Use default** action for a selected facility, clearing only its per-entity override while preserving planet prototype and global defaults.
- Randomized dispatch tests (300 seeded scenarios), demand conservation checks and a 4096-distinct-priority performance test.
- Save-sidecar aggregate entry limits and stricter malformed-file handling.
- Save export for `SaveAsLastExit` and `AutoSaveAfterErrored`, and state reset before loading another save.

### Fixed

- Corrected the generated IL for component-address-based ratio hooks: the pool/index sequence is rebuilt before each helper call instead of leaving an invalid stack value.
- Multiple ratio branches feeding the same generator allocation (notably clean-energy and ordinary-fuel paths) are all discovered and patched.
- IL site instructions are snapshotted before inserting earlier hooks, so patching two branches cannot corrupt later local-variable references.
- Network changes now invalidate and rebuild the dispatch planner instead of reusing another network's state.
- Corrected IMGUI mouse hit testing by flipping Unity's bottom-left mouse coordinates; clicks on the manager no longer leak into the game.
- Gave the two search fields distinct control names, preventing keyboard focus from jumping between pages.
- Re-read the live selected facility before a Type batch, preventing a stale editor from changing the wrong prototype.
- Invalid/deleted selected components are rejected before reading entity data.
- Save deletion now handles both `fileInfo.Name` forms with and without `.save`.
- Capacity display now follows the vanilla generator-window scale instead of multiplying by an extra factor of 60.

### Changed

- Priority lookup now uses sorted buckets plus a segment tree for higher-priority remaining-capacity sums, avoiding a scan of every distinct priority on each facility.
- The IL validator explicitly reports `SKIP` for BepInEx GameLibs reference assemblies whose method bodies contain only `throw null`; this is no longer misreported as a successful real-IL validation.
- Package metadata now states the verified build/reference version and the offline-testing boundary. No claim of an in-game test is made when none was performed.

## [1.0.5] - 2026-12-17

### Fixed

- Fixed the `NullReferenceException` in `UnityEngine.TextEditor.UpdateScrollOffset` that was thrown from `PriorityUI.DrawSelectedFacilityEditor` whenever a generator or energy exchanger was selected while the manager window was closed. The editor now builds its GUI styles before drawing the priority text field, so Unity no longer receives a null `GUIStyle`.
- `PluginVersion` was still `1.0.0`, so BepInEx and in-game error reports showed the wrong version. It now matches the package metadata, and `tools/package.py` fails the package step if the two ever drift apart again.
- The selected-facility panel now shows the facility's live capacity instead of the value captured when the selection last changed.
- Status messages in the manager window now expire after a few seconds instead of staying on screen.

### Changed

- GUI styles are rebuilt when the active skin changes or a cached texture is destroyed, so text fields never render with a style whose font or background is gone.

## [1.0.4] - 2026-12-17

### Fixed

- The selected-facility "also use as building default" option now applies to Type batch operations as well as single-facility Apply.
- Added the complete `info.json` at the package root in addition to the plugin folder.

## [1.0.3] - 2026-12-17

### Changed

- GameTick discovery now accepts both three-argument and threaded four-argument versions when possible.
- Widened the manager window to keep row actions visible.
- Verified the transpiler against the real `PowerSystem.GameTick` body: both stage initializers and both ratio wrappers are emitted.

## [1.0.2] - 2026-12-17

### Fixed

- Excluded special `productId != 0` production-path generators from the ordinary reservation plan, matching vanilla's final allocation loop exactly.
- Validated the real Harmony transpiler against the game's `PowerSystem.GameTick`: both exchanger and generator initializers and ratio wrappers are emitted correctly.

## [1.0.1] - 2026-12-17

### Fixed

- Reworked cross-kind dispatch to use live remaining demand and reserve capacity for unprocessed higher-priority facilities, fixing ordering when exchangers are visited before generators.
- Added actual-shortfall compensation so later generators cover unavailable exchanger output.
- Excluded empty-fuel generators from capacity reservation while preserving renewable, ray-receiver and catalytic generators.
- Improved dynamic per-grid planning and concurrency safety.

## [1.0.0] - 2026-12-17

### Added

- Per-facility signed int32 dispatch priorities for all generators and energy exchanger discharge.
- Lower-value-first ordering with capacity-proportional sharing inside equal-priority groups.
- Selected generator and energy exchanger editor with Apply, Type and Enter-key support.
- F8 planet manager with building-type and individual-facility views.
- Current-planet same-prototype batch application, including offline and filtered-out facilities.
- Set all generators or all exchangers on the current planet.
- Search, zero-capacity filter, overrides-only filter, grid and capacity display.
- Whole-planet snapshot undo for the last batch operation.
- Prototype default priorities for newly built facilities.
- Save-linked `.dpprio` sidecars with magic, version, validation and atomic replacement.
- Autosave rotation, save-as/last-exit support, save deletion and entity-removal cleanup.
- BepInEx configuration for defaults, hotkey, selected-panel visibility, enabled state and verbose logging.
- Chinese and English UI based on the game language.
- Safe vanilla fallback when dispatch IL validation fails or the mod is disabled.
- Deterministic tests for signed parsing, priority ordering, proportional sharing, extreme values, planet isolation, prototype defaults and save round-trips.
- Complete `info.json`, Thunderstore `manifest.json`, README, license and icon.

### Compatibility

- Built against DysonSphereProgram.GameLibs `0.10.35.29659-r.0`.
- Requires BepInEx 5.4.17 or newer 5.x.
- No hard dependency on LDBTool, CommonAPI or DSPModSave.
