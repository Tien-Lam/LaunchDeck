using LaunchDeck.Shared;

namespace LaunchDeck.Tests;

/// <summary>Icon and label arrangement for each tile size.</summary>
public class TileMetricsTests
{
    private static TileMetrics Measure(int columnSpan, int rowSpan, int cellSize = 80, int gap = 8, bool showLabel = true)
    {
        var item = new LaunchItemConfig { Id = "a", ColumnSpan = columnSpan, RowSpan = rowSpan };
        var layout = new LayoutConfig { CellSize = cellSize, Gap = gap };
        return TileMetrics.Measure(GridLayout.Arrange(new[] { item }, layout, 600).Placements[0], showLabel);
    }

    // Prevents: existing 1x1 tiles changing appearance, and wide or large tiles using the small arrangement.
    [Theory]
    [InlineData(1, 1, false, 36, 1, 12, 72)]
    [InlineData(2, 1, true, 36, 2, 12, 116)]
    [InlineData(2, 2, false, 75, 2, 14, 160)]
    [InlineData(1, 2, false, 36, 1, 12, 72)]
    public void Measure_DefaultCells(int columnSpan, int rowSpan, bool horizontal, double icon, int lines, double font, double labelWidth)
    {
        var tile = Measure(columnSpan, rowSpan);

        Assert.Equal((horizontal, icon, lines, font, labelWidth),
            (tile.IsHorizontal, tile.IconSize, tile.LabelLines, tile.FontSize, tile.LabelWidth));
    }

    // Prevents: the icon or label being cut off at any allowed cell size, gap and span.
    [Fact]
    public void Measure_ContentFitsEveryAllowedTile()
    {
        foreach (var cellSize in new[] { ConfigLimits.MinCellSize, 64, 80, 100, ConfigLimits.MaxCellSize })
        foreach (var gap in new[] { ConfigLimits.MinGap, ConfigLimits.MaxGap })
        foreach (var showLabel in new[] { true, false })
        for (var columns = 1; columns <= 4; columns++)
        for (var rows = 1; rows <= ConfigLimits.MaxRowSpan; rows++)
        {
            var tile = GridLayout.Arrange(
                new[] { new LaunchItemConfig { Id = "a", ColumnSpan = columns, RowSpan = rows } },
                new LayoutConfig { CellSize = cellSize, Gap = gap }, 600).Placements[0];
            var metrics = TileMetrics.Measure(tile, showLabel);

            var labelHeight = showLabel ? metrics.LabelLines * metrics.LineHeight : 0;
            var height = metrics.IsHorizontal || !showLabel
                ? Math.Max(metrics.IconSize, labelHeight)
                : metrics.IconSize + metrics.Spacing + labelHeight;
            var width = metrics.IsHorizontal
                ? metrics.IconSize + metrics.Spacing + metrics.LabelWidth
                : Math.Max(metrics.IconSize, metrics.LabelWidth);

            Assert.InRange(metrics.IconSize, 16, tile.Width);
            Assert.InRange(metrics.LabelWidth, 40, tile.Width);
            Assert.InRange(height, 0, tile.Height - 2 * TileMetrics.Padding);
            Assert.InRange(width, 0, tile.Width - 2 * TileMetrics.Padding);
        }
    }

    // Prevents: a hidden label still taking space, leaving a small off-center icon.
    [Fact]
    public void Measure_WithoutLabel_EnlargesTheIcon()
    {
        var tile = Measure(2, 1, showLabel: false);

        Assert.Equal((false, false, 48.0), (tile.ShowLabel, tile.IsHorizontal, tile.IconSize));
    }
}
