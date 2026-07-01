using System;

namespace Paddy.AdaptiveBackpack.Paging;

internal sealed class PageState
{
    public PageState(int totalSlots, int visibleSlots)
    {
        TotalSlots = Math.Max(0, totalSlots);
        VisibleSlots = Math.Max(1, visibleSlots);
    }

    public int TotalSlots { get; }
    public int VisibleSlots { get; }
    public int CurrentPage { get; private set; }
    public int PageCount => Math.Max(1, (int)Math.Ceiling(TotalSlots / (double)VisibleSlots));
    public int Offset => CurrentPage * VisibleSlots;

    public int MapVisibleToRealSlot(int visibleSlot) => Offset + visibleSlot;

    public void Next() => CurrentPage = Math.Min(CurrentPage + 1, PageCount - 1);
    public void Previous() => CurrentPage = Math.Max(CurrentPage - 1, 0);
    public void SetPage(int page) => CurrentPage = Math.Max(0, Math.Min(page, PageCount - 1));
}
