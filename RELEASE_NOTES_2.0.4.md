# Pandalici0 Adaptive Backpack 2.0.4

Release target: 7 Days to Die 3.0

## Highlights

- Added SteelShot UI Hybrid / SteelShot Backpack grid detection.
- Added support for larger external backpack grids such as 12x7 layouts.
- Added automatic Steroid, God Mode, and Twitch Pack Mule carry-capacity scaling.
- Fixed Steroids causing encumbrance on expanded backpacks.
- Added persistent page-aware slot locks.
- Fixed slot locks being lost after restart.
- Fixed slot locks mirroring across pages.
- Fixed sorting with locked slots.
- Improved backpack drag-and-drop responsiveness.
- Added persistent slot lock storage at `Config/Persistent/SlotLocks.dat`.

## Notes

After updating, check:

```text
Config/AdaptiveBackpack.xml
```

If you use a custom page count, set it again before loading an important save.

## Recommended Tests

- Backpack page switching.
- Slot locks after restart.
- Sorting with locked slots.
- Steroids while carrying many items.
- Pack Mule progression.
- Death Backpack recovery.
- Vehicle storage.
- Drone storage.
- Storage boxes.
- `pab report`.
