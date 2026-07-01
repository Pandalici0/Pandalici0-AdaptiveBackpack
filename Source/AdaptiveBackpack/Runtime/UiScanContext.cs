using System;
using System.Collections.Generic;

namespace Paddy.AdaptiveBackpack.Runtime;

internal sealed class UiScanContext
{
    private readonly object root;

    private UiScanContext(object root)
    {
        this.root = root;
    }

    public static UiScanContext FromRoot(object root) => new(root);

    public IEnumerable<UiNode> FindWindows(params string[] names)
    {
        // Placeholder until wired to real XUi classes. The final implementation should walk the
        // final loaded XUi tree rather than reading raw XML files from individual mods.
        _ = root;
        _ = names;
        yield break;
    }

    public IEnumerable<UiNode> FindLikelyItemGrids(UiNode window)
    {
        _ = window;
        yield break;
    }
}
