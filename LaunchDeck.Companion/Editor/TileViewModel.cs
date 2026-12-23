using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using LaunchDeck.Companion.Localization;
using LaunchDeck.Shared;

namespace LaunchDeck.Companion.Editor;

/// <summary>
/// One tile in the preview, and the inspector's fields while it is selected. Edits go to the
/// tile they were typed for by ID, so changing the selection can't redirect them.
/// </summary>
public sealed class TileViewModel : ObservableObject
{
    private readonly Action<string, Action<LaunchItemConfig>> _edit;
    private Snapshot _shown;
    private ImageSource? _icon;

    internal TileViewModel(LaunchItemConfig item, TilePlacement placement, bool showLabel,
        Action<string, Action<LaunchItemConfig>> edit)
    {
        Id = item.Id;
        _edit = edit;
        _shown = new Snapshot(item, placement, showLabel);
    }

    public string Id { get; }

    public LaunchItemType Type => _shown.Type;

    public string TypeLabel => Strings.TypeLabel(Type);

    public string Name
    {
        get => _shown.Name;
        set => Edit(Name, value, i => i.Name = value);
    }

    public string Path
    {
        get => _shown.Path;
        set => Edit(Path, value, i => i.Path = value);
    }

    public string Args
    {
        get => _shown.Args ?? "";
        set => Edit(Args, value, i => i.Args = NullIfBlank(value));
    }

    public string CustomIcon
    {
        get => _shown.CustomIcon ?? "";
        set => Edit(CustomIcon, value, i => i.Icon = NullIfBlank(value));
    }

    public bool HasArgs => Type == LaunchItemType.Exe;

    public bool CanBrowsePath => Type != LaunchItemType.Url;

    /// <summary>What to fix before this item can launch, one per line. Empty when it is ready.</summary>
    public string Issues => string.Join("\n", EditorModel.GetIssues(_shown.ToItem())
        .Select(issue => Strings.Get("Issue" + issue)));

    public bool HasIssues => EditorModel.GetIssues(_shown.ToItem()).Count > 0;

    public double X => _shown.Placement.X;

    public double Y => _shown.Placement.Y;

    public double Width => _shown.Placement.Width;

    public double Height => _shown.Placement.Height;

    /// <summary>Icon and label sizes, from the same rule as the widget.</summary>
    public TileMetrics Metrics => TileMetrics.Measure(_shown.Placement, _shown.ShowLabel);

    public Orientation ContentOrientation => Metrics.IsHorizontal ? Orientation.Horizontal : Orientation.Vertical;

    public Thickness LabelMargin => Metrics.IsHorizontal
        ? new Thickness(Metrics.Spacing, 0, 0, 0)
        : new Thickness(0, Metrics.Spacing, 0, 0);

    public double LabelMaxHeight => Metrics.LabelLines * Metrics.LineHeight;

    public TextAlignment LabelAlignment => Metrics.IsHorizontal ? TextAlignment.Left : TextAlignment.Center;

    public TextWrapping LabelWrapping => Metrics.LabelLines > 1 ? TextWrapping.Wrap : TextWrapping.NoWrap;

    public ImageSource? Icon
    {
        get => _icon;
        internal set
        {
            if (SetProperty(ref _icon, value))
                OnPropertyChanged(nameof(HasIcon));
        }
    }

    public bool HasIcon => Icon != null;

    public string FallbackText => Type switch
    {
        LaunchItemType.Exe => "EXE",
        LaunchItemType.Url => "URL",
        _ => Strings.Get("AppFallback")
    };

    /// <summary>Read by screen readers, so an unnamed item still has something to say.</summary>
    public string AutomationName => string.IsNullOrWhiteSpace(Name) ? TypeLabel : $"{Name}, {TypeLabel}";

    internal IconRequest IconRequest => new(_shown.Type, _shown.Path, _shown.CustomIcon);

    /// <summary>Shows the item's current state. Does nothing when the tile already shows it.</summary>
    internal void Update(LaunchItemConfig item, TilePlacement placement, bool showLabel)
    {
        var next = new Snapshot(item, placement, showLabel);
        if (_shown.Equals(next)) return;
        _shown = next;
        OnPropertyChanged("");
    }

    private void Edit(string current, string value, Action<LaunchItemConfig> change)
    {
        if (current != value)
            _edit(Id, change);
    }

    private static string? NullIfBlank(string value) => string.IsNullOrWhiteSpace(value) ? null : value;

    private readonly record struct Snapshot(
        LaunchItemType Type, string Name, string Path, string? Args, string? CustomIcon,
        TilePlacement Placement, bool ShowLabel)
    {
        public Snapshot(LaunchItemConfig item, TilePlacement placement, bool showLabel)
            : this(item.Type, item.Name, item.Path, item.Args, item.Icon, placement, showLabel)
        {
        }

        public LaunchItemConfig ToItem() => new() { Type = Type, Name = Name, Path = Path };
    }
}
