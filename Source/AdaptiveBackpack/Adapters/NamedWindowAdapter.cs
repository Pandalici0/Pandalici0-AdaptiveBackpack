using System.Collections.Generic;
using Paddy.AdaptiveBackpack.Runtime;

namespace Paddy.AdaptiveBackpack.Adapters;

internal sealed class NamedWindowAdapter : IUiAdapter
{
    private readonly string[] backpackWindows;
    private readonly string[] lootWindows;
    private readonly string[] vehicleWindows;

    public NamedWindowAdapter(string name, string[] backpackWindows, string[] lootWindows, string[] vehicleWindows)
    {
        Name = name;
        this.backpackWindows = backpackWindows;
        this.lootWindows = lootWindows;
        this.vehicleWindows = vehicleWindows;
    }

    public string Name { get; }

    public bool CanHandle(UiScanContext context)
    {
        foreach (var _ in context.FindWindows(backpackWindows))
        {
            return true;
        }

        return false;
    }

    public UiDetectionResult Scan(UiScanContext context)
    {
        return new UiDetectionResult
        {
            Backpack = Find(context, "backpack", backpackWindows),
            Loot = Find(context, "loot", lootWindows),
            Vehicle = Find(context, "vehicle", vehicleWindows)
        };
    }

    private static DetectedGrid? Find(UiScanContext context, string role, string[] windows)
    {
        foreach (var window in context.FindWindows(windows))
        {
            foreach (var grid in context.FindLikelyItemGrids(window))
            {
                if (grid.VisibleSlots > 0)
                {
                    return new DetectedGrid(role, window, grid);
                }
            }
        }

        return null;
    }
}
