# Building

Pandalici0 Adaptive Backpack targets `.NET Framework 4.8`.

## Requirements

- Windows
- .NET SDK with .NET Framework 4.8 targeting support
- 7 Days to Die 3.0 installed locally
- Local game reference DLLs copied into `GameRefs/`

## Local References

Create this folder:

```text
Paddy_AdaptiveBackpack3/GameRefs/
```

Copy these local files into it:

```text
Assembly-CSharp.dll
UnityEngine.CoreModule.dll
UnityEngine.dll
UnityEngine.InputLegacyModule.dll
0Harmony.dll
```

These files are required only for local compilation. Do not commit or redistribute
game assemblies.

## Build Command

From `Paddy_AdaptiveBackpack3`:

```powershell
dotnet build Source/AdaptiveBackpack/AdaptiveBackpack.csproj -c Release
```

The compiled DLL is created at:

```text
Source/AdaptiveBackpack/bin/Release/net48/Paddy.AdaptiveBackpack.dll
```

## Release Package Layout

A release ZIP should contain:

```text
zzzPaddy_AdaptiveBackpack/
  Config/
  CHANGELOG.txt
  ModInfo.xml
  Paddy.AdaptiveBackpack.dll
```

Do not include:

```text
Source/
GameRefs/
bin/
obj/
*.pdb
```
