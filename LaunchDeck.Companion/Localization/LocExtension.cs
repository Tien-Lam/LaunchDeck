using System;
using System.Linq;
using System.Windows.Markup;

namespace LaunchDeck.Companion.Localization;

public sealed class LocExtension : MarkupExtension
{
    public LocExtension(string key)
    {
        Key = key;
    }

    public string Key { get; }

    /// <summary>A keyboard shortcut to show after the text, such as "Ctrl+Left", or another detail such as "2 × 1".</summary>
    public string? Shortcut { get; set; }

    public override object ProvideValue(IServiceProvider serviceProvider) =>
        Shortcut == null ? Strings.Get(Key) : $"{Strings.Get(Key)} ({ShortcutExtension.GetText(Shortcut)})";
}

/// <summary>A keyboard shortcut as the user's keyboard labels it, for example "Strg+←" for "Ctrl+Left" in German.</summary>
public sealed class ShortcutExtension : MarkupExtension
{
    public ShortcutExtension(string keys)
    {
        Keys = keys;
    }

    public string Keys { get; }

    public override object ProvideValue(IServiceProvider serviceProvider) => GetText(Keys);

    internal static string GetText(string keys) => string.Join("+", keys.Split('+').Select(key => key switch
    {
        "Ctrl" => Strings.Get("KeyCtrl"),
        "Delete" => Strings.Get("KeyDelete"),
        "Escape" => Strings.Get("KeyEscape"),
        "Left" => "←",
        "Right" => "→",
        "Up" => "↑",
        "Down" => "↓",
        _ => key
    }));
}
