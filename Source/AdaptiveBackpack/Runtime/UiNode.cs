using System;
using System.Collections.Generic;

namespace Paddy.AdaptiveBackpack.Runtime;

internal sealed class UiNode
{
    public UiNode(string name, string controller, int rows, int columns, object native)
    {
        Name = name;
        Controller = controller;
        Rows = rows;
        Columns = columns;
        Native = native;
    }

    public string Name { get; }
    public string Controller { get; }
    public int Rows { get; }
    public int Columns { get; }
    public object Native { get; }
    public int VisibleSlots => Math.Max(0, Rows) * Math.Max(0, Columns);
    public IReadOnlyDictionary<string, string> Attributes { get; set; } = new Dictionary<string, string>();
}
