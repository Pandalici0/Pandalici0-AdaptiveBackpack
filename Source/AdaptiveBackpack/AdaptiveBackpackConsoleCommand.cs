using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Paddy.AdaptiveBackpack.Config;
using UnityEngine;

namespace Paddy.AdaptiveBackpack;

public sealed class AdaptiveBackpackConsoleCommand : ConsoleCmdAbstract
{
    private static readonly string[] CommandNames = { "pab", "adaptivebackpack" };
    private static readonly string[] ConflictPatterns =
    {
        "windowBackpack",
        "playerBackpack",
        "BagSize",
        "CarryCapacity",
        "perkPackMule",
        "vehicleBicycle",
        "vehicleMinibike",
        "vehicleMotorcycle",
        "vehicleGyrocopter",
        "vehicle4x4Truck",
        "roboticDrone",
        "playerWoodWritableStorage",
        "playerIronWritableStorage",
        "playerSteelWritableStorage"
    };

    public override bool AllowedInMainMenu => true;

    public override string[] getCommands()
    {
        return CommandNames;
    }

    public override string getDescription()
    {
        return "Pandalici0 Adaptive Backpack diagnostics.";
    }

    public override string getHelp()
    {
        return "Usage: pab status | pab selftest | pab conflicts | pab report";
    }

    public override void Execute(List<string> _params, CommandSenderInfo _senderInfo)
    {
        var action = _params.Count > 0 ? _params[0].Trim().ToLowerInvariant() : "status";
        switch (action)
        {
            case "status":
                WriteStatus();
                break;
            case "selftest":
                WriteSelfTest();
                break;
            case "conflicts":
                WriteConflicts();
                break;
            case "report":
                WriteReport();
                break;
            default:
                Output("[PaddyAdaptiveBackpack] " + getHelp());
                break;
        }
    }

    private static void WriteStatus()
    {
        Output("[PaddyAdaptiveBackpack] " + AdaptiveBackpackRuntime.GetStatus());
        var settings = AdaptiveBackpackRuntime.Settings ?? AdaptiveBackpackSettings.LoadDefault();
        Output($"[PaddyAdaptiveBackpack] Options: fixedPages={settings.Paging.FixedPages}, shiftMouseWheel={settings.Paging.ShiftMouseWheel}, pageFillDisplay={settings.Paging.PageFillDisplayMode}, debugLogging={settings.Paging.DebugLogging}, uiTestMode={settings.Paging.UiTestMode}, compatibilityMessage={settings.Paging.CompatibilityMessage}.");
    }

    private static void WriteSelfTest()
    {
        var settings = AdaptiveBackpackRuntime.Settings ?? AdaptiveBackpackSettings.LoadDefault();
        var expectedBackpack = Math.Max(1, settings.Paging.FixedPages) * Math.Max(1, AdaptiveBackpackRuntime.ActiveLayoutVisibleSlots > 0
            ? AdaptiveBackpackRuntime.ActiveLayoutVisibleSlots
            : settings.Backpack.TotalSlots / Math.Max(1, settings.Paging.FixedPages));

        Output("[PaddyAdaptiveBackpack] Selftest:");
        Output(Check(settings.Backpack.TotalSlots >= expectedBackpack, $"Backpack slots {settings.Backpack.TotalSlots} >= expected {expectedBackpack}"));
        Output(Check(settings.DeathBackpack.TotalSlots > settings.Backpack.TotalSlots, $"DeathBackpack reserve present ({settings.DeathBackpack.TotalSlots} > {settings.Backpack.TotalSlots})"));
        Output(Check(settings.Vehicles.TryGetValue("roboticDrone", out var drone) && drone == 18, "Drone target is 18 slots"));
        Output(Check(settings.Vehicles.TryGetValue("vehicleBicycle", out var bicycle) && bicycle == 10, "Bicycle target is 10 slots"));
        Output(Check(settings.Vehicles.TryGetValue("vehicle4x4Truck", out var truck) && truck == 90, "4x4 target is 90 slots"));
        Output(Check(settings.Paging.FixedPages >= 1, "Page count is valid"));
    }

    private static void WriteConflicts()
    {
        foreach (var line in BuildConflictLines(30))
        {
            Output(line);
        }
    }

    private static void WriteReport()
    {
        var settings = AdaptiveBackpackRuntime.Settings ?? AdaptiveBackpackSettings.LoadDefault();
        Output("[PaddyAdaptiveBackpack] === Nexus Support Report ===");
        Output("[PaddyAdaptiveBackpack] Copy this block when reporting compatibility issues.");
        Output("[PaddyAdaptiveBackpack] " + AdaptiveBackpackRuntime.GetStatus());
        Output($"[PaddyAdaptiveBackpack] Config: pages={settings.Paging.FixedPages}, backpack={settings.Backpack.TotalSlots}, deathBackpack={settings.DeathBackpack.TotalSlots}, pageFillDisplay={settings.Paging.PageFillDisplayMode}, shiftMouseWheel={settings.Paging.ShiftMouseWheel}, debugLogging={settings.Paging.DebugLogging}, uiTestMode={settings.Paging.UiTestMode}.");
        foreach (var line in BuildSelfTestLines())
        {
            Output(line);
        }

        foreach (var line in BuildConflictLines(12))
        {
            Output(line);
        }

        Output("[PaddyAdaptiveBackpack] Please also include the latest output_log_client file.");
        Output("[PaddyAdaptiveBackpack] === End Support Report ===");
    }

    private static IEnumerable<string> BuildSelfTestLines()
    {
        var settings = AdaptiveBackpackRuntime.Settings ?? AdaptiveBackpackSettings.LoadDefault();
        var expectedBackpack = Math.Max(1, settings.Paging.FixedPages) * Math.Max(1, AdaptiveBackpackRuntime.ActiveLayoutVisibleSlots > 0
            ? AdaptiveBackpackRuntime.ActiveLayoutVisibleSlots
            : settings.Backpack.TotalSlots / Math.Max(1, settings.Paging.FixedPages));

        yield return "[PaddyAdaptiveBackpack] Selftest:";
        yield return Check(settings.Backpack.TotalSlots >= expectedBackpack, $"Backpack slots {settings.Backpack.TotalSlots} >= expected {expectedBackpack}");
        yield return Check(settings.DeathBackpack.TotalSlots > settings.Backpack.TotalSlots, $"DeathBackpack reserve present ({settings.DeathBackpack.TotalSlots} > {settings.Backpack.TotalSlots})");
        yield return Check(settings.Vehicles.TryGetValue("roboticDrone", out var drone) && drone == 18, "Drone target is 18 slots");
        yield return Check(settings.Vehicles.TryGetValue("vehicleBicycle", out var bicycle) && bicycle == 10, "Bicycle target is 10 slots");
        yield return Check(settings.Vehicles.TryGetValue("vehicle4x4Truck", out var truck) && truck == 90, "4x4 target is 90 slots");
        yield return Check(settings.Paging.FixedPages >= 1, "Page count is valid");
    }

    private static IEnumerable<string> BuildConflictLines(int limit)
    {
        var modRoot = Path.GetDirectoryName(typeof(AdaptiveBackpackConsoleCommand).Assembly.Location) ?? ".";
        var modsRootValue = Directory.GetParent(modRoot)?.FullName;
        if (string.IsNullOrWhiteSpace(modsRootValue) || !Directory.Exists(modsRootValue))
        {
            yield return "[PaddyAdaptiveBackpack] Conflict scan failed: Mods folder not found.";
            yield break;
        }

        var modsRoot = modsRootValue!;
        var currentName = Path.GetFileName(modRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        var hits = new List<string>();

        foreach (var file in Directory.EnumerateFiles(modsRoot, "*.xml", SearchOption.AllDirectories))
        {
            var modName = GetModName(modsRoot, file);
            if (string.Equals(modName, currentName, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string text;
            try
            {
                text = File.ReadAllText(file);
            }
            catch
            {
                continue;
            }

            var matched = ConflictPatterns.Where(pattern => text.IndexOf(pattern, StringComparison.OrdinalIgnoreCase) >= 0).Distinct().ToArray();
            if (matched.Length > 0)
            {
                hits.Add($"{modName}: {Path.GetFileName(file)} -> {string.Join(", ", matched)}");
            }
        }

        if (hits.Count == 0)
        {
            yield return "[PaddyAdaptiveBackpack] Conflict scan: no obvious XML conflicts found.";
            yield break;
        }

        yield return $"[PaddyAdaptiveBackpack] Conflict scan: {hits.Count} possible XML touchpoints found.";
        foreach (var hit in hits.Take(limit))
        {
            yield return "[PaddyAdaptiveBackpack] " + hit;
        }

        if (hits.Count > limit)
        {
            yield return $"[PaddyAdaptiveBackpack] ...and {hits.Count - limit} more.";
        }
    }

    private static string Check(bool ok, string text)
    {
        return "[PaddyAdaptiveBackpack] " + (ok ? "PASS " : "WARN ") + text;
    }

    private static string GetModName(string modsRoot, string file)
    {
        var relative = file.Substring(modsRoot.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var separator = relative.IndexOfAny(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar });
        return separator > 0 ? relative.Substring(0, separator) : relative;
    }

    private static void Output(string line)
    {
        try
        {
            UnityEngine.Object.FindObjectOfType<SdtdConsole>()?.Output(line);
        }
        catch
        {
            // Console may not exist yet during main-menu diagnostics.
        }

        Debug.Log((object)line);
    }
}
