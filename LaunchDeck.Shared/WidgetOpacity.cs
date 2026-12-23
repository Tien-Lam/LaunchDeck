using System;

namespace LaunchDeck.Shared;

/// <summary>Converts the opacity that Game Bar asks for.</summary>
public static class WidgetOpacity
{
    /// <summary>
    /// The alpha of the widget background, from 0 (transparent) to 255 (opaque).
    /// </summary>
    /// <remarks>
    /// Microsoft documents the value as 0 to 100, but its sample uses it as 0 to 1.
    /// Both work here: values up to 1 are fractions, and higher ones are percentages.
    /// </remarks>
    public static byte ToAlpha(double requestedOpacity)
    {
        var fraction = requestedOpacity > 1 ? requestedOpacity / 100 : requestedOpacity;
        return (byte)Math.Round(255 * Math.Max(0, Math.Min(1, fraction)));
    }
}
