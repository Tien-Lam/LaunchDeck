using System.Diagnostics;
using LaunchDeck.Shared;

namespace LaunchDeck.Tests;

/// <summary>Responsive columns, first-fit placement and drop positions.</summary>
public class GridLayoutTests
{
    private static LaunchItemConfig Tile(string id, int columnSpan = 1, int rowSpan = 1) =>
        new() { Id = id, Name = id, ColumnSpan = columnSpan, RowSpan = rowSpan };

    /// <summary>Draws the grid as rows of item IDs, with '.' for free cells. Fails on overlap or an out-of-bounds tile.</summary>
    private static string[] Draw(PageLayout page)
    {
        var rows = Enumerable.Range(0, page.Rows).Select(_ => new string('.', page.Grid.Columns).ToCharArray()).ToArray();
        foreach (var tile in page.Placements)
        {
            for (var r = tile.Row; r < tile.Row + tile.RowSpan; r++)
            {
                for (var c = tile.Column; c < tile.Column + tile.ColumnSpan; c++)
                {
                    Assert.Equal('.', rows[r][c]);
                    rows[r][c] = tile.ItemId[0];
                }
            }
        }
        return rows.Select(r => new string(r)).ToArray();
    }

    // Prevents: an off-by-one gap or forgotten padding changing the column count at a real window size.
    [Theory]
    [InlineData(4, 300, 3, 22, 300)]
    [InlineData(4, 400, 4, 28, 400)]
    [InlineData(4, 600, 4, 128, 600)]
    [InlineData(8, 600, 6, 40, 600)]
    [InlineData(4, 360, 4, 8, 360)]
    [InlineData(4, 359, 3, 51.5, 359)]
    public void Measure_FitsAndCentersColumns(int maxColumns, double width, int columns, double offsetX, double contentWidth)
    {
        var grid = GridLayout.Measure(new LayoutConfig { MaxColumns = maxColumns }, width);

        Assert.Equal((columns, offsetX, contentWidth), (grid.Columns, grid.OffsetX, grid.ContentWidth));
    }

    // Prevents: a crash or a one-column grid before the first layout pass, or in a very narrow or unbounded host.
    [Theory]
    [InlineData(100, 2, 184)]
    [InlineData(0, 2, 184)]
    [InlineData(-5, 2, 184)]
    [InlineData(double.NaN, 2, 184)]
    [InlineData(double.PositiveInfinity, 4, 360)]
    public void Measure_UnusableWidth_KeepsAUsableGrid(double width, int columns, double contentWidth)
    {
        var grid = GridLayout.Measure(new LayoutConfig(), width);

        Assert.Equal((columns, 8.0, contentWidth), (grid.Columns, grid.OffsetX, grid.ContentWidth));
    }

    // Prevents: config limits drifting so that the largest settings no longer fit the smallest widget.
    [Fact]
    public void Measure_LargestSettings_FitTwoColumnsInNarrowestWidget()
    {
        var layout = new LayoutConfig
        {
            MaxColumns = ConfigLimits.MaxColumns,
            CellSize = ConfigLimits.MaxCellSize,
            Gap = ConfigLimits.MaxGap,
            Padding = ConfigLimits.MaxPadding
        };

        var grid = GridLayout.Measure(layout, 300);

        Assert.Equal((2, 300.0), (grid.Columns, grid.ContentWidth));
    }

    // Prevents: a bad setting reaching the grid math, where a zero cell and gap would divide by zero.
    [Fact]
    public void Measure_OutOfRangeSetting_NamesTheSetting()
    {
        var ex = Assert.Throws<ConfigValidationException>(
            () => GridLayout.Measure(new LayoutConfig { CellSize = 0, Gap = 0 }, 400));

        Assert.Contains("layout.cellSize", Assert.Single(ex.Errors));
    }

    // Prevents: an empty page having no height, or a negative one from the missing last gap.
    [Fact]
    public void Arrange_NoItems_IsOnlyPadding()
    {
        var page = GridLayout.Arrange(Array.Empty<LaunchItemConfig>(), new LayoutConfig(), 400);

        Assert.Empty(page.Placements);
        Assert.Equal((0, 16.0), (page.Rows, page.ContentHeight));
        Assert.Equal(0, page.GetInsertionIndex(200, 200));
    }

    // Prevents: tiles drawn at the wrong pixel, or a multi-cell tile that leaves out its inner gaps.
    [Fact]
    public void Arrange_ReturnsPixelBounds()
    {
        var page = GridLayout.Arrange(new[] { Tile("a"), Tile("b", 2, 2) }, new LayoutConfig(), 400);

        var a = page.Placements[0];
        var b = page.Placements[1];
        Assert.Equal((28.0, 8.0, 80.0, 80.0), (a.X, a.Y, a.Width, a.Height));
        Assert.Equal((116.0, 8.0, 168.0, 168.0), (b.X, b.Y, b.Width, b.Height));
        Assert.Equal((2, 184.0), (page.Rows, page.ContentHeight));
    }

    // Prevents: v1 users seeing their tiles rearranged after the upgrade.
    [Fact]
    public void Arrange_SingleCellTiles_KeepReadingOrder()
    {
        var page = GridLayout.Arrange("abcdef".Select(c => Tile(c.ToString())).ToList(), new LayoutConfig(), 400);

        Assert.Equal(new[] { "abcd", "ef.." }, Draw(page));
    }

    // Prevents: holes left unfilled, or filled in a different order than specified.
    [Fact]
    public void Arrange_LaterSmallTilesFillEarlierHoles()
    {
        var items = new[] { Tile("a"), Tile("b", 2, 2), Tile("c", 2), Tile("d"), Tile("e"), Tile("f") };

        Assert.Equal(new[] { "abbd", "ebbf", "cc.." }, Draw(GridLayout.Arrange(items, new LayoutConfig(), 400)));
    }

    // Prevents: a tall tile being placed over a tile that only blocks its lower rows.
    [Fact]
    public void Arrange_TallTile_NeedsEveryRowFree()
    {
        var items = new[] { Tile("a", 3), Tile("b", 4), Tile("c", 1, 2), Tile("d") };

        Assert.Equal(new[] { "aaad", "bbbb", "c...", "c..." }, Draw(GridLayout.Arrange(items, new LayoutConfig(), 400)));
    }

    // Prevents: a wide tile hanging or overflowing in a narrow window, or losing its saved width there.
    [Fact]
    public void Arrange_NarrowWindow_NarrowsWideTileAndKeepsStoredSpan()
    {
        var wide = Tile("a", 4);
        var items = new[] { wide, Tile("b") };

        Assert.Equal(new[] { "aaa", "b.." }, Draw(GridLayout.Arrange(items, new LayoutConfig(), 300)));
        Assert.Equal(4, wide.ColumnSpan);
        Assert.Equal(new[] { "aaaa", "b..." }, Draw(GridLayout.Arrange(items, new LayoutConfig(), 400)));
    }

    // Prevents: an unsupported span being silently clamped, or looping forever looking for space.
    [Theory]
    [InlineData(0, 1, "columnSpan")]
    [InlineData(5, 1, "columnSpan")]
    [InlineData(1, 0, "rowSpan")]
    [InlineData(1, 5, "rowSpan")]
    public void Arrange_UnsupportedSpan_NamesTheItem(int columnSpan, int rowSpan, string field)
    {
        var items = new[] { Tile("good"), Tile("bad", columnSpan, rowSpan) };

        var ex = Assert.Throws<ConfigValidationException>(() => GridLayout.Arrange(items, new LayoutConfig(), 300));

        Assert.StartsWith($"Item 2 (\"bad\"): {field} must be", Assert.Single(ex.Errors));
    }

    // Prevents: any mix of spans overlapping, leaving the grid, losing or reordering an item, or
    // skipping an earlier space. The expected cells come from a separate brute-force search.
    [Fact]
    public void Arrange_RandomLayouts_MatchBruteForceFirstFit()
    {
        var random = new Random(7);
        for (var run = 0; run < 500; run++)
        {
            var layout = new LayoutConfig { MaxColumns = random.Next(ConfigLimits.MinColumns, ConfigLimits.MaxColumns + 1) };
            var items = Enumerable.Range(0, random.Next(1, 40))
                .Select(i => Tile($"{i}", random.Next(1, layout.MaxColumns + 1), random.Next(1, ConfigLimits.MaxRowSpan + 1)))
                .ToList();

            var page = GridLayout.Arrange(items, layout, random.Next(200, 800));

            var used = new HashSet<(int Column, int Row)>();
            var expected = new List<(string, int, int, int, int)>();
            foreach (var item in items)
            {
                var width = Math.Min(item.ColumnSpan, page.Grid.Columns);
                List<(int, int)> cells;
                var position = 0;
                while (true)
                {
                    var column = position % page.Grid.Columns;
                    var row = position / page.Grid.Columns;
                    cells = (from r in Enumerable.Range(row, item.RowSpan)
                             from c in Enumerable.Range(column, width)
                             select (c, r)).ToList();
                    if (column + width <= page.Grid.Columns && !cells.Any(used.Contains))
                    {
                        expected.Add((item.Id, column, row, width, item.RowSpan));
                        break;
                    }
                    position++;
                }
                used.UnionWith(cells);
            }

            Assert.Equal(expected, page.Placements.Select(t => (t.ItemId, t.Column, t.Row, t.ColumnSpan, t.RowSpan)));
            Assert.Equal(used.Max(c => c.Row) + 1, page.Rows);
        }
    }

    // Prevents: a drop landing one place off, or in a different row than the pointer.
    // Tiles at 400px: "abbd" / "ebbf" / "cc..", with columns starting at x = 28, 116, 204, 292.
    [Theory]
    [InlineData(30, 20, 0)]    // left half of a
    [InlineData(100, 20, 1)]   // right half of a
    [InlineData(-50, 20, 0)]   // left of the grid
    [InlineData(130, 150, 1)]  // left half of b, on its second row
    [InlineData(270, 150, 2)]  // right half of b
    [InlineData(390, 20, 4)]   // right of d
    [InlineData(300, 120, 5)]  // left half of f, below d
    [InlineData(380, 200, 3)]  // free space after c
    [InlineData(30, -10, 0)]   // above the grid
    [InlineData(30, 91, 0)]    // gap, nearer a's row
    [InlineData(30, 93, 4)]    // gap, nearer e's row
    [InlineData(30, 400, 6)]   // below the last row
    public void GetInsertionIndex_FollowsThePointer(double x, double y, int expected)
    {
        var items = new[] { Tile("a"), Tile("b", 2, 2), Tile("c", 2), Tile("d"), Tile("e"), Tile("f") };

        Assert.Equal(expected, GridLayout.Arrange(items, new LayoutConfig(), 400).GetInsertionIndex(x, y));
    }

    // Prevents: resizing the widget dropping frames. 1,000 mixed tiles must fit one 60 Hz frame, and
    // 50,000 wide tiles, each leaving a hole, catch a search that rescans from the top for every tile.
    [Theory]
    [InlineData(1_000, false, 16)]
    [InlineData(50_000, true, 500)]
    public void Arrange_LargePages_StayInTimeBudget(int count, bool allWide, int budgetMs)
    {
        var items = Enumerable.Range(0, count)
            .Select(i => allWide ? Tile($"{i}", 2) : Tile($"{i}", 1 + i % 2, i % 5 == 1 ? 2 : 1))
            .ToList();

        // The best of several runs ignores JIT compilation and other work on the machine.
        var best = Enumerable.Range(0, 5).Min(_ =>
        {
            var watch = Stopwatch.StartNew();
            GridLayout.Arrange(items, new LayoutConfig(), 300);
            return watch.Elapsed.TotalMilliseconds;
        });

        Assert.True(best < budgetMs, $"{count} tiles took {best:F1} ms; the budget is {budgetMs} ms.");
    }
}
