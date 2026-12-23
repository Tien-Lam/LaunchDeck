using System;
using System.Collections.Generic;

namespace LaunchDeck.Shared;

/// <summary>What the widget should show.</summary>
public enum WidgetStatus
{
    /// <summary>Nothing has loaded yet.</summary>
    Loading,
    Ready,
    /// <summary>There is no config yet, or its only page is empty.</summary>
    NoItems,
    /// <summary>The current page is empty, but there are other pages to switch to.</summary>
    EmptyPage,
    InvalidConfig,
    LoadError
}

/// <summary>
/// Everything the widget displays, apart from icons, without any UI types. The widget reports what
/// happened (a load finished, a page was picked, the window was resized, a tile got focus) and draws the result.
/// Launching is not part of it.
/// </summary>
public sealed class WidgetState
{
    private int _loadGeneration;
    private double _viewportWidth;
    private string? _pageId;

    // The last focused item on each page and its place in the list, kept while the widget is open.
    private readonly Dictionary<string, (string ItemId, int Index)> _focusedItems = new();

    public WidgetStatus Status { get; private set; } = WidgetStatus.Loading;

    /// <summary>Details for <see cref="WidgetStatus.InvalidConfig"/> and <see cref="WidgetStatus.LoadError"/>.</summary>
    public string? Error { get; private set; }

    /// <summary>The last config that loaded. Null when the last load failed.</summary>
    public LaunchDeckConfig? Config { get; private set; }

    /// <summary>
    /// The default page at first, then whichever page was last picked. Reloads keep it, even after a
    /// failed load. If it is deleted, the default page takes over. A new widget starts at the default.
    /// </summary>
    public LaunchPageConfig? CurrentPage { get; private set; }

    /// <summary>Whether to show page tabs. A single page has none.</summary>
    public bool HasPageTabs => Config != null && Config.Pages.Count > 1;

    /// <summary>
    /// Identifies the set of tiles on screen. It changes whenever they are replaced or the widget
    /// closes, so icon and focus work can check that it still applies.
    /// </summary>
    public int View { get; private set; }

    /// <summary>Tile positions for the current page and width, or null when there are no tiles to show.</summary>
    public PageLayout? Layout { get; private set; }

    /// <summary>
    /// The tile that has focus, or gets it when focus returns to the grid. Remembered separately for
    /// each page. If its item is gone, the item that took its place in the list is used, or the last
    /// one. Null when there are no tiles.
    /// </summary>
    public string? FocusedItemId => Layout == null ? null : _focusedItems[CurrentPage!.Id].ItemId;

    /// <summary>Starts a load and makes every earlier one stale. Pass the result to <see cref="CompleteLoad"/>.</summary>
    public int BeginLoad() => ++_loadGeneration;

    /// <summary>Makes any load, icon or focus work in progress stale, for when the widget closes.</summary>
    public void CancelWork()
    {
        _loadGeneration++;
        View++;
    }

    /// <summary>Applies a load result. Returns false and changes nothing if a newer load has started.</summary>
    public bool CompleteLoad(int loadGeneration, ConfigLoadStatus status, LaunchDeckConfig? config, string? error)
    {
        if (loadGeneration != _loadGeneration)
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

    /// <summary>Switches page. Returns false if it is already shown or doesn't exist.</summary>
    public bool SelectPage(string pageId)
    {
        var page = Config?.Pages.Find(p => p.Id == pageId);
        if (page == null || page == CurrentPage)
            return false;

        ShowPage(page);
        return true;
    }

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
        if (Layout == null)
            return;

        var index = CurrentPage!.Items.FindIndex(i => i.Id == itemId);
        if (index >= 0)
            _focusedItems[CurrentPage.Id] = (itemId, index);
    }

    private void ShowConfig(LaunchDeckConfig config)
    {
        Config = config;
        Error = null;
        ShowPage(config.Pages.Find(p => p.Id == _pageId) ?? config.DefaultPage);
    }

    private void ShowPage(LaunchPageConfig page)
    {
        CurrentPage = page;
        _pageId = page.Id;
        View++;

        if (page.Items.Count == 0)
        {
            Status = HasPageTabs ? WidgetStatus.EmptyPage : WidgetStatus.NoItems;
            Layout = null;
            return;
        }

        Status = WidgetStatus.Ready;
        RestoreFocusedItem(page);
        Arrange();
    }

    private void RestoreFocusedItem(LaunchPageConfig page)
    {
        _focusedItems.TryGetValue(page.Id, out var previous);
        var index = page.Items.FindIndex(i => i.Id == previous.ItemId);
        if (index < 0)
            index = Math.Min(previous.Index, page.Items.Count - 1);
        _focusedItems[page.Id] = (page.Items[index].Id, index);
    }

    private void Clear(WidgetStatus status, string? error)
    {
        Status = status;
        Error = error;
        Config = null;
        CurrentPage = null;
        Layout = null;
        View++;
    }

    private void Arrange() => Layout = GridLayout.Arrange(CurrentPage!.Items, Config!.Layout, _viewportWidth);
}
