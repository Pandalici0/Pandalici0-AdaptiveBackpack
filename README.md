# Pandalici0 Adaptive Backpack

Smart pages. Adaptive grids. Safer storage.

Pandalici0 Adaptive Backpack is a configurable, UI-aware backpack expansion for
7 Days to Die 3.0. It detects the active backpack grid, combines it with the
configured page count, and builds the final backpack size around the current UI.

This is not only a bigger backpack. The mod also handles Pack Mule scaling,
Death Backpack recovery, vehicle and drone storage protection, page-aware slot
locks, sorting, carry-capacity buffs, and support diagnostics.

## Features

- Configurable backpack page count.
- 4 pages by default.
- Supports 1-9 configured pages.
- 405 slots possible with Vanilla UI.
- Automatically scales from the detected backpack grid.
- SteelShot UI Hybrid grid detection.
- Optional Shift + Mouse Wheel page switching.
- Backpack page fill display: `count`, `percent`, or `off`.
- Page-aware slot locks.
- Persistent slot locks after relog or restart.
- Page-aware sorting with locked slots.
- Move All and Take All support across backpack pages.
- Hidden slot and overflow protection.
- Page-count downgrade protection.
- Pack Mule scaling.
- Death Backpack scaling and extra gear reserve.
- Steroid, God Mode, and Twitch Pack Mule carry-capacity buff scaling.
- Vehicle, drone, and storage box handling.
- Console diagnostics and support report commands.

## Current Compatibility

Confirmed or targeted:

- 7 Days to Die 3.0
- Vanilla UI
- SteelShot UI Hybrid / SteelShot Backpack grid detection

Experimental or unconfirmed for 3.0:

- SMX / Quartz
- Project Z-style layouts
- Other heavily customized UI mods

Adaptive Backpack can read compatible external backpack grids and scale around
them. Compatibility depends on whether the other mod exposes a readable backpack
grid structure.

## Page Scaling

Final backpack size is calculated as:

```text
visible slots per page x configured pages
```

Examples:

```text
Vanilla UI:
4 pages x 45 slots = 180 slots
6 pages x 45 slots = 270 slots
9 pages x 45 slots = 405 slots

SteelShot 12x7:
8 pages x 84 slots = 672 slots
```

Changing the page count also updates Pack Mule scaling, Death Backpack capacity,
and carry-capacity buffs.

## Pack Mule Scaling

Pack Mule automatically scales with the final backpack size.

- 35% of the final capacity is unlocked from the start.
- The remaining 65% unlocks through Pack Mule levels 1-5.
- Pack Mule level 5 removes overload penalties.

Example values:

```text
180 slots -> starts with 62
405 slots -> starts with 141
672 slots -> starts with 235
```

## Death Backpack

Death Backpack capacity scales with the backpack size and reserves extra space
for:

- Backpack contents
- Toolbelt items
- Armor
- Clothing
- Survival equipment

Death Backpack page hotkeys:

```text
Alt + 1-9
Alt + 0 for page 10
```

## Storage Handling

The backpack gets bigger. Vehicles do not become infinite storage.

Supported handling:

- Bicycle
- Minibike
- Motorcycle
- Gyrocopter
- 4x4 Truck
- Drone
- Wooden Storage Box
- Iron Storage Box
- Steel Storage Box

The drone is limited to 18 usable slots and includes extra transfer handling.

## Console Commands

Use these commands in the game console:

```text
pab status
pab selftest
pab conflicts
pab report
```

Alias:

```text
adaptivebackpack
```

`pab report` creates a compact support report that is useful for bug reports.

## Configuration

Main config:

```text
Config/AdaptiveBackpack.xml
```

Common options:

- `fixedPages`
- `shiftMouseWheel`
- `pageFillDisplay`
- `debugLogging`
- `uiTestMode`
- `compatibilityMessage`
- page button positions

Important: mod updates may overwrite config files. If you use a custom page
count, check `Config/AdaptiveBackpack.xml` again before loading an important
save.

## Installation

Download the release ZIP and extract it into your 7 Days to Die `Mods` folder:

```text
7 Days To Die/Mods/zzzPaddy_AdaptiveBackpack/
```

The installed mod folder should contain:

```text
zzzPaddy_AdaptiveBackpack/
  Config/
  CHANGELOG.txt
  ModInfo.xml
  Paddy.AdaptiveBackpack.dll
```

## Building From Source

The project targets `.NET Framework 4.8`.

Required local build references are not included in this repository:

- `Assembly-CSharp.dll`
- `UnityEngine.CoreModule.dll`
- `UnityEngine.dll`
- `UnityEngine.InputLegacyModule.dll`
- `0Harmony.dll`

Place those files in:

```text
Paddy_AdaptiveBackpack3/GameRefs/
```

Then build:

```powershell
dotnet build Source/AdaptiveBackpack/AdaptiveBackpack.csproj -c Release
```

Do not redistribute game assemblies. They are local build references only.

## Optional Add-on

`Paddy AB - Unlocked` is an optional add-on for players who want the full
Adaptive Backpack capacity unlocked immediately.

The add-on reads the slot count calculated by Adaptive Backpack and unlocks
exactly that amount. Use the main mod alone for normal Pack Mule progression.

## Credits

Created by `pandalici0`.

Special thanks to `siwoo5125` for extensive testing, bug reports, retesting, and
feedback during the 3.0 rebuild.

Special thanks to the SteelShot UI author for allowing compatibility support and
layout detection.
