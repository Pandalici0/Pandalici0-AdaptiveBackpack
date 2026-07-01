using System.Linq;
using Paddy.AdaptiveBackpack.Runtime;

namespace Paddy.AdaptiveBackpack.Adapters;

internal sealed class AutoDetectAdapter : IUiAdapter
{
    public string Name => "AutoDetect";

    public bool CanHandle(UiScanContext context) => true;

    public UiDetectionResult Scan(UiScanContext context)
    {
        return new UiDetectionResult
        {
            Backpack = FindBestGrid(context, "backpack", "windowBackpack"),
            Loot = FindBestGrid(context, "loot", "windowLooting", "windowLoot", "windowContainer"),
            Vehicle = FindBestGrid(context, "vehicle", "windowVehicleStorage", "windowVehicle")
        };
    }

    private static DetectedGrid? FindBestGrid(UiScanContext context, string role, params string[] windowNames)
    {
        foreach (var window in context.FindWindows(windowNames))
        {
            var grid = context.FindLikelyItemGrids(window)
                .Where(candidate => candidate.VisibleSlots > 0)
                .OrderByDescending(candidate => ScoreGrid(role, candidate))
                .FirstOrDefault();

            if (grid is not null)
            {
                return new DetectedGrid(role, window, grid);
            }
        }

        return null;
    }

    private static int ScoreGrid(string role, UiNode grid)
    {
        var score = grid.VisibleSlots;
        var text = $"{grid.Name} {grid.Controller}".ToLowerInvariant();

        if (text.Contains("inventory") || text.Contains("item") || text.Contains("queue"))
        {
            score += 1000;
        }

        if (role == "backpack" && text.Contains("backpack"))
        {
            score += 1000;
        }

        if (role == "vehicle" && text.Contains("vehicle"))
        {
            score += 1000;
        }

        if (role == "loot" && (text.Contains("loot") || text.Contains("container")))
        {
            score += 1000;
        }

        return score;
    }
}
