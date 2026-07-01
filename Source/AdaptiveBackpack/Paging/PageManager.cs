using System;
using Paddy.AdaptiveBackpack.Adapters;
using Paddy.AdaptiveBackpack.Config;

namespace Paddy.AdaptiveBackpack.Paging;

internal sealed class PageManager
{
    private readonly AdaptiveBackpackSettings settings;

    public PageManager(AdaptiveBackpackSettings settings)
    {
        this.settings = settings;
    }

    public void Attach(UiDetectionResult detection)
    {
        AttachGrid(settings.Backpack.TotalSlots, detection.Backpack);
        AttachGrid(settings.DeathBackpack.TotalSlots, detection.Loot);
        AttachGrid(GetLargestVehicleSlotTarget(), detection.Vehicle);
    }

    private int GetLargestVehicleSlotTarget()
    {
        var largest = 0;
        foreach (var slots in settings.Vehicles.Values)
        {
            largest = Math.Max(largest, slots);
        }

        return largest;
    }

    private static void AttachGrid(int totalSlots, DetectedGrid? grid)
    {
        if (grid is null || grid.VisibleSlots <= 0)
        {
            return;
        }

        // Final implementation:
        // 1. Bind page state to this grid/window.
        // 2. Re-map visible slot index to real inventory/container index.
        // 3. Use existing paging controls if available.
        // 4. Inject next/previous/page label controls if no paging exists and config allows it.
        // 5. For vehicles, resolve the current vehicle container name and use its configured target size.
    }
}
