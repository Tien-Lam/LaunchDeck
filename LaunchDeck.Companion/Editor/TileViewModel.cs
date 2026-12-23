using System;
using System.Linq;
using System.Runtime.CompilerServices;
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
    private readonly Action<string, Action<LaunchItemConfig>, string> _edit;
    private readonly Action<TileViewModel, string> _typePath;
    private readonly Action<string, TileSize> _resize;
    private Snapshot _shown;
    private ImageSource? _icon;
    private bool _isRenaming;
    private string _renameText = "";
    private (string Path, string? Name) _suggestion = ("", null);
    private bool _isDragged;

    internal TileViewModel(LaunchItemConfig item, TilePlacement placement, bool showLabel,
        Action<string, Action<LaunchItemConfig>, string> edit, Action<TileViewModel, string> typePath, Action<string, TileSize> resize)
    {
        Id = item.Id;
        _edit = edit;
        _typePath = typePath;
        _resize = resize;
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
        set
        {
            if (Path != value)
                _typePath(this, value);
        }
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

    public TileSize Size => _shown.Size;

    public bool IsSmall
    {
        get => Size == TileSize.Small;
        set => SetSize(value, TileSize.Small);
    }

    public bool IsWide
    {
        get => Size == TileSize.Wide;
        set => SetSize(value, TileSize.Wide);
    }

    public bool IsLarge
    {
        get => Size == TileSize.Large;
        set => SetSize(value, TileSize.Large);
    }

    /// <summary>Whether the name is being edited on the tile itself.</summary>
    public bool IsRenaming
    {
        get => _isRenaming;
        private set => SetProperty(ref _isRenaming, value);
    }

    public string RenameText
    {
        get => _renameText;
        set => SetProperty(ref _renameText, value);
    }

    /// <summary>A name taken from the path, or null once the path is a different one, for example after an undo.</summary>
    public string? SuggestedName => _suggestion.Path == Path ? _suggestion.Name : null;

    public bool HasSuggestedName => SuggestedName != null && SuggestedName != Name;

    public string UseSuggestedNameText => Strings.Format("UseSuggestedName", SuggestedName ?? "");

    /// <summary>Whether this tile is being dragged. It then marks where the drop would put it.</summary>
    public bool IsDragged
    {
        get => _isDragged;
        internal set => SetProperty(ref _isDragged, value);
    }

    internal TilePlacement Placement => _shown.Placement;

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
    public string AutomationName => string.IsNullOrWhiteSpace(Name)
        ? $"{TypeLabel}, {Size.Text}"
        : $"{Name}, {TypeLabel}, {Size.Text}";

    internal IconRequest IconRequest => new(_shown.Type, _shown.Path, _shown.CustomIcon);

    /// <summary>Shows the item's current state. Does nothing when the tile already shows it.</summary>
    internal void Update(LaunchItemConfig item, TilePlacement placement, bool showLabel)
    {
        var next = new Snapshot(item, placement, showLabel);
        if (_shown.Equals(next)) return;
        _shown = next;
        OnPropertyChanged("");
    }

    internal void SuggestName(string path, string? name)
    {
        _suggestion = (path, name);
        OnPropertyChanged(nameof(SuggestedName));
        OnPropertyChanged(nameof(HasSuggestedName));
        OnPropertyChanged(nameof(UseSuggestedNameText));
    }

    internal void BeginRename()
    {
        RenameText = Name;
        IsRenaming = true;
    }

    /// <summary>Stops renaming and returns the text, or null when no rename was in progress.</summary>
    internal string? EndRename()
    {
        if (!IsRenaming) return null;
        IsRenaming = false;
        return RenameText;
    }

    private void Edit(string current, string value, Action<LaunchItemConfig> change, [CallerMemberName] string field = "")
    {
        if (current != value)
            _edit(Id, change, field);
    }

    // Radio buttons also report which one was turned off.
    private void SetSize(bool chosen, TileSize size)
    {
        if (chosen && Size != size)
            _resize(Id, size);
    }

    private static string? NullIfBlank(string value) => string.IsNullOrWhiteSpace(value) ? null : value;

    private readonly record struct Snapshot(
        LaunchItemType Type, string Name, string Path, string? Args, string? CustomIcon,
        TileSize Size, TilePlacement Placement, bool ShowLabel)
    {
        public Snapshot(LaunchItemConfig item, TilePlacement placement, bool showLabel)
            : this(item.Type, item.Name, item.Path, item.Args, item.Icon,
                new TileSize(item.ColumnSpan, item.RowSpan), placement, showLabel)
        {
        }

        public LaunchItemConfig ToItem() => new() { Type = Type, Name = Name, Path = Path };
    }
}
