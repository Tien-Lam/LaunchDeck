using System;

namespace LaunchDeck.Shared;

/// <summary>What the widget should show.</summary>
public enum WidgetStatus
{
    /// <summary>Nothing has loaded yet.</summary>
    Loading,
    Ready,
    NoItems,
    InvalidConfig,
    LoadError
}

/// <summary>
/// Everything the widget displays, apart from icons, without any UI types. The widget reports what
/// happened (a load finished, the window was resized, a tile got focus) and draws the result.
/// Launching is not part of it.
/// </summary>
public sealed class WidgetState
{
    private int _loadGeneration;
    private double _viewportWidth;

    public WidgetStatus Status { get; private set; } = WidgetStatus.Loading;

    /// <summary>Details for <see cref="WidgetStatus.InvalidConfig"/> and <see cref="WidgetStatus.LoadError"/>.</summary>
    public string? Error { get; private set; }

    /// <summary>The last config that loaded. Null when the last load failed.</summary>
    public LaunchDeckConfig? Config { get; private set; }

    public LaunchPageConfig? CurrentPage { get; private set; }

    /// <summary>Tile positions for the current page and width, or null when there are no tiles to show.</summary>
    public PageLayout? Layout { get; private set; }

    /// <summary>
    /// The tile that has focus, or gets it when focus returns to the grid. Always on the current
    /// page while <see cref="Status"/> is <see cref="WidgetStatus.Ready"/>. It survives a failed
    /// load, so the next good one can restore it.
    /// </summary>
    public string? FocusedItemId { get; private set; }

    /// <summary>Starts a load and makes every earlier one stale. Pass the result to <see cref="CompleteLoad"/>.</summary>
    public int BeginLoad() => ++_loadGeneration;

    /// <summary>Makes any load in progress stale, for when the widget closes.</summary>
    public void CancelLoads() => _loadGeneration++;

    /// <summary>Whether a load, or icon work that belongs to it, is still wanted.</summary>
    public bool IsCurrent(int loadGeneration) => loadGeneration == _loadGeneration;

    /// <summary>Applies a load result. Returns false and changes nothing if a newer load has started.</summary>
    public bool CompleteLoad(int loadGeneration, ConfigLoadStatus status, LaunchDeckConfig? config, string? error)
    {
        if (!IsCurrent(loadGeneration))
            return false;

        switch (status)
        {
            case ConfigLoadStatus.Success when config != null:
                ShowConfig(config);
                break;
            case ConfigLoadStatus.Success:
            case ConfigLoadStatus.FileNotFound:
                Clear(WidgetStatus.NoItems, null);
                break;
            case ConfigLoadStatus.ParseError:
                Clear(WidgetStatus.InvalidConfig, error);
                break;
            default:
                Clear(WidgetStatus.LoadError, error);
                break;
        }
        return true;
    }

    /// <summary>Replaces the tiles with an error that didn't come from a load.</summary>
    public void Fail(string error) => Clear(WidgetStatus.LoadError, error);

    /// <summary>Recalculates tile positions for a new width. Returns whether they need redrawing.</summary>
    public bool Resize(double viewportWidth)
    {
        if (viewportWidth == _viewportWidth)
            return false;

        _viewportWidth = viewportWidth;
        if (Layout == null)
            return false;

        Arrange();
        return true;
    }

    /// <summary>Records that a tile got focus. Ignores tiles that are no longer on the page.</summary>
    public void SetFocusedItem(string itemId)
    {
        if (Layout != null && Contains(CurrentPage, itemId))
            FocusedItemId = itemId;
    }

    private void ShowConfig(LaunchDeckConfig config)
    {
        Config = config;
        CurrentPage = config.DefaultPage;
        Error = null;

        if (CurrentPage.Items.Count == 0)
        {
            Status = WidgetStatus.NoItems;
            Layout = null;
            return;
        }

        Status = WidgetStatus.Ready;
        if (!Contains(CurrentPage, FocusedItemId))
            FocusedItemId = CurrentPage.Items[0].Id;
        Arrange();
    }

    private void Clear(WidgetStatus status, string? error)
    {
        Status = status;
        Error = error;
        Config = null;
        CurrentPage = null;
        Layout = null;
    }

    private void Arrange() => Layout = GridLayout.Arrange(CurrentPage!.Items, Config!.Layout, _viewportWidth);

    private static bool Contains(LaunchPageConfig? page, string? itemId) =>
        page != null && page.Items.Exists(i => i.Id == itemId);
}
