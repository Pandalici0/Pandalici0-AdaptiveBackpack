using System.Collections.Generic;
using Paddy.AdaptiveBackpack.Runtime;

namespace Paddy.AdaptiveBackpack.Adapters;

internal sealed class AdapterRegistry
{
    private readonly IReadOnlyList<IUiAdapter> adapters;

    public AdapterRegistry(IReadOnlyList<IUiAdapter> adapters)
    {
        this.adapters = adapters;
    }

    public IUiAdapter Resolve(UiScanContext context)
    {
        foreach (var adapter in adapters)
        {
            if (adapter.CanHandle(context))
            {
                return adapter;
            }
        }

        return new AutoDetectAdapter();
    }
}
