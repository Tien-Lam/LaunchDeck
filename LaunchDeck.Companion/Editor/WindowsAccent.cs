using System;
using System.Windows.Media;
using Windows.UI.ViewManagement;

namespace LaunchDeck.Companion.Editor;

/// <summary>The accent color chosen in Windows' settings, in the shade that Windows uses on dark backgrounds.</summary>
public static class WindowsAccent
{
    private static readonly Color Accent = Read();

    public static SolidColorBrush Fill { get; } = Brush(1);

    public static SolidColorBrush FillHover { get; } = Brush(0.9);

    public static SolidColorBrush FillPressed { get; } = Brush(0.8);

    private static Color Read()
    {
        try
        {
            var color = new UISettings().GetColorValue(UIColorType.AccentLight2);
            return Color.FromRgb(color.R, color.G, color.B);
        }
        catch (Exception ex)
        {
            Log.Write($"WindowsAccent: using the default color — {Log.Describe(ex)}");
            return Color.FromRgb(0x60, 0xCD, 0xFF);
        }
    }

    private static SolidColorBrush Brush(double opacity)
    {
        var brush = new SolidColorBrush(Accent) { Opacity = opacity };
        brush.Freeze();
        return brush;
    }
}
