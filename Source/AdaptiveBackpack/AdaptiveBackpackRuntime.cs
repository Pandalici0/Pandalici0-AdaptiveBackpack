using System;
using Paddy.AdaptiveBackpack.Adapters;
using Paddy.AdaptiveBackpack.Config;
using Paddy.AdaptiveBackpack.Paging;
using Paddy.AdaptiveBackpack.Runtime;

namespace Paddy.AdaptiveBackpack;

internal static class AdaptiveBackpackRuntime
{
    private static AdaptiveBackpackSettings? settings;
    private static AdapterRegistry? adapters;
    private static PageManager? pageManager;

    public static AdaptiveBackpackSettings? Settings => settings;
    public static bool ActiveLayoutIsSmx { get; private set; }
    public static string ActiveLayoutName { get; private set; } = "Default";
    public static int ActiveLayoutVisibleSlots { get; private set; }
    public static int ActiveLayoutColumns { get; private set; }
    public static int ActiveLayoutRows { get; private set; }

    public static void SetActiveLayout(bool isSmx, string layoutName = "Default", int visibleSlots = 0, int columns = 0, int rows = 0)
    {
        ActiveLayoutIsSmx = isSmx;
        ActiveLayoutName = string.IsNullOrWhiteSpace(layoutName) ? "Default" : layoutName;
        ActiveLayoutVisibleSlots = visibleSlots;
        ActiveLayoutColumns = columns;
        ActiveLayoutRows = rows;
    }

    public static void Initialize()
    {
        settings = AdaptiveBackpackSettings.LoadDefault();
        AdaptiveBackpackLog.Configure(settings.Paging.DebugLogging || settings.Paging.UiTestMode);
        BackpackSlotLockState.Load();
        adapters = new AdapterRegistry(new IUiAdapter[]
        {
            new AutoDetectAdapter(),
            new NamedWindowAdapter("Vanilla", new[] { "windowBackpack" }, new[] { "windowLooting" }, new[] { "windowVehicleStorage" })
        });
        pageManager = new PageManager(settings);
        AdaptiveBackpackLog.Status(BuildStartupStatus(settings));
        AdaptiveBackpackLog.Info($"Settings loaded. shiftMouseWheel={settings.Paging.ShiftMouseWheel}, debugLogging={settings.Paging.DebugLogging}, uiTestMode={settings.Paging.UiTestMode}, compatibilityMessage={settings.Paging.CompatibilityMessage}.");
        if (settings.Paging.UiTestMode)
        {
            AdaptiveBackpackLog.Info("UI test mode is enabled. Use console commands 'pab status', 'pab selftest', 'pab conflicts', or 'pab report' to capture compatibility diagnostics.");
        }
    }

    public static string GetStatus()
    {
        return BuildStartupStatus(settings ?? AdaptiveBackpackSettings.LoadDefault());
    }

    private static string BuildStartupStatus(AdaptiveBackpackSettings activeSettings)
    {
        var uiName = ActiveLayoutIsSmx ? "SMX/Quartz" : ActiveLayoutName;
        var visibleSlots = ActiveLayoutVisibleSlots > 0 ? ActiveLayoutVisibleSlots : Math.Max(1, activeSettings.Backpack.TotalSlots / Math.Max(1, activeSettings.Paging.FixedPages));
        var columns = ActiveLayoutColumns > 0 ? ActiveLayoutColumns : 0;
        var rows = ActiveLayoutRows > 0 ? ActiveLayoutRows : 0;
        var grid = columns > 0 && rows > 0 ? $"{columns} cols x {rows} rows" : "unknown grid";
        var droneSlots = activeSettings.Vehicles.TryGetValue("roboticDrone", out var drone) ? drone : 18;

        return $"Detected UI: {uiName} | Grid: {grid} ({visibleSlots} visible slots/page) | Backpack: {activeSettings.Paging.FixedPages} pages x {visibleSlots} = {activeSettings.Backpack.TotalSlots} slots | DeathBackpack: {activeSettings.DeathBackpack.TotalSlots} slots | Vehicles: bicycle 10, minibike 30, motorcycle 40, gyrocopter 50, 4x4 90 | Drone: {droneSlots} slots.";
    }

    public static void OnUiReady(object xuiRoot)
    {
        if (settings is null || adapters is null || pageManager is null)
        {
            Initialize();
        }

        try
        {
            var context = UiScanContext.FromRoot(xuiRoot);
            var adapter = adapters!.Resolve(context);
            var result = adapter.Scan(context);

            pageManager!.Attach(result);
        }
        catch (Exception exception)
        {
            AdaptiveBackpackLog.Error("Failed to attach adaptive UI layer.", exception);
        }
    }
}
