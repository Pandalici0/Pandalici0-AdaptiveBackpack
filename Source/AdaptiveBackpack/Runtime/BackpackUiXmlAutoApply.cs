using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml.Linq;

namespace Paddy.AdaptiveBackpack.Runtime;

internal static class BackpackUiXmlAutoApply
{
    private const int DeathBackpackReserveSlots = 45;
    private const int DeathBackpackVisibleSlots = 45;

    public static void LoadAndApply()
    {
        try
        {
            var modRoot = Path.GetDirectoryName(typeof(BackpackUiXmlAutoApply).Assembly.Location);
            if (string.IsNullOrWhiteSpace(modRoot))
            {
                return;
            }

            var modsRoot = Directory.GetParent(modRoot)?.FullName;
            if (string.IsNullOrWhiteSpace(modsRoot) || !Directory.Exists(modsRoot))
            {
                return;
            }

            var fixedPages = ReadFixedPages(modRoot);
            var pagingOptions = ReadPagingOptions(modRoot);
            AdaptiveBackpackLog.Configure(pagingOptions.DebugLogging || pagingOptions.UiTestMode);
            var layout = DetectLayout(modsRoot!, modRoot, fixedPages) ?? BackpackLayout.Default;
            layout = ApplyExternalBackpackSlotTarget(modsRoot!, modRoot, layout, fixedPages);
            AdaptiveBackpackRuntime.SetActiveLayout(layout.IsSmx, layout.Source, layout.VisibleSlots, layout.Columns, layout.Rows);
            var totalSlots = layout.VisibleSlots * fixedPages;
            var deathBackpackSlots = GetDeathBackpackSlots(layout, totalSlots);
            var carry = CarryCapacityProgression.FromTotalSlots(totalSlots);

            if (pagingOptions.UiTestMode)
            {
                AdaptiveBackpackLog.Info($"UI test mode: source={layout.Source}, smx={layout.IsSmx}, grid={layout.Columns}x{layout.Rows}, visibleSlots={layout.VisibleSlots}, fixedPages={fixedPages}, backpackSlots={totalSlots}, deathBackpackSlots={deathBackpackSlots}.");
            }

            WriteAdaptiveBackpackXml(modRoot, totalSlots, deathBackpackSlots, fixedPages, pagingOptions);
            WriteEntityClassesXml(modRoot, totalSlots, carry.BaseCarryCapacity);
            WriteBuffsXml(modRoot, totalSlots);
            WriteLootXml(modRoot, layout, fixedPages);
            WriteProgressionXml(modRoot, carry);
            WriteWindowsXml(modRoot, layout, fixedPages, deathBackpackSlots, pagingOptions);

        }
        catch (Exception exception)
        {
            AdaptiveBackpackLog.Error("Backpack UI XML auto generation failed.", exception);
        }
    }

    private static BackpackLayout? DetectLayout(string modsRoot, string currentModRoot, int fixedPages)
    {
        var currentName = Path.GetFileName(currentModRoot);
        var modFolders = Directory.GetDirectories(modsRoot)
            .OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        BackpackLayout? lastLayout = null;
        foreach (var folder in modFolders)
        {
            var name = Path.GetFileName(folder);
            if (ShouldSkipDetectionFolder(name, currentName))
            {
                continue;
            }

            var smxLayout = TryReadSmxLayout(folder, fixedPages);
            if (smxLayout is not null)
            {
                lastLayout = smxLayout;
                continue;
            }

            foreach (var windowsPath in EnumerateXuiWindowsPaths(folder))
            {
                var detected = TryReadLayout(windowsPath);
                if (detected is not null)
                {
                    lastLayout = detected;
                }
            }
        }

        return lastLayout;
    }

    private static BackpackLayout ApplyExternalBackpackSlotTarget(string modsRoot, string currentModRoot, BackpackLayout layout, int fixedPages)
    {
        if (fixedPages <= 0)
        {
            return layout;
        }

        var detected = DetectExternalBackpackSlots(modsRoot, currentModRoot);
        if (detected.TotalSlots <= 0)
        {
            return layout;
        }

        var detectedSlotsPerPage = detected.TotalSlots;
        if (detectedSlotsPerPage <= layout.VisibleSlots)
        {
            return layout;
        }

        var grid = ChooseGrid(detectedSlotsPerPage);
        var source = $"{layout.Source}, external backpack slots {detected.TotalSlots} from {detected.Source}";
        return layout.WithGrid(grid.rows, grid.columns, source);
    }

    private static ExternalSlotTarget DetectExternalBackpackSlots(string modsRoot, string currentModRoot)
    {
        var currentName = Path.GetFileName(currentModRoot);
        var best = new ExternalSlotTarget(0, string.Empty);
        foreach (var folder in Directory.GetDirectories(modsRoot).OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase))
        {
            var name = Path.GetFileName(folder);
            if (ShouldSkipDetectionFolder(name, currentName))
            {
                continue;
            }

            foreach (var candidate in EnumerateExternalBackpackSlotCandidates(folder))
            {
                if (candidate.TotalSlots > best.TotalSlots)
                {
                    best = candidate;
                }
            }
        }

        return best;
    }

    private static bool ShouldSkipDetectionFolder(string? folderName, string? currentName)
    {
        if (string.IsNullOrWhiteSpace(folderName))
        {
            return true;
        }

        if (string.Equals(folderName, currentName, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return folderName!.IndexOf("Paddy_AB_Unlocked", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private static IEnumerable<ExternalSlotTarget> EnumerateExternalBackpackSlotCandidates(string modFolder)
    {
        var adaptivePath = Path.Combine(modFolder, "Config", "AdaptiveBackpack.xml");
        var adaptiveSlots = TryReadAdaptiveBackpackTotalSlots(adaptivePath);
        if (adaptiveSlots > 0)
        {
            yield return new ExternalSlotTarget(adaptiveSlots, $"{Path.GetFileName(modFolder)} AdaptiveBackpack.xml");
        }

        var entityPath = Path.Combine(modFolder, "Config", "entityclasses.xml");
        foreach (var slots in TryReadBagSizeValues(entityPath))
        {
            if (slots > 0)
            {
                yield return new ExternalSlotTarget(slots, $"{Path.GetFileName(modFolder)} entityclasses.xml");
            }
        }
    }

    private static int TryReadAdaptiveBackpackTotalSlots(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                return 0;
            }

            var value = (string?)XDocument.Load(path).Root?.Element("Backpack")?.Attribute("totalSlots");
            return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
                ? Math.Max(0, parsed)
                : 0;
        }
        catch
        {
            return 0;
        }
    }

    private static IEnumerable<int> TryReadBagSizeValues(string path)
    {
        if (!File.Exists(path))
        {
            yield break;
        }

        XDocument doc;
        try
        {
            doc = XDocument.Load(path);
        }
        catch
        {
            yield break;
        }

        foreach (var element in doc.Descendants())
        {
            var name = (string?)element.Attribute("name");
            var xpath = (string?)element.Attribute("xpath");
            var touchesBagSize =
                string.Equals(name, "BagSize", StringComparison.OrdinalIgnoreCase) ||
                (!string.IsNullOrWhiteSpace(xpath) && xpath!.IndexOf("BagSize", StringComparison.OrdinalIgnoreCase) >= 0);
            if (!touchesBagSize)
            {
                continue;
            }

            var value = (string?)element.Attribute("value") ?? element.Value;
            if (int.TryParse(value?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) && parsed > 0)
            {
                yield return parsed;
            }
        }
    }

    private static IEnumerable<string> EnumerateXuiWindowsPaths(string modFolder)
    {
        var candidates = new[]
        {
            Path.Combine(modFolder, "Config", "XUi_InGame", "windows.xml"),
            Path.Combine(modFolder, "Config", "XUi", "windows.xml")
        };

        foreach (var path in candidates)
        {
            if (File.Exists(path))
            {
                yield return path;
            }
        }
    }

    private static BackpackLayout? TryReadSmxLayout(string modFolder, int fixedPages)
    {
        try
        {
            if (!IsSmxUiMod(modFolder))
            {
                return null;
            }

            var totalSlots = ReadSmxBigBagsValue(modFolder);
            var source = totalSlots > 0 ? $"SMXui BigBags {totalSlots}, standard SMX layout" : "SMXui standard layout";
            return BackpackLayout.SmxStandard(source);
        }
        catch (Exception exception)
        {
            AdaptiveBackpackLog.Error("SMXui adapter detection failed.", exception);
            return null;
        }
    }

    private static bool IsSmxUiMod(string modFolder)
    {
        var folderName = Path.GetFileName(modFolder);
        if (folderName.IndexOf("smxui", StringComparison.OrdinalIgnoreCase) >= 0)
        {
            return true;
        }

        var modInfoPath = Path.Combine(modFolder, "ModInfo.xml");
        if (!File.Exists(modInfoPath))
        {
            return false;
        }

        try
        {
            var doc = XDocument.Load(modInfoPath);
            var text = string.Join(" ", doc.Descendants()
                .Where(element => string.Equals(element.Name.LocalName, "Name", StringComparison.OrdinalIgnoreCase) ||
                                  string.Equals(element.Name.LocalName, "DisplayName", StringComparison.OrdinalIgnoreCase))
                .Select(element => ((string?)element.Attribute("value")) ?? element.Value));
            return text.IndexOf("SMXui", StringComparison.OrdinalIgnoreCase) >= 0;
        }
        catch
        {
            return false;
        }
    }

    private static int ReadSmxBigBagsValue(string smxModFolder)
    {
        foreach (var settingsPath in EnumerateSmxSettingsFiles(smxModFolder))
        {
            var value = TryReadBigBagsFromSettings(settingsPath, preferRuntimeValue: true);
            if (value > 0)
            {
                return value;
            }
        }

        var defaultSettings = Path.Combine(smxModFolder, "ModSettings.xml");
        return TryReadBigBagsFromSettings(defaultSettings, preferRuntimeValue: false);
    }

    private static IEnumerable<string> EnumerateSmxSettingsFiles(string smxModFolder)
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        if (!string.IsNullOrWhiteSpace(appData))
        {
            var sevenDays = Path.Combine(appData, "7DaysToDie");
            var direct = Path.Combine(sevenDays, "Gears", "ModSettings.xml");
            if (File.Exists(direct))
            {
                yield return direct;
            }

            if (Directory.Exists(sevenDays))
            {
                foreach (var file in Directory.EnumerateFiles(sevenDays, "ModSettings.xml", SearchOption.AllDirectories))
                {
                    yield return file;
                }
            }
        }

        var local = Path.Combine(smxModFolder, "ModSettings.xml");
        if (File.Exists(local))
        {
            yield return local;
        }
    }

    private static int TryReadBigBagsFromSettings(string path, bool preferRuntimeValue)
    {
        try
        {
            if (!File.Exists(path))
            {
                return 0;
            }

            var doc = XDocument.Load(path);
            var candidates = doc.Descendants()
                .Where(element => string.Equals((string?)element.Attribute("name"), "BigBags", StringComparison.OrdinalIgnoreCase))
                .ToList();

            foreach (var element in candidates)
            {
                var names = preferRuntimeValue
                    ? new[] { "value", "currentValue", "selectedValue", "selection", "defaultValue" }
                    : new[] { "defaultValue", "value", "currentValue", "selectedValue", "selection" };

                foreach (var name in names)
                {
                    var parsed = ParseSmxBigBagValue((string?)element.Attribute(name));
                    if (parsed > 0)
                    {
                        return parsed;
                    }
                }

                var textParsed = ParseSmxBigBagValue(element.Value);
                if (textParsed > 0)
                {
                    return textParsed;
                }
            }
        }
        catch
        {
            return 0;
        }

        return 0;
    }

    private static int ParseSmxBigBagValue(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || string.Equals(value, "Vanilla", StringComparison.OrdinalIgnoreCase))
        {
            return 0;
        }

        var trimmed = value!.Trim();
        return int.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) ? Math.Max(0, parsed) : 0;
    }

    private static (int rows, int columns) ChooseGrid(int visibleSlots)
    {
        if (visibleSlots >= 75 && visibleSlots % 15 == 0)
        {
            return (visibleSlots / 15, 15);
        }

        if (visibleSlots % 10 == 0)
        {
            return (visibleSlots / 10, 10);
        }

        if (visibleSlots % 9 == 0)
        {
            return (visibleSlots / 9, 9);
        }

        var columns = (int)Math.Ceiling(Math.Sqrt(visibleSlots));
        var rows = (int)Math.Ceiling(visibleSlots / (double)columns);
        return (Math.Max(1, rows), Math.Max(1, columns));
    }

    private static BackpackLayout? TryReadLayout(string windowsPath)
    {
        try
        {
            var doc = XDocument.Load(windowsPath, LoadOptions.PreserveWhitespace);
            var window = doc.Descendants("window")
                .LastOrDefault(element => string.Equals((string?)element.Attribute("name"), "windowBackpack", StringComparison.OrdinalIgnoreCase));

            var grid = window?.Descendants("grid")
                .LastOrDefault(element =>
                    string.Equals((string?)element.Attribute("name"), "inventory", StringComparison.OrdinalIgnoreCase) &&
                    HasBackpackController(element));

            if (window is null || grid is null)
            {
                return TryReadPatchLayout(doc, windowsPath);
            }

            var controller = ReadString(grid, "controller", string.Empty);
            var source = GetLayoutSourceName(windowsPath);
            var isSmx = windowsPath.IndexOf("SMXcore", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        controller.IndexOf("Quartz.Backpack", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        grid.Elements().Any(child => child.Name.LocalName.IndexOf("smx_backpack_item_stack", StringComparison.OrdinalIgnoreCase) >= 0);

            if (isSmx)
            {
                return BackpackLayout.SmxStandard("SMXcore windows.xml");
            }

            return new BackpackLayout(
                ReadInt(grid, "rows", 5),
                ReadInt(grid, "cols", 9),
                ReadInt(grid, "cell_width", 67),
                ReadInt(grid, "cell_height", 67),
                ReadString(grid, "pos", "3,-3"),
                ReadInt(window, "width", 620),
                ReadInt(window, "height", 340),
                isSmx ? "SMXcore windows.xml" : source,
                isSmx,
                ReadBackpackStackElementName(grid));
        }
        catch
        {
            return null;
        }
    }

    private static BackpackLayout? TryReadPatchLayout(XDocument doc, string windowsPath)
    {
        var source = GetLayoutSourceName(windowsPath);
        var backpackController = ReadPatchSetValue(doc, "windowBackpack", "@controller");
        var stackElement = ReadPatchedBackpackStackElement(doc);
        var touchesBackpack = !string.IsNullOrWhiteSpace(backpackController) ||
                              !string.IsNullOrWhiteSpace(stackElement) ||
                              doc.Descendants().Any(element =>
                                  ((string?)element.Attribute("xpath"))?.IndexOf("windowBackpack", StringComparison.OrdinalIgnoreCase) >= 0);

        if (!touchesBackpack)
        {
            return null;
        }

        var rows = ReadPatchSetInt(doc, "@rows", 5, requireInventoryGrid: true);
        var columns = ReadPatchSetInt(doc, "@cols", 9, requireInventoryGrid: true);
        var cellWidth = ReadPatchSetInt(doc, "@cell_width", ReadPatchedBackpackStackCellSize(doc, 67), requireInventoryGrid: true);
        var cellHeight = ReadPatchSetInt(doc, "@cell_height", cellWidth, requireInventoryGrid: true);
        var position = ReadPatchSetValue(doc, "grid[@name='inventory']", "@pos") ?? "3,-3";
        var width = ReadPatchSetInt(doc, "/@width", 620, requireInventoryGrid: false);
        var height = ReadPatchSetInt(doc, "/@height", 340, requireInventoryGrid: false);
        stackElement = string.IsNullOrWhiteSpace(stackElement) ? "item_stack" : stackElement;

        return new BackpackLayout(rows, columns, cellWidth, cellHeight, position, width, height, source, false, stackElement!);
    }

    private static string? ReadPatchSetValue(XDocument doc, string xpathContains, string attributeToken)
    {
        return doc.Descendants("set")
            .LastOrDefault(element =>
            {
                var xpath = (string?)element.Attribute("xpath") ?? string.Empty;
                return xpath.IndexOf("windowBackpack", StringComparison.OrdinalIgnoreCase) >= 0 &&
                       xpath.IndexOf(xpathContains, StringComparison.OrdinalIgnoreCase) >= 0 &&
                       xpath.IndexOf(attributeToken, StringComparison.OrdinalIgnoreCase) >= 0;
            })?.Value;
    }

    private static int ReadPatchSetInt(XDocument doc, string attributeToken, int fallback, bool requireInventoryGrid)
    {
        var value = doc.Descendants("set")
            .LastOrDefault(element =>
            {
                var xpath = (string?)element.Attribute("xpath") ?? string.Empty;
                if (xpath.IndexOf("windowBackpack", StringComparison.OrdinalIgnoreCase) < 0 ||
                    xpath.IndexOf(attributeToken, StringComparison.OrdinalIgnoreCase) < 0)
                {
                    return false;
                }

                return !requireInventoryGrid ||
                       xpath.IndexOf("grid[@name='inventory']", StringComparison.OrdinalIgnoreCase) >= 0;
            })?.Value;

        return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            ? Math.Max(1, parsed)
            : fallback;
    }

    private static string? ReadPatchedBackpackStackElement(XDocument doc)
    {
        var stackPatch = doc.Descendants("set")
            .Select(element => (string?)element.Attribute("xpath") ?? string.Empty)
            .LastOrDefault(xpath =>
                xpath.IndexOf("windowBackpack", StringComparison.OrdinalIgnoreCase) >= 0 &&
                xpath.IndexOf("grid[@name='inventory']", StringComparison.OrdinalIgnoreCase) >= 0 &&
                xpath.IndexOf("_backpack_stack", StringComparison.OrdinalIgnoreCase) >= 0);

        if (!string.IsNullOrWhiteSpace(stackPatch))
        {
            var slash = stackPatch!.LastIndexOf('/');
            var beforeAttribute = slash >= 0 ? stackPatch.Substring(0, slash) : stackPatch;
            var previousSlash = beforeAttribute.LastIndexOf('/');
            var elementName = previousSlash >= 0 ? beforeAttribute.Substring(previousSlash + 1) : beforeAttribute;
            elementName = elementName.Trim();
            if (!string.IsNullOrWhiteSpace(elementName) && elementName.IndexOf("[", StringComparison.OrdinalIgnoreCase) < 0)
            {
                return elementName;
            }
        }

        foreach (var append in doc.Descendants("append").Reverse())
        {
            var xpath = (string?)append.Attribute("xpath") ?? string.Empty;
            if (xpath.IndexOf("windowBackpack", StringComparison.OrdinalIgnoreCase) < 0 ||
                xpath.IndexOf("grid[@name='inventory']", StringComparison.OrdinalIgnoreCase) < 0)
            {
                continue;
            }

            var child = append.Elements().FirstOrDefault();
            if (child is not null)
            {
                return child.Name.LocalName;
            }
        }

        return null;
    }

    private static int ReadPatchedBackpackStackCellSize(XDocument doc, int fallback)
    {
        foreach (var append in doc.Descendants("append").Reverse())
        {
            var xpath = (string?)append.Attribute("xpath") ?? string.Empty;
            if (xpath.IndexOf("windowBackpack", StringComparison.OrdinalIgnoreCase) < 0 ||
                xpath.IndexOf("grid[@name='inventory']", StringComparison.OrdinalIgnoreCase) < 0)
            {
                continue;
            }

            var value = (string?)append.Elements().FirstOrDefault()?.Attribute("cell_size");
            if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) && parsed > 0)
            {
                return parsed;
            }
        }

        return fallback;
    }

    private static string ReadBackpackStackElementName(XElement grid)
    {
        return grid.Elements().FirstOrDefault()?.Name.LocalName ?? "item_stack";
    }

    private static bool HasBackpackController(XElement grid)
    {
        var controller = (string?)grid.Attribute("controller");
        if (string.Equals(controller, "Backpack", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return grid.Elements().Any(child => child.Name.LocalName.IndexOf("backpack", StringComparison.OrdinalIgnoreCase) >= 0);
    }

    private static string GetLayoutSourceName(string windowsPath)
    {
        try
        {
            var xuiDir = Directory.GetParent(windowsPath);
            var configDir = xuiDir?.Parent;
            var modDir = configDir?.Parent;
            var modName = modDir?.Name;
            if (string.IsNullOrWhiteSpace(modName))
            {
                return Path.GetFileName(windowsPath);
            }

            return NormalizeUiSourceName(modName!);
        }
        catch
        {
            return Path.GetFileName(windowsPath);
        }
    }

    private static string NormalizeUiSourceName(string modName)
    {
        if (modName.Equals("SteelshotUi", StringComparison.OrdinalIgnoreCase))
        {
            return "SteelShotUI";
        }

        if (modName.Equals("ZZ_SteelshotBackpack12x7", StringComparison.OrdinalIgnoreCase))
        {
            return "SteelShot Backpack 12x7";
        }

        return modName;
    }

    private static int ReadInt(XElement element, string attribute, int fallback)
    {
        var value = (string?)element.Attribute(attribute);
        return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) ? parsed : fallback;
    }

    private static int ReadFixedPages(string modRoot)
    {
        try
        {
            var path = Path.Combine(modRoot, "Config", "AdaptiveBackpack.xml");
            if (!File.Exists(path))
            {
                return 4;
            }

            var doc = XDocument.Load(path);
            var value = (string?)doc.Root?.Element("Paging")?.Attribute("fixedPages");
            return Math.Max(1, int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var pages) ? pages : 4);
        }
        catch
        {
            return 4;
        }
    }

    private static bool ReadPagingBool(string modRoot, string attribute, bool fallback)
    {
        try
        {
            var path = Path.Combine(modRoot, "Config", "AdaptiveBackpack.xml");
            if (!File.Exists(path))
            {
                return fallback;
            }

            var value = (string?)XDocument.Load(path).Root?.Element("Paging")?.Attribute(attribute);
            return bool.TryParse(value, out var parsed) ? parsed : fallback;
        }
        catch
        {
            return fallback;
        }
    }

    private static PagingOptions ReadPagingOptions(string modRoot)
    {
        return new PagingOptions(
            ReadPagingBool(modRoot, "shiftMouseWheel", true),
            ReadPageFillDisplay(modRoot),
            ReadPagingBool(modRoot, "debugLogging", false),
            ReadPagingBool(modRoot, "uiTestMode", false),
            ReadPagingBool(modRoot, "compatibilityMessage", true),
            ReadPagingText(modRoot, "vanillaBackpackButtonPos", "auto"),
            ReadPagingText(modRoot, "smxBackpackButtonPos", "120,-710"),
            ReadPagingText(modRoot, "smxDeathBackpackButtonPos", "120,-680"));
    }

    private static string ReadPagingText(string modRoot, string attribute, string fallback)
    {
        try
        {
            var path = Path.Combine(modRoot, "Config", "AdaptiveBackpack.xml");
            if (!File.Exists(path))
            {
                return fallback;
            }

            var value = (string?)XDocument.Load(path).Root?.Element("Paging")?.Attribute(attribute);
            return string.IsNullOrWhiteSpace(value) ? fallback : value!;
        }
        catch
        {
            return fallback;
        }
    }

    private static string ReadPageFillDisplay(string modRoot)
    {
        var value = ReadPagingText(modRoot, "pageFillDisplay", "count");
        if (string.IsNullOrWhiteSpace(value))
        {
            return "count";
        }

        var normalized = value.Trim().ToLowerInvariant();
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

    private static string ReadString(XElement element, string attribute, string fallback)
    {
        var value = (string?)element.Attribute(attribute);
        return string.IsNullOrWhiteSpace(value) ? fallback : value!;
    }

    private static void WriteWindowsXml(string modRoot, BackpackLayout layout, int fixedPages, int deathBackpackSlots, PagingOptions pagingOptions)
    {
        var xml = BuildWindowsXml(layout, fixedPages, deathBackpackSlots, pagingOptions);
        WriteXuiWindowsXml(Path.Combine(modRoot, "Config", "XUi_InGame"), xml);
        WriteXuiWindowsXml(Path.Combine(modRoot, "Config", "XUi"), xml);
    }

    private static void WriteXuiWindowsXml(string xuiDir, string xml)
    {
        Directory.CreateDirectory(xuiDir);
        File.WriteAllText(Path.Combine(xuiDir, "windows.xml"), xml, Encoding.UTF8);
    }

    private static void WriteEntityClassesXml(string modRoot, int totalSlots, int baseCarryCapacity)
    {
        var configDir = Path.Combine(modRoot, "Config");
        Directory.CreateDirectory(configDir);
        File.WriteAllText(Path.Combine(configDir, "entityclasses.xml"), BuildEntityClassesXml(totalSlots, baseCarryCapacity), Encoding.UTF8);
    }

    private static void WriteProgressionXml(string modRoot, CarryCapacityProgression carry)
    {
        var configDir = Path.Combine(modRoot, "Config");
        Directory.CreateDirectory(configDir);
        File.WriteAllText(Path.Combine(configDir, "progression.xml"), BuildProgressionXml(carry), Encoding.UTF8);
    }

    private static void WriteBuffsXml(string modRoot, int totalSlots)
    {
        var configDir = Path.Combine(modRoot, "Config");
        Directory.CreateDirectory(configDir);
        File.WriteAllText(Path.Combine(configDir, "buffs.xml"), BuildBuffsXml(totalSlots), Encoding.UTF8);
    }

    private static void WriteLootXml(string modRoot, BackpackLayout layout, int fixedPages)
    {
        var configDir = Path.Combine(modRoot, "Config");
        Directory.CreateDirectory(configDir);
        File.WriteAllText(Path.Combine(configDir, "loot.xml"), BuildLootXml(layout, fixedPages), Encoding.UTF8);
    }

    private static string BuildLootXml(BackpackLayout layout, int fixedPages)
    {
        var deathRows = GetDeathBackpackRows(layout, layout.VisibleSlots * fixedPages);
        var bicycleSize = layout.IsSmx ? "5,2" : "10,1";
        var minibikeSize = layout.IsSmx ? "5,6" : "10,3";
        var motorcycleSize = layout.IsSmx ? "5,8" : "10,4";
        var gyrocopterSize = layout.IsSmx ? "5,10" : "10,5";
        var truckSize = layout.IsSmx ? "5,18" : "10,9";
        var droneSize = layout.IsSmx ? "5,4" : "9,2";
        var woodStorageSize = layout.IsSmx ? "5,10" : "8,6";
        var ironStorageSize = layout.IsSmx ? "5,13" : "8,8";
        var steelStorageSize = layout.IsSmx ? "5,16" : "8,10";
        return
            "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\r\n" +
            "<configs>\r\n" +
            $"  <!-- Death backpack includes {DeathBackpackReserveSlots} reserved slots for toolbelt and equipped items. -->\r\n" +
            $"  <set xpath=\"/lootcontainers/lootcontainer[@name='playerBackpack']/@size\">{layout.Columns},{deathRows}</set>\r\n" +
            "\r\n" +
            "  <!-- Player writable storage. SMX keeps its 5-column layout; runtime removes filler UI slots. -->\r\n" +
            $"  <set xpath=\"/lootcontainers/lootcontainer[@name='playerWoodWritableStorage']/@size\">{woodStorageSize}</set>\r\n" +
            $"  <set xpath=\"/lootcontainers/lootcontainer[@name='playerIronWritableStorage']/@size\">{ironStorageSize}</set>\r\n" +
            $"  <set xpath=\"/lootcontainers/lootcontainer[@name='playerSteelWritableStorage']/@size\">{steelStorageSize}</set>\r\n" +
            "\r\n" +
            "  <!-- Vehicle storage. Keep vanilla/expected capacities instead of scaling them with the backpack. -->\r\n" +
            $"  <set xpath=\"/lootcontainers/lootcontainer[@name='vehicleBicycle']/@size\">{bicycleSize}</set>\r\n" +
            $"  <set xpath=\"/lootcontainers/lootcontainer[@name='vehicleMinibike']/@size\">{minibikeSize}</set>\r\n" +
            $"  <set xpath=\"/lootcontainers/lootcontainer[@name='vehicleMotorcycle']/@size\">{motorcycleSize}</set>\r\n" +
            $"  <set xpath=\"/lootcontainers/lootcontainer[@name='vehicleGyrocopter']/@size\">{gyrocopterSize}</set>\r\n" +
            $"  <set xpath=\"/lootcontainers/lootcontainer[@name='vehicle4x4Truck']/@size\">{truckSize}</set>\r\n" +
            "\r\n" +
            "  <!-- Drone storage. User target: 18 slots. -->\r\n" +
            $"  <set xpath=\"/lootcontainers/lootcontainer[@name='roboticDrone']/@size\">{droneSize}</set>\r\n" +
            "</configs>\r\n";
    }

    private static string BuildEntityClassesXml(int totalSlots, int baseCarryCapacity)
    {
        return
            "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\r\n" +
            "<configs>\r\n" +
            "  <!-- Auto-generated from active UI visible backpack slots x fixed page count. -->\r\n" +
            $"  <set xpath=\"/entity_classes/entity_class[@name='playerMale']/effect_group/passive_effect[@name='BagSize' and @operation='base_set']/@value\">{totalSlots}</set>\r\n" +
            $"  <set xpath=\"/entity_classes/entity_class[@name='playerMale']/effect_group/passive_effect[@name='CarryCapacity']/@value\">{baseCarryCapacity}</set>\r\n" +
            "</configs>\r\n";
    }

    private static string BuildProgressionXml(CarryCapacityProgression carry)
    {
        return
            "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\r\n" +
            "<configs>\r\n" +
            "  <!-- Auto-generated Pack Mule scaling. 35% of the backpack starts unlocked; the remaining 65% unlocks evenly across Pack Mule levels 1-5. -->\r\n" +
            $"  <set xpath=\"/progression/perks/perk[@name='perkPackMule']/effect_group/passive_effect[@name='CarryCapacity' and @operation='base_add']/@value\">{carry.PackMuleValues}</set>\r\n" +
            "</configs>\r\n";
    }

    private static string BuildBuffsXml(int totalSlots)
    {
        totalSlots = Math.Max(1, totalSlots);

        return
            "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\r\n" +
            "<configs>\r\n" +
            "  <!-- Auto-generated carry-capacity buff scaling. Vanilla steroids use a fixed CarryCapacity of 50, which can lower capacity on expanded backpacks. -->\r\n" +
            $"  <set xpath=\"//buff[@name='buffDrugSteroids']//passive_effect[@name='CarryCapacity' and @operation='base_set']/@value\">{totalSlots}</set>\r\n" +
            $"  <set xpath=\"//buff[@name='god']//passive_effect[@name='CarryCapacity' and @operation='base_set']/@value\">{totalSlots}</set>\r\n" +
            $"  <set xpath=\"//buff[@name='twitch_buffPackMule']//passive_effect[@name='CarryCapacity' and @operation='base_set']/@value\">{totalSlots}</set>\r\n" +
            "</configs>\r\n";
    }

    private static int GetDeathBackpackRows(BackpackLayout layout, int backpackSlots)
    {
        return (int)Math.Ceiling((backpackSlots + DeathBackpackReserveSlots) / (double)Math.Max(1, layout.Columns));
    }

    private static int GetDeathBackpackSlots(BackpackLayout layout, int backpackSlots)
    {
        return layout.Columns * GetDeathBackpackRows(layout, backpackSlots);
    }

    private static void WriteAdaptiveBackpackXml(string modRoot, int totalSlots, int deathBackpackSlots, int fixedPages, PagingOptions pagingOptions)
    {
        var configDir = Path.Combine(modRoot, "Config");
        Directory.CreateDirectory(configDir);
        File.WriteAllText(Path.Combine(configDir, "AdaptiveBackpack.xml"), BuildAdaptiveBackpackXml(totalSlots, deathBackpackSlots, fixedPages, pagingOptions), Encoding.UTF8);
    }

    private static string BuildAdaptiveBackpackXml(int totalSlots, int deathBackpackSlots, int fixedPages, PagingOptions pagingOptions)
    {
        return
            "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\r\n" +
            "<AdaptiveBackpack>\r\n" +
            "  <!-- Change Paging fixedPages to the number of backpack pages you want. Backpack slots, Pack Mule scaling, generated UI buttons, and Death Backpack capacity are rebuilt from this value and the detected UI grid. -->\r\n" +
            $"  <Backpack totalSlots=\"{totalSlots}\" mode=\"auto\" />\r\n" +
            $"  <DeathBackpack totalSlots=\"{deathBackpackSlots}\" mode=\"auto\" />\r\n" +
            "  <Storage totalSlots=\"80\" mode=\"fixed\" />\r\n" +
            "\r\n" +
            "  <Vehicles mode=\"fixed\">\r\n" +
            "    <Vehicle name=\"vehicleBicycle\" slots=\"10\" />\r\n" +
            "    <Vehicle name=\"vehicleMinibike\" slots=\"30\" />\r\n" +
            "    <Vehicle name=\"vehicleMotorcycle\" slots=\"40\" />\r\n" +
            "    <Vehicle name=\"vehicleGyrocopter\" slots=\"50\" />\r\n" +
            "    <Vehicle name=\"vehicle4x4Truck\" slots=\"90\" />\r\n" +
            "    <Vehicle name=\"roboticDrone\" slots=\"18\" />\r\n" +
            "    <Vehicle name=\"roboticDrone1\" slots=\"18\" />\r\n" +
            "  </Vehicles>\r\n" +
            "\r\n" +
            $"  <Paging fixedPages=\"{fixedPages}\" autoScaleBackpackSlots=\"true\" useExistingUiPaging=\"true\" injectIfMissing=\"true\" logDetection=\"true\" shiftMouseWheel=\"{ToXmlBool(pagingOptions.ShiftMouseWheel)}\" pageFillDisplay=\"{Escape(pagingOptions.PageFillDisplayMode)}\" debugLogging=\"{ToXmlBool(pagingOptions.DebugLogging)}\" uiTestMode=\"{ToXmlBool(pagingOptions.UiTestMode)}\" compatibilityMessage=\"{ToXmlBool(pagingOptions.CompatibilityMessage)}\" vanillaBackpackButtonPos=\"{Escape(pagingOptions.VanillaBackpackButtonPos)}\" smxBackpackButtonPos=\"{Escape(pagingOptions.SmxBackpackButtonPos)}\" smxDeathBackpackButtonPos=\"{Escape(pagingOptions.SmxDeathBackpackButtonPos)}\" />\r\n" +
            "</AdaptiveBackpack>\r\n";
    }

    private static string BuildWindowsXml(BackpackLayout layout, int fixedPages, int deathBackpackSlots, PagingOptions pagingOptions)
    {
        if (layout.IsSmx)
        {
            return BuildSmxWindowsXml(layout, fixedPages, deathBackpackSlots, pagingOptions);
        }

        var backpackButtonPos = IsAutoPosition(pagingOptions.VanillaBackpackButtonPos)
            ? layout.PageButtonPosition
            : pagingOptions.VanillaBackpackButtonPos;
        var deathPageCount = GetDeathBackpackPageCount(deathBackpackSlots);
        var deathButtonWidth = Math.Max(190, deathPageCount * 34);
        var sb = new StringBuilder();
        sb.AppendLine("<?xml version=\"1.0\" encoding=\"UTF-8\"?>");
        sb.AppendLine("<configs>");
        sb.AppendLine($"  <set xpath=\"//window[@name='windowBackpack']/@width\">{layout.RequiredWindowWidth}</set>");
        sb.AppendLine();
        sb.AppendLine("  <insertAfter xpath=\"//window[@name='windowBackpack']/*[@name='content']\">");
        sb.AppendLine("    <rect name=\"PaddyPaginatedBackpack\" pos=\"-3,-45\" depth=\"100\">");
        sb.AppendLine($"      <rect name=\"tabsHeader\" pos=\"{Escape(backpackButtonPos)}\" visible=\"true\">");
        for (var page = 1; page <= fixedPages; page++)
        {
            var y = (page - 1) * -38;
            sb.AppendLine($"        <simplebutton depth=\"100\" name=\"paddyPage{page}\" pos=\"0,{y}\" width=\"38\" height=\"34\" font_size=\"13\" sound=\"[paging_click]\" disabled_font_color=\"0,0,0,0\" caption=\"{page}\" />");
        }
        sb.AppendLine("      </rect>");
        sb.AppendLine();
        sb.AppendLine("      <panel name=\"content\" depth=\"0\" disableautobackground=\"true\">");
        sb.AppendLine($"        <grid depth=\"10\" name=\"inventory\" rows=\"{layout.Rows}\" cols=\"{layout.Columns}\" pos=\"{Escape(layout.Position)}\" cell_width=\"{layout.CellWidth}\" cell_height=\"{layout.CellHeight}\" controller=\"Backpack\" repeat_content=\"true\">");
        sb.AppendLine($"          <{layout.BackpackStackElementName} name=\"0\" cell_size=\"{layout.CellWidth}\" />");
        sb.AppendLine("        </grid>");
        sb.AppendLine("      </panel>");
        sb.AppendLine("    </rect>");
        sb.AppendLine("  </insertAfter>");
        sb.AppendLine();
        sb.AppendLine("  <remove xpath=\"//window[@name='windowBackpack']/*[@name='content']\" />");
        sb.AppendLine();
        sb.AppendLine("  <insertAfter xpath=\"//window[@name='windowLooting']/*[@name='header']\">");
        sb.AppendLine($"    <rect name=\"PaddyLootPageButtons\" pos=\"6,-386\" width=\"{deathButtonWidth}\" height=\"34\" depth=\"100\" visible=\"true\">");
        for (var page = 1; page <= deathPageCount; page++)
        {
            var x = (page - 1) * 34;
            sb.AppendLine($"      <simplebutton depth=\"100\" name=\"paddyLootPage{page}\" pos=\"{x},0\" width=\"30\" height=\"30\" font_size=\"20\" sound=\"[paging_click]\" disabled_font_color=\"0,0,0,0\" caption=\"{page}\" />");
        }
        sb.AppendLine("    </rect>");
        sb.AppendLine("  </insertAfter>");
        sb.AppendLine("</configs>");
        return sb.ToString();
    }

    private static string BuildSmxWindowsXml(BackpackLayout layout, int fixedPages, int deathBackpackSlots, PagingOptions pagingOptions)
    {
        var backpackButtonWidth = Math.Max(190, fixedPages * 42);
        var deathPageCount = GetDeathBackpackPageCount(deathBackpackSlots);
        var deathButtonWidth = Math.Max(190, deathPageCount * 42);
        var sb = new StringBuilder();
        sb.AppendLine("<?xml version=\"1.0\" encoding=\"UTF-8\"?>");
        sb.AppendLine("<configs>");
        sb.AppendLine($"  <set xpath=\"//window[@name='windowBackpack']/@width\">{layout.RequiredWindowWidth}</set>");
        sb.AppendLine();
        sb.AppendLine("  <insertAfter xpath=\"//window[@name='windowBackpack']//scrollview[@name='scrollview']\">");
        sb.AppendLine($"    <rect name=\"PaddyPageButtons\" pos=\"{Escape(pagingOptions.SmxBackpackButtonPos)}\" width=\"{backpackButtonWidth}\" height=\"42\" depth=\"100\" visible=\"true\">");
        for (var page = 1; page <= fixedPages; page++)
        {
            var x = (page - 1) * 42;
            sb.AppendLine($"      <simplebutton depth=\"100\" name=\"paddyPage{page}\" pos=\"{x},0\" width=\"38\" height=\"38\" font_size=\"13\" sound=\"[paging_click]\" bordercolor=\"[transparent]\" defaultsprite=\"menu_empty\" defaultcolor=\"[darkGrey]\" hoversprite=\"smx_button_foreground\" hovercolor=\"[lightGrey]\" selectedsprite=\"smx_button_foreground\" selectedcolor=\"[white]\" foregroundlayer=\"true\" caption=\"{page}\" />");
        }
        sb.AppendLine("    </rect>");
        sb.AppendLine("  </insertAfter>");
        sb.AppendLine();
        sb.AppendLine("  <insertAfter xpath=\"//window[@name='windowLooting']//scrollview[@name='scrollview']\">");
        sb.AppendLine($"    <rect name=\"PaddyLootPageButtons\" pos=\"{Escape(pagingOptions.SmxDeathBackpackButtonPos)}\" width=\"{deathButtonWidth}\" height=\"42\" depth=\"100\" visible=\"true\">");
        for (var page = 1; page <= deathPageCount; page++)
        {
            var x = (page - 1) * 42;
            sb.AppendLine($"      <simplebutton depth=\"100\" name=\"paddyLootPage{page}\" pos=\"{x},0\" width=\"38\" height=\"38\" font_size=\"20\" sound=\"[paging_click]\" bordercolor=\"[transparent]\" defaultsprite=\"menu_empty\" defaultcolor=\"[darkGrey]\" hoversprite=\"smx_button_foreground\" hovercolor=\"[lightGrey]\" selectedsprite=\"smx_button_foreground\" selectedcolor=\"[white]\" foregroundlayer=\"true\" caption=\"{page}\" />");
        }
        sb.AppendLine("    </rect>");
        sb.AppendLine("  </insertAfter>");
        sb.AppendLine("</configs>");
        return sb.ToString();
    }

    private static int GetDeathBackpackPageCount(int deathBackpackSlots)
    {
        return Math.Max(1, (int)Math.Ceiling(deathBackpackSlots / (double)DeathBackpackVisibleSlots));
    }

    private static string Escape(string value)
    {
        return value.Replace("&", "&amp;").Replace("\"", "&quot;");
    }

    private static string ToXmlBool(bool value)
    {
        return value.ToString().ToLowerInvariant();
    }

    private static bool IsAutoPosition(string value)
    {
        return string.IsNullOrWhiteSpace(value) || string.Equals(value.Trim(), "auto", StringComparison.OrdinalIgnoreCase);
    }

    private sealed class PagingOptions
    {
        public PagingOptions(bool shiftMouseWheel, string pageFillDisplayMode, bool debugLogging, bool uiTestMode, bool compatibilityMessage, string vanillaBackpackButtonPos, string smxBackpackButtonPos, string smxDeathBackpackButtonPos)
        {
            ShiftMouseWheel = shiftMouseWheel;
            PageFillDisplayMode = string.IsNullOrWhiteSpace(pageFillDisplayMode) ? "count" : pageFillDisplayMode;
            DebugLogging = debugLogging;
            UiTestMode = uiTestMode;
            CompatibilityMessage = compatibilityMessage;
            VanillaBackpackButtonPos = string.IsNullOrWhiteSpace(vanillaBackpackButtonPos) ? "auto" : vanillaBackpackButtonPos;
            SmxBackpackButtonPos = string.IsNullOrWhiteSpace(smxBackpackButtonPos) ? "120,-710" : smxBackpackButtonPos;
            SmxDeathBackpackButtonPos = string.IsNullOrWhiteSpace(smxDeathBackpackButtonPos) ? "120,-680" : smxDeathBackpackButtonPos;
        }

        public bool ShiftMouseWheel { get; }
        public string PageFillDisplayMode { get; }
        public bool DebugLogging { get; }
        public bool UiTestMode { get; }
        public bool CompatibilityMessage { get; }
        public string VanillaBackpackButtonPos { get; }
        public string SmxBackpackButtonPos { get; }
        public string SmxDeathBackpackButtonPos { get; }
    }

    private sealed class BackpackLayout
    {
        public static readonly BackpackLayout Default = new BackpackLayout(5, 9, 67, 67, "3,-3", 620, 340, "Default", false);
        public static BackpackLayout SmxStandard(string source) => new BackpackLayout(9, 5, 101, 101, "50,0", 610, 880, source, true);

        public BackpackLayout(int rows, int columns, int cellWidth, int cellHeight, string position, int windowWidth, int windowHeight, string source, bool isSmx, string backpackStackElementName = "item_stack")
        {
            Rows = Math.Max(1, rows);
            Columns = Math.Max(1, columns);
            CellWidth = Math.Max(1, cellWidth);
            CellHeight = Math.Max(1, cellHeight);
            Position = position;
            WindowWidth = windowWidth;
            WindowHeight = windowHeight;
            Source = string.IsNullOrWhiteSpace(source) ? "Unknown" : source;
            IsSmx = isSmx;
            BackpackStackElementName = string.IsNullOrWhiteSpace(backpackStackElementName) ? "item_stack" : backpackStackElementName;
        }

        public int Rows { get; }
        public int Columns { get; }
        public int CellWidth { get; }
        public int CellHeight { get; }
        public string Position { get; }
        public int WindowWidth { get; }
        public int WindowHeight { get; }
        public string Source { get; }
        public bool IsSmx { get; }
        public string BackpackStackElementName { get; }
        public int VisibleSlots => Rows * Columns;
        public int RequiredWindowWidth => Math.Max(WindowWidth, Columns * CellWidth + 48);
        public BackpackLayout WithGrid(int rows, int columns, string source)
        {
            return new BackpackLayout(rows, columns, CellWidth, CellHeight, Position, WindowWidth, WindowHeight, source, IsSmx, BackpackStackElementName);
        }

        public string PageButtonPosition
        {
            get
            {
                var parts = Position.Split(',');
                var x = 3;
                var y = -3;

                if (parts.Length > 0)
                {
                    int.TryParse(parts[0].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out x);
                }

                if (parts.Length > 1)
                {
                    int.TryParse(parts[1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out y);
                }

                var rightEdge = x + Columns * CellWidth + 8;
                return rightEdge.ToString(CultureInfo.InvariantCulture) + "," + y.ToString(CultureInfo.InvariantCulture);
            }
        }
    }

    private readonly struct ExternalSlotTarget
    {
        public ExternalSlotTarget(int totalSlots, string source)
        {
            TotalSlots = totalSlots;
            Source = source;
        }

        public int TotalSlots { get; }
        public string Source { get; }
    }

    private sealed class CarryCapacityProgression
    {
        private CarryCapacityProgression(int totalSlots, int baseCarryCapacity, int[] packMuleAdds)
        {
            TotalSlots = totalSlots;
            BaseCarryCapacity = baseCarryCapacity;
            PackMuleAdds = packMuleAdds;
        }

        public int TotalSlots { get; }
        public int BaseCarryCapacity { get; }
        public int[] PackMuleAdds { get; }
        public string PackMuleValues => string.Join(",", PackMuleAdds.Select(value => value.ToString(CultureInfo.InvariantCulture)));

        public static CarryCapacityProgression FromTotalSlots(int totalSlots)
        {
            totalSlots = Math.Max(1, totalSlots);

            var baseCarry = Clamp((int)Math.Floor(totalSlots * 0.35d), 1, totalSlots);
            var lockedSlots = Math.Max(0, totalSlots - baseCarry);
            var levels = 5;
            var values = new int[levels];

            for (var index = 0; index < levels; index++)
            {
                values[index] = Clamp((int)Math.Round(lockedSlots * (index + 1) / (double)levels, MidpointRounding.AwayFromZero), 0, lockedSlots);
            }

            values[values.Length - 1] = lockedSlots;

            for (var index = 1; index < values.Length; index++)
            {
                if (values[index] < values[index - 1])
                {
                    values[index] = values[index - 1];
                }
            }

            return new CarryCapacityProgression(totalSlots, baseCarry, values);
        }

        private static int Clamp(int value, int min, int max)
        {
            return Math.Min(max, Math.Max(min, value));
        }
    }
}
