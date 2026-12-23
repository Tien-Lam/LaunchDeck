namespace LaunchDeck.Shared;

public enum LayoutEditError
{
    None,
    ItemNotFound,
    PageNotFound,
    IndexOutOfRange,
    UnsupportedSpan,

    /// <summary>The item is no longer where the change expects it, for example when undoing out of order.</summary>
    StaleChange
}

/// <summary>Everything a layout edit can change about an item.</summary>
public readonly struct TileState
{
    internal TileState(string pageId, int index, int columnSpan, int rowSpan)
    {
        PageId = pageId;
        Index = index;
        ColumnSpan = columnSpan;
        RowSpan = rowSpan;
    }

    public string PageId { get; }

    /// <summary>Position in the page's item list.</summary>
    public int Index { get; }

    public int ColumnSpan { get; }

    public int RowSpan { get; }

    internal bool Matches(TileState other) =>
        PageId == other.PageId && Index == other.Index &&
        ColumnSpan == other.ColumnSpan && RowSpan == other.RowSpan;
}

/// <summary>One layout edit. Holds no item data, so undoing it keeps later edits to the item's name, path or icon.</summary>
public sealed class LayoutChange
{
    internal LayoutChange(string itemId, TileState before, TileState after)
    {
        ItemId = itemId;
        Before = before;
        After = after;
    }

    public string ItemId { get; }

    public TileState Before { get; }

    public TileState After { get; }

    /// <summary>True when applying this would change nothing, such as dropping a tile where it was.</summary>
    public bool IsEmpty => Before.Matches(After);

    /// <summary>The change that undoes this one.</summary>
    public LayoutChange Reverse() => new(ItemId, After, Before);
}

/// <summary>A planned change, or the reason there isn't one.</summary>
public sealed class LayoutEditResult
{
    internal LayoutEditResult(LayoutChange change) => Change = change;

    internal LayoutEditResult(LayoutEditError error) => Error = error;

    /// <summary>Null when <see cref="Error"/> is set.</summary>
    public LayoutChange? Change { get; }

    public LayoutEditError Error { get; }
}

/// <summary>
/// Reorders, resizes and moves items between pages. The Plan methods never modify the config.
/// <see cref="Apply"/> performs a change, or its <see cref="LayoutChange.Reverse"/> to undo it.
/// Call <see cref="GridLayout.Arrange"/> afterwards to reflow the page.
/// </summary>
public static class LayoutEditor
{
    /// <param name="insertionIndex">
    /// Index in the target page's current list to insert before, or its count for the end,
    /// as returned by <see cref="PageLayout.GetInsertionIndex"/>.
    /// </param>
    public static LayoutEditResult PlanMove(LaunchDeckConfig config, string itemId, string pageId, int insertionIndex)
    {
        if (!TryFind(config, itemId, out var page, out var before))
            return new LayoutEditResult(LayoutEditError.ItemNotFound);

        var target = config.Pages.Find(p => p.Id == pageId);
        if (target == null)
            return new LayoutEditResult(LayoutEditError.PageNotFound);
        if (insertionIndex < 0 || insertionIndex > target.Items.Count)
            return new LayoutEditResult(LayoutEditError.IndexOutOfRange);

        // Taking the item out shifts everything after it up by one.
        var index = target == page && insertionIndex > before.Index ? insertionIndex - 1 : insertionIndex;
        return new LayoutEditResult(new LayoutChange(
            itemId, before, new TileState(pageId, index, before.ColumnSpan, before.RowSpan)));
    }

    /// <summary>Accepts any span valid for the config, including one wider than the current window shows.</summary>
    public static LayoutEditResult PlanResize(LaunchDeckConfig config, string itemId, int columnSpan, int rowSpan)
    {
        if (!TryFind(config, itemId, out _, out var before))
            return new LayoutEditResult(LayoutEditError.ItemNotFound);
        if (!ConfigValidator.IsSupportedSpan(config.Layout, columnSpan, rowSpan))
            return new LayoutEditResult(LayoutEditError.UnsupportedSpan);

        return new LayoutEditResult(new LayoutChange(
            itemId, before, new TileState(before.PageId, before.Index, columnSpan, rowSpan)));
    }

    /// <summary>Applies a change. On any error the config is left as it was.</summary>
    public static LayoutEditError Apply(LaunchDeckConfig config, LayoutChange change)
    {
        if (!TryFind(config, change.ItemId, out var page, out var current))
            return LayoutEditError.ItemNotFound;
        if (!current.Matches(change.Before))
            return LayoutEditError.StaleChange;

        // The config may have changed since the change was planned, so check the target again.
        var after = change.After;
        var target = config.Pages.Find(p => p.Id == after.PageId);
        if (target == null)
            return LayoutEditError.PageNotFound;
        var lastIndex = target == page ? target.Items.Count - 1 : target.Items.Count;
        if (after.Index < 0 || after.Index > lastIndex)
            return LayoutEditError.IndexOutOfRange;
        if (!ConfigValidator.IsSupportedSpan(config.Layout, after.ColumnSpan, after.RowSpan))
            return LayoutEditError.UnsupportedSpan;

        var item = page.Items[current.Index];
        page.Items.RemoveAt(current.Index);
        target.Items.Insert(after.Index, item);
        item.ColumnSpan = after.ColumnSpan;
        item.RowSpan = after.RowSpan;
        return LayoutEditError.None;
    }

    private static bool TryFind(LaunchDeckConfig config, string itemId, out LaunchPageConfig page, out TileState state)
    {
        foreach (var candidate in config.Pages)
        {
            var index = candidate.Items.FindIndex(i => i.Id == itemId);
            if (index < 0)
                continue;

            var item = candidate.Items[index];
            page = candidate;
            state = new TileState(candidate.Id, index, item.ColumnSpan, item.RowSpan);
            return true;
        }

        page = null!;
        state = default;
        return false;
    }
}
