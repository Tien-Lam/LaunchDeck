using System;
using LaunchDeck.Shared;

namespace LaunchDeck.Companion.Editor;

/// <summary>How many cells a tile covers.</summary>
public sealed record TileSize(int Columns, int Rows)
{
    public static readonly TileSize Small = new(1, 1);
    public static readonly TileSize Wide = new(2, 1);
    public static readonly TileSize Large = new(2, 2);

    /// <summary>The same in every language, for example "2 × 1".</summary>
    public string Text => $"{Columns} × {Rows}";

    /// <summary>
    /// The size whose edges are nearest to where a resize handle was dragged. Limited to the columns on
    /// screen. A tile that is narrowed to fit keeps its stored width unless its width on screen changes.
    /// </summary>
    internal static TileSize Snap(GridMetrics grid, TilePlacement start, TileSize stored, double width, double height)
    {
        var columns = Math.Clamp(CountCells(width), ConfigLimits.MinSpan, grid.Columns);
        var rows = Math.Clamp(CountCells(height), ConfigLimits.MinSpan, ConfigLimits.MaxRowSpan);
        return new TileSize(columns == start.ColumnSpan ? stored.Columns : columns, rows);

        // A tile has one gap fewer than it has cells.
        int CountCells(double length) => (int)Math.Round((length + grid.Gap) / (grid.CellSize + grid.Gap));
    }
}
