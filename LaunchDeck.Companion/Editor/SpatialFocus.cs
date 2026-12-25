using System;
using System.Collections.Generic;
using System.Windows;

namespace LaunchDeck.Companion.Editor;

/// <summary>Finds the control that lies in a direction, for moving the focus with a controller.</summary>
internal static class SpatialFocus
{
    // Controls can touch or slightly overlap.
    private const double Tolerance = 4;

    /// <summary>
    /// The index of the nearest candidate, or -1. To the left and right it must be in the same row. Up and down it
    /// can be anywhere, so that every part of a window can be reached, but one straight ahead is preferred.
    /// </summary>
    public static int Find(Rect from, IReadOnlyList<Rect> candidates, GamepadButtons direction)
    {
        var (best, bestScore) = (-1, double.MaxValue);
        for (var i = 0; i < candidates.Count; i++)
        {
            var to = candidates[i];
            var isHorizontal = direction is GamepadButtons.Left or GamepadButtons.Right;
            var ahead = direction switch
            {
                GamepadButtons.Left => from.Left - to.Right,
                GamepadButtons.Right => to.Left - from.Right,
                GamepadButtons.Up => from.Top - to.Bottom,
                _ => to.Top - from.Bottom
            };
            if (ahead < -Tolerance) continue;

            var aside = isHorizontal
                ? GetGap(from.Top, from.Bottom, to.Top, to.Bottom)
                : GetGap(from.Left, from.Right, to.Left, to.Right);
            if (isHorizontal && aside >= 0) continue;

            var offset = isHorizontal ? to.Top - from.Top : to.Left - from.Left;
            // The offset only decides between candidates that are equally near.
            var score = Math.Max(0, ahead) + 2 * Math.Max(0, aside) + Math.Abs(offset) / 100;
            if (score < bestScore) (best, bestScore) = (i, score);
        }
        return best;
    }

    /// <summary>The space between two ranges, negative when they overlap.</summary>
    private static double GetGap(double start1, double end1, double start2, double end2) =>
        Math.Max(start1, start2) - Math.Min(end1, end2);
}
