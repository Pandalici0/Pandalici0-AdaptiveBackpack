# Source

This folder contains the planned Harmony/ModAPI runtime layer.

The project will not build until the correct 7 Days to Die managed assemblies are copied or linked into `Paddy_AdaptiveBackpack/GameRefs`.

Expected references:

```text
GameRefs/
  Assembly-CSharp.dll
  UnityEngine.CoreModule.dll
  0Harmony.dll
```

After the game references are available, the next work item is to replace placeholder `object` types with real game types and patch the UI lifecycle method that runs after XUi windows are created.

Recommended source locations in a Steam install:

```text
7 Days To Die/7DaysToDie_Data/Managed/Assembly-CSharp.dll
7 Days To Die/7DaysToDie_Data/Managed/UnityEngine.CoreModule.dll
7 Days To Die/Mods/0_TFP_Harmony/Harmony/0Harmony.dll
```
