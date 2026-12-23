using System;
using System.Collections.Generic;

namespace LaunchDeck.Shared;

/// <summary>Column count and horizontal geometry for one window width.</summary>
public sealed class GridMetrics
{
    internal GridMetrics(int columns, LayoutConfig layout, double viewportWidth)
    {
        Columns = columns;
        CellSize = layout.CellSize;
        Gap = layout.Gap;
        Padding = layout.Padding;

        var gridWidth = GetLength(columns);
        var minimumWidth = gridWidth + 2.0 * Padding;
        ContentWidth = double.IsInfinity(viewportWidth) ? minimumWidth : Math.Max(viewportWidth, minimumWidth);
        OffsetX = (ContentWidth - gridWidth) / 2;
    }

    /// <summary>Columns shown at this width.</summary>
    public int Columns { get; }

    public int CellSize { get; }

    public int Gap { get; }

    public int Padding { get; }

    /// <summary>Left edge of the first column. Centers the full column count, so tiles don't shift as items are added.</summary>
    public double OffsetX { get; }

    /// <summary>Width the renderer needs. Exceeds the window only when it is too narrow for two columns.</summary>
    public double ContentWidth { get; }

    /// <summary>Distance between the starts of adjacent cells.</summary>
    internal int Pitch => CellSize + Gap;

    /// <summary>Size of a tile covering this many cells, including the gaps inside it.</summary>
    internal int GetLength(int cells) => cells * CellSize + (cells - 1) * Gap;
}

/// <summary>Where one item goes. Positions are device-independent pixels from the content's top left.</summary>
public readonly struct TilePlacement
{
    internal TilePlacement(string itemId, int column, int row, int columnSpan, int rowSpan, GridMetrics grid)
    {
        ItemId = itemId;
        Column = column;
        Row = row;
        ColumnSpan = columnSpan;
        RowSpan = rowSpan;
        X = grid.OffsetX + column * grid.Pitch;
        Y = grid.Padding + row * grid.Pitch;
        Width = grid.GetLength(columnSpan);
        Height = grid.GetLength(rowSpan);
    }

    public string ItemId { get; }

    public int Column { get; }

    public int Row { get; }

    /// <summary>Columns covered on screen. Less than the item's stored span when the window is too narrow for it.</summary>
    public int ColumnSpan { get; }

    public int RowSpan { get; }

    public double X { get; }

    public double Y { get; }

    public double Width { get; }

    public double Height { get; }
}

/// <summary>The arrangement of one page at one window width.</summary>
public sealed class PageLayout
{
    internal PageLayout(GridMetrics grid, int rows, IReadOnlyList<TilePlacement> placements)
    {
        Grid = grid;
        Rows = rows;
        Placements = placements;
        ContentHeight = 2.0 * grid.Padding + (rows == 0 ? 0 : grid.GetLength(rows));
    }

    public GridMetrics Grid { get; }

    public int Rows { get; }

    /// <summary>Full height of the page, for vertical scrolling.</summary>
    public double ContentHeight { get; }

    /// <summary>One placement per item, in item order.</summary>
    public IReadOnlyList<TilePlacement> Placements { get; }

    /// <summary>
    /// The item-list index for something dropped at a point: before or after the nearest tile
    /// in that row, depending on which half is closer. Below the last row is the end of the list.
    /// Pass the result to <see cref="LayoutEditor.PlanMove"/>.
    /// </summary>
    public int GetInsertionIndex(double x, double y)
    {
        // Half of each gap belongs to the row on either side of it.
        var row = Math.Max(0, Math.Floor((y - Grid.Padding + Grid.Gap / 2.0) / Grid.Pitch));
        if (row >= Rows)
            return Placements.Count;

        var nearest = 0;
        var nearestDistance = double.PositiveInfinity;
        for (var i = 0; i < Placements.Count; i++)
        {
            var tile = Placements[i];
            if (row < tile.Row || row >= tile.Row + tile.RowSpan)
                continue;

            var distance = Math.Max(0, Math.Max(tile.X - x, x - (tile.X + tile.Width)));
            if (distance < nearestDistance)
            {
                nearest = i;
                nearestDistance = distance;
            }
        }

        var target = Placements[nearest];
        return x < target.X + target.Width / 2 ? nearest : nearest + 1;
    }
}

/// <summary>
/// Turns an ordered item list into tile positions, for both the widget and the editor.
/// Pure: the same items, settings and width always give the same result, and nothing is modified.
/// </summary>
public static class GridLayout
{
    /// <summary>
    /// Uses as many columns as fit, from two up to maxColumns. A window too narrow for two
    /// columns, or with no width yet, still gets two. An unbounded width gets maxColumns.
    /// </summary>
    /// <exception cref="ConfigValidationException">A layout setting is out of range.</exception>
    public static GridMetrics Measure(LayoutConfig layout, double viewportWidth)
    {
        var errors = new List<string>();
        ConfigValidator.CheckLayout(errors, layout);
        if (errors.Count > 0)
            throw new ConfigValidationException(errors);

        if (!(viewportWidth > 0))
            viewportWidth = 0;

        // The last column has no gap after it, so one gap is added back.
        var fit = Math.Floor((viewportWidth - 2.0 * layout.Padding + layout.Gap) / (layout.CellSize + layout.Gap));
        var columns = (int)Math.Max(ConfigLimits.MinColumns, Math.Min(layout.MaxColumns, fit));
        return new GridMetrics(columns, layout, viewportWidth);
    }

    /// <summary>
    /// First-fit placement. In item order, each item takes the first free space that holds it,
    /// scanning left to right and then down, so a small item can fill a hole left by a larger one
    /// before it. An item wider than the visible columns is narrowed to fit; its stored span is kept.
    /// </summary>
    /// <exception cref="ConfigValidationException">A layout setting or an item's span is out of range.</exception>
    public static PageLayout Arrange(IReadOnlyList<LaunchItemConfig> items, LayoutConfig layout, double viewportWidth)
    {
        var grid = Measure(layout, viewportWidth);

        var errors = new List<string>();
        for (var i = 0; i < items.Count; i++)
        {
            if (!ConfigValidator.IsSupportedSpan(layout, items[i].ColumnSpan, items[i].RowSpan))
                ConfigValidator.CheckSpans(errors, ConfigValidator.Describe("Item", i, items[i].Name), items[i], layout);
        }
        if (errors.Count > 0)
            throw new ConfigValidationException(errors);

        // One bit mask of used columns per row.
        var usedColumns = new List<int>();
        // Space is only ever filled, so a tile can never fit above the last tile of the same size.
        var firstRowToTry = new int[ConfigLimits.MaxColumns + 1, ConfigLimits.MaxRowSpan + 1];
        var placements = new TilePlacement[items.Count];

        for (var i = 0; i < items.Count; i++)
        {
            var columnSpan = Math.Min(items[i].ColumnSpan, grid.Columns);
            var rowSpan = items[i].RowSpan;

            var row = firstRowToTry[columnSpan, rowSpan];
            int column;
            while ((column = FindColumn(usedColumns, row, columnSpan, rowSpan, grid.Columns)) < 0)
                row++;
            firstRowToTry[columnSpan, rowSpan] = row;

            while (usedColumns.Count < row + rowSpan)
                usedColumns.Add(0);
            for (var r = row; r < row + rowSpan; r++)
                usedColumns[r] |= GetMask(column, columnSpan);

            placements[i] = new TilePlacement(items[i].Id, column, row, columnSpan, rowSpan, grid);
        }

        return new PageLayout(grid, usedColumns.Count, placements);
    }

    private static int FindColumn(List<int> usedColumns, int row, int columnSpan, int rowSpan, int columns)
    {
        var used = 0;
        for (var r = row; r < row + rowSpan && r < usedColumns.Count; r++)
            used |= usedColumns[r];

        for (var column = 0; column + columnSpan <= columns; column++)
        {
            if ((used & GetMask(column, columnSpan)) == 0)
                return column;
        }
        return -1;
    }

    private static int GetMask(int column, int columnSpan) => ((1 << columnSpan) - 1) << column;
}
