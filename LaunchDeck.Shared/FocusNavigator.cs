using System;
using System.Collections.Generic;

namespace LaunchDeck.Shared;

public enum FocusDirection
{
    Left,
    Up,
    Right,
    Down
}

public enum FocusArea
{
    Tile,
    PageTab,
    EditButton
}

/// <summary>Something in the widget that can have focus.</summary>
public readonly struct FocusTarget
{
    private FocusTarget(FocusArea area, string? id)
    {
        Area = area;
        Id = id;
    }

    public static FocusTarget EditButton { get; } = new(FocusArea.EditButton, null);

    public static FocusTarget Tile(string itemId) => new(FocusArea.Tile, itemId);

    public static FocusTarget PageTab(string pageId) => new(FocusArea.PageTab, pageId);

    public FocusArea Area { get; }

    /// <summary>The item or page ID. Null for the edit button.</summary>
    public string? Id { get; }
}

/// <summary>
/// Moves focus with the arrow keys or a controller. The tiles are above a bar that holds the page
/// tabs, when there is more than one page, and then the edit button.
/// </summary>
public static class FocusNavigator
{
    /// <summary>Where focus goes from a target, or null to leave it there.</summary>
    public static FocusTarget? Move(WidgetState state, FocusTarget from, FocusDirection direction)
    {
        if (from.Area == FocusArea.Tile)
            return MoveFromTile(state, from.Id, direction);

        // Up returns to the tile that focus came from.
        if (direction == FocusDirection.Up)
            return state.FocusedItemId == null ? null : FocusTarget.Tile(state.FocusedItemId);

        return direction == FocusDirection.Down ? null : MoveAlongBar(state, from, direction);
    }

    /// <summary>
    /// Where focus should be after the widget is redrawn: the same place if it still exists, or
    /// the closest thing to it. Pass null when nothing had focus.
    /// </summary>
    public static FocusTarget Restore(WidgetState state, FocusTarget? previous)
    {
        if (previous?.Area == FocusArea.EditButton)
            return FocusTarget.EditButton;

        if (previous?.Area != FocusArea.PageTab && state.FocusedItemId != null)
            return FocusTarget.Tile(state.FocusedItemId);

        if (!state.HasPageTabs)
            return state.FocusedItemId == null ? FocusTarget.EditButton : FocusTarget.Tile(state.FocusedItemId);

        var pageExists = previous?.Area == FocusArea.PageTab && state.Config!.Pages.Exists(p => p.Id == previous.Value.Id);
        return FocusTarget.PageTab(pageExists ? previous!.Value.Id! : state.CurrentPage!.Id);
    }

    private static FocusTarget? MoveFromTile(WidgetState state, string? itemId, FocusDirection direction)
    {
        if (state.Layout == null)
            return null;

        var tiles = state.Layout.Placements;
        for (var i = 0; i < tiles.Count; i++)
        {
            if (tiles[i].ItemId != itemId)
                continue;

            var neighbor = FindNeighbor(tiles, i, direction);
            if (neighbor >= 0)
                return FocusTarget.Tile(tiles[neighbor].ItemId);

            if (direction != FocusDirection.Down)
                return null;
            return state.HasPageTabs ? FocusTarget.PageTab(state.CurrentPage!.Id) : FocusTarget.EditButton;
        }
        return null;
    }

    private static FocusTarget? MoveAlongBar(WidgetState state, FocusTarget from, FocusDirection direction)
    {
        if (!state.HasPageTabs)
            return null;

        // The edit button comes after the last tab.
        var pages = state.Config!.Pages;
        var index = from.Area == FocusArea.EditButton ? pages.Count : pages.FindIndex(p => p.Id == from.Id);
        if (index < 0)
            return null;

        index += direction == FocusDirection.Right ? 1 : -1;
        if (index < 0 || index > pages.Count)
            return null;
        return index == pages.Count ? FocusTarget.EditButton : FocusTarget.PageTab(pages[index].Id);
    }

    /// <summary>
    /// The index of the nearest tile that lies wholly in a direction, or -1. Tiles that share a row
    /// (moving sideways) or a column (moving up or down) come first. Up and Down then accept any
    /// tile, so tiles beside a hole stay reachable; Left and Right don't change rows. Among tiles
    /// equally near, the one whose top or left edge lines up best wins. Every move
    /// goes further in its direction, so repeating one can't loop.
    /// </summary>
    internal static int FindNeighbor(IReadOnlyList<TilePlacement> tiles, int from, FocusDirection direction)
    {
        var horizontal = direction is FocusDirection.Left or FocusDirection.Right;
        var forward = direction is FocusDirection.Right or FocusDirection.Down;
        var (start, end, crossStart, crossEnd) = GetCells(tiles[from], horizontal);

        var best = -1;
        var bestScore = (IsDiagonal: int.MaxValue, Distance: int.MaxValue, EdgeOffset: int.MaxValue);
        for (var i = 0; i < tiles.Count; i++)
        {
            var other = GetCells(tiles[i], horizontal);
            var distance = forward ? other.Start - end : start - other.End;
            if (i == from || distance < 0)
                continue;

            var crossGap = Math.Max(0, Math.Max(other.CrossStart - crossEnd + 1, crossStart - other.CrossEnd + 1));
            if (horizontal && crossGap > 0)
                continue;

            // Compare top or left edges, not centers: with centers, some mixes of sizes leave a tile
            // that no other tile leads to.
            var edgeOffset = Math.Abs(other.CrossStart - crossStart);
            var score = (crossGap > 0 ? 1 : 0, distance, crossGap > 0 ? crossGap : edgeOffset);
            if (score.CompareTo(bestScore) < 0)
            {
                best = i;
                bestScore = score;
            }
        }
        return best;
    }

    /// <summary>The scroll offset, closest to the current one, at which the range from start to end is in view.</summary>
    public static double ScrollToShow(double offset, double viewport, double start, double end)
    {
        if (end > offset + viewport)
            offset = end - viewport;

        // Last, so that a range wider than the viewport shows its start.
        return Math.Min(offset, start);
    }

    /// <summary>The cells a tile covers on screen, along and across the direction of movement. Ends are exclusive.</summary>
    private static (int Start, int End, int CrossStart, int CrossEnd) GetCells(TilePlacement tile, bool horizontal) =>
        horizontal
            ? (tile.Column, tile.Column + tile.ColumnSpan, tile.Row, tile.Row + tile.RowSpan)
            : (tile.Row, tile.Row + tile.RowSpan, tile.Column, tile.Column + tile.ColumnSpan);
}
