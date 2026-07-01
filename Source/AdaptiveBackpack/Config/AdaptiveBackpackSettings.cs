using System;
using System.Collections.Generic;
using System.IO;
using System.Xml.Linq;

namespace Paddy.AdaptiveBackpack.Config;

internal sealed class AdaptiveBackpackSettings
{
    public SlotTarget Backpack { get; private set; } = new SlotTarget("Backpack", 180);
    public SlotTarget DeathBackpack { get; private set; } = new SlotTarget("DeathBackpack", 180);
    public SlotTarget Storage { get; private set; } = new SlotTarget("Storage", 180);
    public PagingSettings Paging { get; private set; } = new PagingSettings(4, true, true, true, true, "count", false, false, true);
    public IReadOnlyDictionary<string, int> Vehicles { get; private set; } = new Dictionary<string, int>();

    public static AdaptiveBackpackSettings LoadDefault()
    {
        var modRoot = Path.GetDirectoryName(typeof(AdaptiveBackpackSettings).Assembly.Location) ?? ".";
        var path = Path.Combine(modRoot, "Config", "AdaptiveBackpack.xml");
        if (!File.Exists(path))
        {
            return CreateDefault();
        }

        var doc = XDocument.Load(path);
        var root = doc.Root ?? throw new InvalidDataException("AdaptiveBackpack.xml has no root element.");

        var settings = new AdaptiveBackpackSettings();
        settings.Backpack = ReadTarget(root, "Backpack", 180);
        settings.DeathBackpack = ReadTarget(root, "DeathBackpack", 180);
        settings.Storage = ReadTarget(root, "Storage", 180);
        settings.Vehicles = ReadVehicles(root);
        settings.Paging = ReadPaging(root);
        return settings;
    }

    private static AdaptiveBackpackSettings CreateDefault()
    {
        var settings = new AdaptiveBackpackSettings();
        settings.Vehicles = new Dictionary<string, int>
        {
            ["vehicleBicycle"] = 10,
            ["vehicleMinibike"] = 30,
            ["vehicleMotorcycle"] = 40,
            ["vehicleGyrocopter"] = 50,
            ["vehicle4x4Truck"] = 90,
            ["roboticDrone"] = 18,
            ["roboticDrone1"] = 18
        };
        return settings;
    }

    private static SlotTarget ReadTarget(XElement root, string name, int fallback)
    {
        var element = root.Element(name);
        var totalSlots = ReadInt(element?.Attribute("totalSlots")?.Value, fallback);
        return new SlotTarget(name, totalSlots);
    }

    private static IReadOnlyDictionary<string, int> ReadVehicles(XElement root)
    {
        var values = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var vehicle in root.Element("Vehicles")?.Elements("Vehicle") ?? Array.Empty<XElement>())
        {
            var name = vehicle.Attribute("name")?.Value;
            if (string.IsNullOrWhiteSpace(name))
            {
                continue;
            }

            values[name!] = ReadInt(vehicle.Attribute("slots")?.Value, 0);
        }

        return values;
    }

    private static PagingSettings ReadPaging(XElement root)
    {
        var element = root.Element("Paging");
        return new PagingSettings(
            ReadInt(element?.Attribute("fixedPages")?.Value, 4),
            ReadBool(element?.Attribute("useExistingUiPaging")?.Value, true),
            ReadBool(element?.Attribute("injectIfMissing")?.Value, true),
            ReadBool(element?.Attribute("logDetection")?.Value, true),
            ReadBool(element?.Attribute("shiftMouseWheel")?.Value, true),
            ReadPageFillDisplay(element?.Attribute("pageFillDisplay")?.Value),
            ReadBool(element?.Attribute("debugLogging")?.Value, false),
            ReadBool(element?.Attribute("uiTestMode")?.Value, false),
            ReadBool(element?.Attribute("compatibilityMessage")?.Value, true));
    }

    private static int ReadInt(string? value, int fallback) => int.TryParse(value, out var parsed) ? parsed : fallback;
    private static bool ReadBool(string? value, bool fallback) => bool.TryParse(value, out var parsed) ? parsed : fallback;

    private static string ReadPageFillDisplay(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return "count";
        }

        var normalized = value!.Trim().ToLowerInvariant();
        return normalized switch
        {
            "true" => "count",
            "yes" => "count",
            "1" => "count",
            "count" => "count",
            "percent" => "percent",
            "percentage" => "percent",
            "false" => "off",
            "no" => "off",
            "0" => "off",
            "off" => "off",
            "none" => "off",
            _ => "count"
        };
    }
}

internal sealed class SlotTarget
{
    public SlotTarget(string name, int totalSlots)
    {
        Name = name;
        TotalSlots = totalSlots;
    }

    public string Name { get; }
    public int TotalSlots { get; }
}

internal sealed class PagingSettings
{
    public PagingSettings(int fixedPages, bool useExistingUiPaging, bool injectIfMissing, bool logDetection, bool shiftMouseWheel, string pageFillDisplayMode, bool debugLogging, bool uiTestMode, bool compatibilityMessage)
    {
        FixedPages = Math.Max(1, fixedPages);
        UseExistingUiPaging = useExistingUiPaging;
        InjectIfMissing = injectIfMissing;
        LogDetection = logDetection;
        ShiftMouseWheel = shiftMouseWheel;
        PageFillDisplayMode = string.IsNullOrWhiteSpace(pageFillDisplayMode) ? "count" : pageFillDisplayMode;
        DebugLogging = debugLogging;
        UiTestMode = uiTestMode;
        CompatibilityMessage = compatibilityMessage;
    }

    public int FixedPages { get; }
    public bool UseExistingUiPaging { get; }
    public bool InjectIfMissing { get; }
    public bool LogDetection { get; }
    public bool ShiftMouseWheel { get; }
    public string PageFillDisplayMode { get; }
    public bool PageFillDisplay => !string.Equals(PageFillDisplayMode, "off", StringComparison.OrdinalIgnoreCase);
    public bool DebugLogging { get; }
    public bool UiTestMode { get; }
    public bool CompatibilityMessage { get; }
}
