using Paddy.AdaptiveBackpack.Runtime;

namespace Paddy.AdaptiveBackpack.Adapters;

internal interface IUiAdapter
{
    string Name { get; }
    bool CanHandle(UiScanContext context);
    UiDetectionResult Scan(UiScanContext context);
}
