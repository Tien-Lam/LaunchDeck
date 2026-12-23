using System;

namespace LaunchDeck.Shared;

/// <summary>
/// How a tile's icon and label are arranged for its size on screen. A tile at least twice as wide
/// as it is tall puts the label beside the icon; any other tile puts it below.
/// </summary>
public sealed class TileMetrics
{
    /// <summary>Space between the tile's edge and its content.</summary>
    public const double Padding = 4;

    // Tiles this size or larger, such as a 2x2 at the default cell size, get larger text.
    private const double LargeTileSize = 140;

    private TileMetrics(double width, double height, bool showLabel)
    {
        var shortSide = Math.Min(width, height);
        var large = shortSide >= LargeTileSize;

        ShowLabel = showLabel;
        IsHorizontal = showLabel && width >= 2 * height;
        FontSize = large ? 14 : 12;
        LineHeight = large ? 20 : 16;
        LabelLines = IsHorizontal || large ? 2 : 1;
        Spacing = IsHorizontal ? 8 : 4;

        // 45% gives the original 36px icon on an 80px tile.
        var iconSize = shortSide * (showLabel ? 0.45 : 0.6);
        if (showLabel && !IsHorizontal)
            iconSize = Math.Min(iconSize, height - 2 * Padding - Spacing - LabelLines * LineHeight);
        IconSize = Math.Floor(iconSize);

        LabelWidth = width - 2 * Padding - (IsHorizontal ? IconSize + Spacing : 0);
    }

    public bool ShowLabel { get; }

    /// <summary>Whether the label is beside the icon instead of below it.</summary>
    public bool IsHorizontal { get; }

    public double IconSize { get; }

    public double FontSize { get; }

    public double LineHeight { get; }

    /// <summary>Most lines the label may use before it is trimmed.</summary>
    public int LabelLines { get; }

    /// <summary>Widest the label may be before it wraps or is trimmed.</summary>
    public double LabelWidth { get; }

    /// <summary>Space between the icon and the label.</summary>
    public double Spacing { get; }

    public static TileMetrics Measure(TilePlacement tile, bool showLabel) => new(tile.Width, tile.Height, showLabel);
}
