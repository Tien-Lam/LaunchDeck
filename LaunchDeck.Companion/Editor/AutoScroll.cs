namespace LaunchDeck.Companion.Editor;

/// <summary>Scrolls a view while something is dragged near its edge.</summary>
internal static class AutoScroll
{
    private const double EdgeSize = 32;
    private const double MaxStep = 16;

    /// <summary>
    /// How far to scroll per tick along one axis. Zero away from the edges, faster closer to them,
    /// and negative towards the start.
    /// </summary>
    public static double GetStep(double position, double viewportLength)
    {
        if (position < 0 || position > viewportLength) return 0;
        // In a very small view, the two edges must not overlap.
        var edge = System.Math.Min(EdgeSize, viewportLength / 3);
        if (position < edge) return -MaxStep * (1 - position / edge);
        var toEnd = viewportLength - position;
        return toEnd < edge ? MaxStep * (1 - toEnd / edge) : 0;
    }
}
