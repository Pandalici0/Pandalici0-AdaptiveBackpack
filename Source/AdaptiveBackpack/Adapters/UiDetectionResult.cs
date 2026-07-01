using Paddy.AdaptiveBackpack.Runtime;

namespace Paddy.AdaptiveBackpack.Adapters;

internal sealed class UiDetectionResult
{
    public DetectedGrid? Backpack { get; set; }
    public DetectedGrid? Loot { get; set; }
    public DetectedGrid? Vehicle { get; set; }
}

internal sealed class DetectedGrid
{
    public DetectedGrid(string role, UiNode window, UiNode grid)
    {
        Role = role;
        Window = window;
        Grid = grid;
    }

    public string Role { get; }
    public UiNode Window { get; }
    public UiNode Grid { get; }
    public int VisibleSlots => Grid.VisibleSlots;
}
