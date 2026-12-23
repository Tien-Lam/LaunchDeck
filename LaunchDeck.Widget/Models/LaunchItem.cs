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
        Type = config.Type.ToString().ToLowerInvariant();
        Path = config.Path;
        Args = config.Args;
        CustomIconPath = config.Icon;
        _metrics = metrics;
    }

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
