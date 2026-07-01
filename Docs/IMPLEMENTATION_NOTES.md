# Implementation Notes

## Compatibility Strategy

The mod should avoid forcing rows, columns and panel sizes in `windows.xml`. Most UI conflicts happen when two mods replace or reshape the same windows. This project instead treats UI layout as an input:

1. Let all XML/UI mods load.
2. Inspect the active XUi window tree at runtime.
3. Find the backpack, loot and vehicle slot grids.
4. Use the visible slot count as `slotsPerPage`.
5. Map page offsets into the real container/backpack.

## Adapter Types

- `AutoDetectAdapter`: generic scanner for normal XUi windows and item grids.
- `NamedWindowAdapter`: adapter for UIs that only rename controls.
- `CustomUiAdapter`: adapter for UIs that use custom controllers or unusual composition.

All adapters live inside the same mod. Players should still install only `Paddy_AdaptiveBackpack`.

## Known Risk

The runtime source is intentionally reflective/pseudocode-heavy until it is compiled against the user's exact 7 Days to Die assemblies. The game changes UI class names and controller details across versions, so the final patch points should be confirmed with dnSpy/ILSpy against the target version.
