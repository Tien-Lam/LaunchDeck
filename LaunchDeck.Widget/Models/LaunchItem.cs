using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using LaunchDeck.Shared;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media.Imaging;

namespace LaunchDeck.Widget.Models;

public class LaunchItem : INotifyPropertyChanged
{
    public LaunchItem(LaunchItemConfig config, TileMetrics metrics)
    {
        Id = config.Id;
        Name = config.Name;
        Type = GetTypeName(config);
        Path = config.Path;
        Args = config.Args;
        CustomIconPath = config.Icon;
        _metrics = metrics;
    }

    /// <summary>Items with the same key have the same icon.</summary>
    public (string Type, string Path, string? CustomIconPath) IconKey => (Type, Path, CustomIconPath);

    public static (string Type, string Path, string? CustomIconPath) GetIconKey(LaunchItemConfig config) =>
        (GetTypeName(config), config.Path, config.Icon);

    private static string GetTypeName(LaunchItemConfig config) => config.Type.ToString().ToLowerInvariant();

    public string Id { get; }
    public string Name { get; }
    public string Type { get; }
    public string Path { get; }
    public string? Args { get; }
    public string? CustomIconPath { get; }

    private BitmapImage? _iconSource;
    public BitmapImage? IconSource
    {
        get => _iconSource;
        set { _iconSource = value; OnPropertyChanged(); }
    }

    private TileMetrics _metrics;

    /// <summary>How the icon and label are arranged. Changes when the tile's size on screen does.</summary>
    public TileMetrics Metrics
    {
        get => _metrics;
        set
        {
            _metrics = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ContentOrientation));
            OnPropertyChanged(nameof(LabelVisibility));
            OnPropertyChanged(nameof(LabelWrapping));
            OnPropertyChanged(nameof(LabelAlignment));
        }
    }

    public Orientation ContentOrientation => Metrics.IsHorizontal ? Orientation.Horizontal : Orientation.Vertical;
    public Visibility LabelVisibility => Metrics.ShowLabel ? Visibility.Visible : Visibility.Collapsed;
    public TextWrapping LabelWrapping => Metrics.LabelLines > 1 ? TextWrapping.Wrap : TextWrapping.NoWrap;
    public TextAlignment LabelAlignment => Metrics.IsHorizontal ? TextAlignment.Left : TextAlignment.Center;

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
