# 更新日志 / Changelog

All notable changes to this project are documented here.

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
