using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading.Tasks;
using Windows.ApplicationModel;
using Windows.Foundation;
using Windows.System;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Automation;
using Windows.UI.Xaml.Automation.Peers;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Controls.Primitives;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Imaging;
using LaunchDeck.Shared;
using LaunchDeck.Widget.Models;
using LaunchDeck.Widget.Services;
using Microsoft.Gaming.XboxGameBar;

namespace LaunchDeck.Widget;

public sealed partial class LaunchDeckWidget : Page
{
    private bool _eventsSubscribed;
    private bool _released;
    private bool _hidden;
    private bool _minimizedAfterLaunch;
    private ToolTip? _lastToolTip;
    private XboxGameBarWidget? _subscribedWidget;
    private readonly object _ensureCompanionLock = new();
    private Task? _ensureCompanionTask;
    private int _launchGeneration;
    private bool _initialFocusRequested;
    private bool _waitingToLaunch;
    private string? _failedItemId;
    private bool _openingEditor;
    private const int FocusAfterCompanionLaunchDelayMs = 350;
    private const int WebIconsAtOnce = 4;
    // Longer than the companion normally takes to start. After this, the user is told that it isn't running.
    private static readonly TimeSpan CompanionTimeout = TimeSpan.FromSeconds(8);
    // Shown at once when the tiles are replaced, so that they don't go blank until the icons have loaded again.
    private readonly Dictionary<(string Type, string Path, string? CustomIconPath), BitmapImage> _icons = new();
    private readonly WidgetState _state = new();
    private readonly Dictionary<string, Button> _tiles = new();
    private readonly Dictionary<string, ToggleButton> _pageTabs = new();

    public LaunchDeckWidget()
    {
        this.InitializeComponent();
        ApplyLocalizedText();
        this.Loaded += OnLoaded;
        this.Unloaded += OnUnloaded;
    }

    private void ApplyLocalizedText()
    {
        LoadingState.Text = Localization.Get("LoadingText");
        SetToolTip(EditButton, Localization.Get("EditConfigurationToolTip"));
        AutomationProperties.SetName(EditButton, Localization.Get("EditConfigurationToolTip"));
        AutomationProperties.SetName(IconProgress, Localization.Get("LoadingText"));
    }

    public async void ReloadAsync()
    {
        try
        {
            // Re-establish companion connection and reload config
            // Called on widget re-activation (close then re-add from Game Bar)
            await EnsureCompanionAsync();
            await LoadConfigAsync(requestInitialFocus: true);
        }
        catch (Exception ex)
        {
            LogWidgetException("ReloadAsync", ex);
        }
    }

    private async Task EnsureCompanionAsync()
    {
        if (App.CompanionConnection != null)
            return;

        Task task;
        lock (_ensureCompanionLock)
        {
            if (_ensureCompanionTask == null || _ensureCompanionTask.IsCompleted)
                _ensureCompanionTask = EnsureCompanionCoreAsync();
            task = _ensureCompanionTask;
        }

        await task;
    }

    private async Task EnsureCompanionCoreAsync()
    {
        for (int attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                await FullTrustProcessLauncher.LaunchFullTrustProcessForCurrentAppAsync();
            }
            catch (Exception)
            {
                // Companion may already be running
            }

            for (int i = 0; i < 100 && App.CompanionConnection == null; i++)
                await Task.Delay(100);

            if (App.CompanionConnection != null) break;

            await Task.Delay(1000);
        }
    }

    private void OnLoaded(object sender, RoutedEventArgs e) => Start();

    /// <summary>Starts or, after the app was suspended, restarts the work of the widget.</summary>
    internal async void Start()
    {
        _released = false;
        // Before the first load, which can take a while, so that hiding the widget closes a tooltip.
        SubscribeVisibleChanged();

        try
        {
            // After the app was suspended, Game Bar may already be open. Not after the load, because
            // a launch during it minimizes the widget on purpose.
            if (_subscribedWidget != null)
                await RestoreAfterLaunchAsync(_subscribedWidget);

            await EnsureCompanionAsync();
            // Suspended or closed while the companion started.
            if (_released)
                return;

            // Before the load, whose icons can take a while. A save or a new connection during it must not be missed.
            SubscribeLifecycleEvents();
            await LoadConfigAsync(requestInitialFocus: true);
        }
        catch (Exception ex)
        {
            LogWidgetException("Start", ex);
            _state.Fail(ex.Message);
            Render();
        }
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        ReleaseForWidgetLifecycle();
    }

    internal void ReleaseForWidgetLifecycle()
    {
        _released = true;
        // Showing the widget again is not reported after this.
        _hidden = false;
        // A launch that waits for the companion must not go ahead when the widget is back, maybe hours later.
        _launchGeneration++;
        _state.CancelWork();
        UnsubscribeLifecycleEvents();
    }

    private void SubscribeVisibleChanged()
    {
        if (_subscribedWidget != null || App.Widget == null)
            return;

        try
        {
            _subscribedWidget = App.Widget;
            App.Widget.VisibleChanged += OnWidgetVisibleChanged;
            App.Widget.GameBarDisplayModeChanged += OnGameBarDisplayModeChanged;
            App.Widget.WindowStateChanged += OnWidgetWindowStateChanged;
        }
        catch (Exception ex)
        {
            LogWidgetException("SubscribeVisibleChanged", ex);
        }
    }

    private void SubscribeLifecycleEvents()
    {
        if (_eventsSubscribed)
            return;

        _eventsSubscribed = true;
        CompanionClient.ConfigUpdated += OnConfigUpdated;
        CompanionClient.CompanionConnected += OnCompanionConnected;

        var widget = _subscribedWidget;
        if (widget == null)
            return;

        // Honor Game Bar opacity setting for compact/pinned mode
        try
        {
            ApplyRequestedOpacity(widget.RequestedOpacity);
            widget.RequestedOpacityChanged += OnWidgetRequestedOpacityChanged;
        }
        catch (Exception ex)
        {
            // RequestedOpacity may not be available in all Game Bar versions.
            LogWidgetException("SubscribeLifecycleEvents opacity", ex);
        }
    }

    private void UnsubscribeLifecycleEvents()
    {
        _eventsSubscribed = false;
        CompanionClient.ConfigUpdated -= OnConfigUpdated;
        CompanionClient.CompanionConnected -= OnCompanionConnected;

        var widget = _subscribedWidget;
        _subscribedWidget = null;
        if (widget == null)
            return;

        try { widget.VisibleChanged -= OnWidgetVisibleChanged; }
        catch (Exception ex) { LogWidgetException("Unsubscribe VisibleChanged", ex); }

        try { widget.GameBarDisplayModeChanged -= OnGameBarDisplayModeChanged; }
        catch (Exception ex) { LogWidgetException("Unsubscribe GameBarDisplayModeChanged", ex); }

        try { widget.WindowStateChanged -= OnWidgetWindowStateChanged; }
        catch (Exception ex) { LogWidgetException("Unsubscribe WindowStateChanged", ex); }

        try { widget.RequestedOpacityChanged -= OnWidgetRequestedOpacityChanged; }
        catch (Exception ex) { LogWidgetException("Unsubscribe RequestedOpacityChanged", ex); }
    }

    private async void OnConfigUpdated()
    {
        await RunOnWidgetDispatcherAsync("ConfigUpdated", () =>
        {
            // The user may just have corrected what the message is about.
            ShowMessage(null);
            return LoadConfigAsync();
        });
    }

    private async void OnCompanionConnected()
    {
        await RunOnWidgetDispatcherAsync("CompanionConnected", () => LoadConfigAsync());
    }

    private async void OnWidgetVisibleChanged(XboxGameBarWidget sender, object args)
    {
        bool visible;
        try
        {
            if (_released)
                return;

            visible = sender.Visible;
        }
        catch (Exception ex)
        {
            LogWidgetException("VisibleChanged state", ex);
            return;
        }

        await RunOnWidgetDispatcherAsync("VisibleChanged", () =>
        {
            _hidden = !visible;
            if (_hidden)
            {
                CloseToolTip();
                ShowMessage(null);
            }

            // Until the other events are subscribed, the companion is still starting. The first load follows.
            return visible && _eventsSubscribed ? LoadConfigAsync() : Task.CompletedTask;
        });
    }

    // Launching minimizes the widget so that Game Bar closes. Show it again the next time Game Bar opens.
    private async void OnGameBarDisplayModeChanged(XboxGameBarWidget sender, object args)
    {
        await RunOnWidgetDispatcherAsync("GameBarDisplayModeChanged", () => RestoreAfterLaunchAsync(sender));
    }

    private async Task RestoreAfterLaunchAsync(XboxGameBarWidget widget)
    {
        if (!_minimizedAfterLaunch)
            return;

        try
        {
            var mode = widget.GameBarDisplayMode;
            CompanionClient.RemoteLog($"widget-restore: mode={mode} state={widget.WindowState}");
            if (mode != XboxGameBarDisplayMode.Foreground)
                return;

            _minimizedAfterLaunch = false;
            if (widget.WindowState == XboxGameBarWidgetWindowState.Minimized)
                await widget.RestoreAsync();
        }
        catch (Exception ex)
        {
            // The user can still show the widget, and it must load either way.
            LogWidgetException("RestoreAfterLaunch", ex);
        }
    }

    // If the user shows the widget first and minimizes it again, it must stay minimized.
    private async void OnWidgetWindowStateChanged(XboxGameBarWidget sender, object args)
    {
        await RunOnWidgetDispatcherAsync("WindowStateChanged", () =>
        {
            if (sender.WindowState == XboxGameBarWidgetWindowState.Restored)
                _minimizedAfterLaunch = false;
            return Task.CompletedTask;
        });
    }

    private void SetToolTip(DependencyObject owner, string text)
    {
        var toolTip = new ToolTip { Content = text };
        toolTip.Opened += OnToolTipOpened;
        ToolTipService.SetToolTip(owner, toolTip);
    }

    private void OnToolTipOpened(object sender, RoutedEventArgs e)
    {
        _lastToolTip = (ToolTip)sender;
        // Its delay can end just after the widget was hidden.
        if (_hidden)
            CloseToolTip();
    }

    // A tooltip has its own window, which Game Bar leaves on the desktop when it hides the widget.
    private void CloseToolTip()
    {
        if (_lastToolTip == null)
            return;

        _lastToolTip.IsOpen = false;
        // The tooltip closes its popup after a fade, which may not run while the widget is hidden.
        if (_lastToolTip.Parent is Popup popup)
            popup.IsOpen = false;
        _lastToolTip = null;
    }

    private async void OnWidgetRequestedOpacityChanged(XboxGameBarWidget sender, object args)
    {
        double requestedOpacity;
        try
        {
            if (_released)
                return;

            requestedOpacity = sender.RequestedOpacity;
        }
        catch (Exception ex)
        {
            LogWidgetException("RequestedOpacityChanged state", ex);
            return;
        }

        await RunOnWidgetDispatcherAsync("RequestedOpacityChanged", () =>
        {
            ApplyRequestedOpacity(requestedOpacity);
            return Task.CompletedTask;
        });
    }

    private async Task RunOnWidgetDispatcherAsync(string source, Func<Task> action)
    {
        if (_released)
            return;

        try
        {
            await Dispatcher.RunAsync(Windows.UI.Core.CoreDispatcherPriority.Normal, async () =>
            {
                try
                {
                    if (!_released)
                        await action();
                }
                catch (Exception ex)
                {
                    LogWidgetException(source, ex);
                }
            });
        }
        catch (Exception ex)
        {
            LogWidgetException($"{source} dispatcher", ex);
        }
    }

    private async Task LoadConfigAsync(bool requestInitialFocus = false)
    {
        // Kept until a load completes, because another one can replace this one.
        _initialFocusRequested |= requestInitialFocus;
        var loadGeneration = _state.BeginLoad();
        ConfigLoadStatus status;
        LaunchDeckConfig? config = null;
        string? error;
        try
        {
            (status, config, _, error) = await CompanionClient.LoadConfigAsync();
        }
        catch (Exception ex)
        {
            status = ConfigLoadStatus.LoadError;
            error = ex.Message;
        }

        // Redrawing drops focus from tiles and tabs, so note where it was. On activation the platform
        // may have focused the edit button by itself, so start from the tiles instead.
        var previousFocus = _initialFocusRequested ? null : GetFocusedTarget();
        if (!_state.CompleteLoad(loadGeneration, status, config, error))
            return;

        requestInitialFocus = _initialFocusRequested;
        _initialFocusRequested = false;
        ForgetUnusedIcons();
        Render();
        // Not cleared, because connecting also reloads, just when a launch that waited for it can fail.
        ShowFailedTile();
        LogLayout("load");
        var view = _state.View;
        if (requestInitialFocus || previousFocus != null)
            await RequestFocusAsync(FocusNavigator.Restore(_state, previousFocus), view);
        await LoadIconsAsync(view, refresh: true);
    }

    /// <summary>Shows the current state, with new tabs and tiles. Does no file or IPC work; icons are loaded afterwards.</summary>
    private void Render()
    {
        CreatePageTabs();
        RenderPage();
    }

    private void RenderPage()
    {
        TileCanvas.Children.Clear();
        _tiles.Clear();
        IconProgress.IsActive = false;
        foreach (var tab in _pageTabs)
            tab.Value.IsChecked = tab.Key == _state.CurrentPage?.Id;

        var ready = _state.Status == WidgetStatus.Ready;
        TileScroller.Visibility = ready ? Visibility.Visible : Visibility.Collapsed;
        LoadingState.Visibility = _state.Status == WidgetStatus.Loading ? Visibility.Visible : Visibility.Collapsed;
        EmptyStateScroller.Visibility = ready || _state.Status == WidgetStatus.Loading ? Visibility.Collapsed : Visibility.Visible;

        switch (_state.Status)
        {
            case WidgetStatus.Ready:
                CreateTiles();
                PositionTiles();
                break;
            case WidgetStatus.NoItems:
                SetEmptyText(Localization.Get("EmptyNoAppsTitle"), Localization.Get("EmptyNoAppsMessage"));
                break;
            case WidgetStatus.EmptyPage:
                SetEmptyText(Localization.Get("EmptyPageTitle"), Localization.Get("EmptyNoAppsMessage"));
                break;
            case WidgetStatus.InvalidConfig:
                SetEmptyText(Localization.Get("EmptyInvalidConfigTitle"),
                    Localization.Format("EmptyInvalidConfigMessage", _state.Error ?? ""));
                break;
            case WidgetStatus.LoadError:
                SetEmptyText(Localization.Get("EmptyLoadErrorTitle"), _state.Error ?? "");
                break;
        }
    }

    private void CreatePageTabs()
    {
        PageTabs.Children.Clear();
        _pageTabs.Clear();
        PageTabsScroller.Visibility = _state.HasPageTabs ? Visibility.Visible : Visibility.Collapsed;
        if (!_state.HasPageTabs)
            return;

        foreach (var page in _state.Config!.Pages)
        {
            var tab = new ToggleButton
            {
                Style = (Style)Resources["PageTabStyle"],
                Content = page.Name,
                Tag = page.Id
            };
            // Long names are trimmed on the tab.
            AutomationProperties.SetName(tab, page.Name);
            SetToolTip(tab, page.Name);
            tab.Click += OnPageTabClick;
            tab.Loaded += OnPageTabLoaded;
            tab.GotFocus += OnPageTabGotFocus;
            _pageTabs.Add(page.Id, tab);
            PageTabs.Children.Add(tab);
        }
    }

    private void OnPageTabLoaded(object sender, RoutedEventArgs e)
    {
        // A tab that already has focus again after a reload stays in view instead.
        var tab = (ToggleButton)sender;
        if (tab.IsChecked == true && GetFocusedTarget()?.Area != FocusArea.PageTab)
            ShowPageTab(tab);
    }

    private void OnPageTabGotFocus(object sender, RoutedEventArgs e)
    {
        // Pressing a tab with the mouse or a finger must not move it away. A tab that a reload has
        // already replaced is unfocused, because focus events arrive late.
        var tab = (ToggleButton)sender;
        if (tab.FocusState is FocusState.Keyboard or FocusState.Programmatic)
            ShowPageTab(tab);
    }

    // The scrolling that XAML does on focus can stop before the end of a tab.
    private void ShowPageTab(ToggleButton tab)
    {
        // New tabs may not have a size yet.
        PageTabsScroller.UpdateLayout();

        // The padding leaves room for the focus border, which is drawn outside the tab.
        var start = tab.TransformToVisual(PageTabs).TransformPoint(new Point()).X;
        var offset = FocusNavigator.ScrollToShow(
            PageTabsScroller.HorizontalOffset,
            PageTabsScroller.ViewportWidth,
            start - PageTabs.Padding.Left,
            start + tab.ActualWidth + PageTabs.Padding.Right);
        PageTabsScroller.ChangeView(offset, null, null);
    }

    private async void OnPageTabClick(object sender, RoutedEventArgs e)
    {
        var tab = (ToggleButton)sender;
        if (!_state.SelectPage((string)tab.Tag))
        {
            // Clicking the current tab turned it off.
            tab.IsChecked = true;
            return;
        }

        // Focus stays on the tab; Up goes to the page's remembered tile.
        ShowMessage(null);
        RenderPage();
        LogLayout("page");
        TileScroller.ChangeView(null, 0, null, true);
        try
        {
            await LoadIconsAsync(_state.View, refresh: false);
        }
        catch (Exception ex)
        {
            LogWidgetException("OnPageTabClick", ex);
        }
    }

    private void SetEmptyText(string title, string message)
    {
        var changed = EmptyStateTitle.Text != title || EmptyStateMessage.Text != message;
        EmptyStateTitle.Text = title;
        EmptyStateMessage.Text = message;
        // Showing the widget reloads it, which must not repeat the same message.
        if (changed)
            Announce(EmptyStateMessage, $"{title}. {message}");
    }

    /// <summary>Shows a problem below the tiles, which stay usable, until the next action. Null hides it.</summary>
    private void ShowMessage(string? message)
    {
        MessageBar.Visibility = message == null ? Visibility.Collapsed : Visibility.Visible;
        MessageText.Text = message ?? "";
        if (message != null)
        {
            Announce(MessageText, message);
            return;
        }

        if (_failedItemId != null && _tiles.TryGetValue(_failedItemId, out var tile))
            VisualStateManager.GoToState(tile, "NoLaunchFeedback", false);
        _failedItemId = null;
    }

    private void ShowFailedTile()
    {
        if (_failedItemId == null || !_tiles.TryGetValue(_failedItemId, out var tile))
            return;

        // A new tile has no states before its template is applied.
        tile.ApplyTemplate();
        VisualStateManager.GoToState(tile, "LaunchFailed", false);
    }

    /// <summary>Has a screen reader read a text that appeared without getting the focus.</summary>
    private static void Announce(TextBlock text, string announcement)
    {
        AutomationProperties.SetName(text, announcement);
        var peer = FrameworkElementAutomationPeer.FromElement(text) ?? FrameworkElementAutomationPeer.CreatePeerForElement(text);
        peer?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    private void CreateTiles()
    {
        // Placements are in item order, which is also the Tab and screen-reader order.
        var items = _state.CurrentPage!.Items;
        for (var i = 0; i < items.Count; i++)
        {
            var item = new LaunchItem(items[i], MeasureTile(_state.Layout!.Placements[i]));
            var tile = new Button
            {
                Style = (Style)Resources["TileStyle"],
                Padding = new Thickness(TileMetrics.Padding),
                Content = item
            };
            AutomationProperties.SetName(tile, item.Name);
            if (!item.Metrics.ShowLabel)
                SetToolTip(tile, item.Name);
            if (_icons.TryGetValue(item.IconKey, out var icon))
                item.IconSource = icon;
            tile.Click += OnTileClick;
            tile.GotFocus += OnTileGotFocus;
            tile.LostFocus += OnTileLostFocus;
            _tiles.Add(item.Id, tile);
            TileCanvas.Children.Add(tile);
        }
    }

    private void PositionTiles()
    {
        var layout = _state.Layout!;
        TileCanvas.Width = layout.Grid.ContentWidth;
        TileCanvas.Height = layout.ContentHeight;

        foreach (var placement in layout.Placements)
        {
            var tile = _tiles[placement.ItemId];
            Canvas.SetLeft(tile, placement.X);
            Canvas.SetTop(tile, placement.Y);
            if (tile.Width == placement.Width && tile.Height == placement.Height)
                continue;

            tile.Width = placement.Width;
            tile.Height = placement.Height;
            GetItem(tile).Metrics = MeasureTile(placement);
        }
    }

    private TileMetrics MeasureTile(TilePlacement placement) =>
        TileMetrics.Measure(placement, _state.Config!.Layout.ShowLabels);

    private static LaunchItem GetItem(Button tile) => (LaunchItem)tile.Content;

    private void OnRootSizeChanged(object sender, SizeChangedEventArgs e)
    {
        // Moves the existing tiles, so icons and focus stay as they are.
        var columns = _state.Layout?.Grid.Columns;
        if (!_state.Resize(e.NewSize.Width))
            return;

        PositionTiles();
        if (_state.Layout!.Grid.Columns != columns)
            LogLayout("resize");
    }

    private async Task RequestFocusAsync(FocusTarget target, int view)
    {
        // Do not let a queued focus request run after a launch has started.
        var launchGeneration = _launchGeneration;
        await Dispatcher.RunAsync(Windows.UI.Core.CoreDispatcherPriority.Low, () =>
        {
            if (view != _state.View || launchGeneration != _launchGeneration || !CanRequestFocus())
                return;

            // Focusing it again would turn a mouse user's focus into a visible keyboard focus.
            var control = GetControl(target);
            if (control != null && FocusManager.GetFocusedElement() != control)
                control.Focus(FocusState.Keyboard);
        });
    }

    private Control? GetControl(FocusTarget target)
    {
        switch (target.Area)
        {
            case FocusArea.Tile:
                return _tiles.TryGetValue(target.Id!, out var tile) ? tile : null;
            case FocusArea.PageTab:
                return _pageTabs.TryGetValue(target.Id!, out var tab) ? tab : null;
            default:
                return EditButton;
        }
    }

    private FocusTarget? GetFocusedTarget()
    {
        switch (FocusManager.GetFocusedElement())
        {
            case Button button when button == EditButton:
                return FocusTarget.EditButton;
            case Button { Content: LaunchItem item }:
                return FocusTarget.Tile(item.Id);
            case ToggleButton { Tag: string pageId }:
                return FocusTarget.PageTab(pageId);
            default:
                return null;
        }
    }

    // Handles directions before the platform's own navigation and scrolling do.
    private void OnPreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        FocusDirection direction;
        switch (e.Key)
        {
            case VirtualKey.Left:
            case VirtualKey.GamepadDPadLeft:
            case VirtualKey.GamepadLeftThumbstickLeft:
                direction = FocusDirection.Left;
                break;
            case VirtualKey.Up:
            case VirtualKey.GamepadDPadUp:
            case VirtualKey.GamepadLeftThumbstickUp:
                direction = FocusDirection.Up;
                break;
            case VirtualKey.Right:
            case VirtualKey.GamepadDPadRight:
            case VirtualKey.GamepadLeftThumbstickRight:
                direction = FocusDirection.Right;
                break;
            case VirtualKey.Down:
            case VirtualKey.GamepadDPadDown:
            case VirtualKey.GamepadLeftThumbstickDown:
                direction = FocusDirection.Down;
                break;
            default:
                return;
        }

        var from = GetFocusedTarget();
        if (from == null)
            return;

        e.Handled = true;
        var to = FocusNavigator.Move(_state, from.Value, direction);
        if (to != null)
            GetControl(to.Value)?.Focus(FocusState.Keyboard);
        else if (EmptyStateScroller.Visibility == Visibility.Visible && direction is FocusDirection.Up or FocusDirection.Down)
            ScrollEmptyState(direction);
    }

    // A long list of errors has nothing to focus, so the arrow keys and the controller scroll it directly.
    private void ScrollEmptyState(FocusDirection direction)
    {
        const double step = 48;
        var offset = EmptyStateScroller.VerticalOffset + (direction == FocusDirection.Up ? -step : step);
        EmptyStateScroller.ChangeView(null, offset, null);
    }

    private void OnTilesGettingFocus(UIElement sender, GettingFocusEventArgs args)
    {
        if (_state.FocusedItemId != null && _tiles.TryGetValue(_state.FocusedItemId, out var tile))
            RedirectTabFocus(args, tile);
    }

    private void OnPageTabsGettingFocus(UIElement sender, GettingFocusEventArgs args)
    {
        if (_state.CurrentPage != null && _pageTabs.TryGetValue(_state.CurrentPage.Id, out var tab))
            RedirectTabFocus(args, tab);
    }

    // Tab goes to the remembered tile or the current page, instead of the first one in the group.
    private static void RedirectTabFocus(GettingFocusEventArgs args, Control target)
    {
        var isTabKey = args.Direction is FocusNavigationDirection.Next or FocusNavigationDirection.Previous;
        if (isTabKey && args.NewFocusedElement != target)
            args.TrySetNewFocusedElement(target);
    }

    private static bool CanRequestFocus()
    {
        var widget = App.Widget;
        if (widget == null)
            return false;

        try
        {
            return widget.Visible && !widget.Pinned;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Loads icons for the tiles on screen, stopping when they are replaced.</summary>
    /// <param name="refresh">Whether to also load icons again that are already shown, because they can have changed.</param>
    private async Task LoadIconsAsync(int view, bool refresh)
    {
        if (view != _state.View)
            return;

        var items = _tiles.Values.Select(GetItem).Where(i => refresh || i.IconSource == null).ToList();
        if (items.Count == 0)
            return;

        // Websites can take seconds to answer, so they must not hold up each other or the icons on this PC.
        var fromWeb = items.ToLookup(i => i.Type == "url" && string.IsNullOrEmpty(i.CustomIconPath));
        var web = new Queue<LaunchItem>(fromWeb[true]);
        var local = new Queue<LaunchItem>(fromWeb[false]);
        IconProgress.IsActive = true;
        try
        {
            var loads = Enumerable.Range(0, WebIconsAtOnce).Select(_ => LoadIconsAsync(web, view)).ToList();
            loads.Add(LoadIconsAsync(local, view));
            await Task.WhenAll(loads);
        }
        finally
        {
            if (view == _state.View)
                IconProgress.IsActive = false;
        }
    }

    private async Task LoadIconsAsync(Queue<LaunchItem> items, int view)
    {
        while (items.Count > 0 && view == _state.View)
        {
            var item = items.Dequeue();
            BitmapImage? icon = null;
            try
            {
                icon = await LoadIconAsync(item);
            }
            catch (Exception ex)
            {
                // A damaged image. The other tiles still need their icons.
                LogWidgetException("LoadIcon", ex);
            }

            if (view != _state.View)
                return;

            if (icon != null)
                _icons[item.IconKey] = icon;
            // One that was loaded before is better than none, for example while the network is down.
            item.IconSource = icon ?? item.IconSource ?? GetDefaultIcon(item);
        }
    }

    private static async Task<BitmapImage?> LoadIconAsync(LaunchItem item)
    {
        byte[]? iconData = null;

        // Custom icon takes priority over type-based extraction
        if (!string.IsNullOrEmpty(item.CustomIconPath))
            iconData = await CompanionClient.LoadCustomIconAsync(item.CustomIconPath!);

        if (iconData == null)
        {
            if (item.Type == "exe")
                iconData = await CompanionClient.ExtractIconAsync(item.Path);
            else if (item.Type == "url")
                iconData = await CompanionClient.FetchFaviconAsync(item.Path);
            else if (item.Type == "store" && ExtractAumidFromPath(item.Path) is { } aumid)
                iconData = await CompanionClient.ExtractStoreIconAsync(aumid);
        }

        if (iconData == null)
            return null;

        var bitmap = new BitmapImage();
        using var stream = new Windows.Storage.Streams.InMemoryRandomAccessStream();
        await stream.WriteAsync(iconData.AsBuffer());
        stream.Seek(0);
        await bitmap.SetSourceAsync(stream);
        return bitmap;
    }

    private void ForgetUnusedIcons()
    {
        // A failed load has no config, but the next one probably shows the same items again.
        if (_state.Config == null)
            return;

        var used = new HashSet<(string, string, string?)>(_state.Config.Pages.SelectMany(p => p.Items).Select(LaunchItem.GetIconKey));
        foreach (var key in _icons.Keys.Where(k => !used.Contains(k)).ToList())
            _icons.Remove(key);
    }

    private void ApplyRequestedOpacity(double requestedOpacity)
    {
        var alpha = WidgetOpacity.ToAlpha(requestedOpacity);
        CompanionClient.RemoteLog($"widget-opacity: requested={requestedOpacity} alpha={alpha}");
        this.Background = new SolidColorBrush(Windows.UI.Color.FromArgb(alpha, 0x20, 0x20, 0x20));
    }

    private static string? ExtractAumidFromPath(string path)
    {
        const string prefix = @"shell:AppsFolder\";
        if (path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            return path.Substring(prefix.Length);
        return null;
    }

    private static BitmapImage GetDefaultIcon(LaunchItem item)
    {
        var assetName = item.Type == "url" ? "DefaultGlobe.png" : "DefaultApp.png";
        return new BitmapImage(new Uri($"ms-appx:///Assets/{assetName}"));
    }

    private async void OnTileClick(object sender, RoutedEventArgs e)
    {
        // Pressed again while the companion is still starting.
        if (_waitingToLaunch)
            return;

        try
        {
            await LaunchAsync((Button)sender);
        }
        catch (Exception ex)
        {
            LogWidgetException("OnTileClick", ex);
        }
    }

    private async Task LaunchAsync(Button tile)
    {
        var item = GetItem(tile);
        // A failed reload clears the config; keep the default then.
        var focusLaunchedApps = _state.Config?.FocusLaunchedApps ?? true;

        var launchGeneration = ++_launchGeneration;
        ShowMessage(null);
        VisualStateManager.GoToState(tile, "NoLaunchFeedback", false);
        var launchId = Guid.NewGuid().ToString("N");
        CompanionClient.RemoteLog($"widget-launch[{launchId}]: click type={item.Type} target={LogText.DescribeTarget(item.Type, item.Path)} argsPresent={!string.IsNullOrWhiteSpace(item.Args)} focusSetting={focusLaunchedApps}");

        // Game Bar closes itself after its own launches, but not after the companion's.
        var launchedByGameBar = LaunchRoute.PrefersGameBar(item.Type, item.Args, focusLaunchedApps)
            && await TryLaunchWithGameBarAsync(item.Path, launchId);
        string? error = null;
        var success = launchedByGameBar;
        if (!launchedByGameBar)
        {
            _waitingToLaunch = true;
            try
            {
                if (!await WaitForCompanionAsync(launchGeneration))
                    return;
            }
            finally
            {
                _waitingToLaunch = false;
            }

            (success, error) = await CompanionClient.LaunchAsync(
                item.Type,
                item.Path,
                item.Args,
                focusLaunchedApps,
                launchId,
                focusDelayMs: focusLaunchedApps ? FocusAfterCompanionLaunchDelayMs : 0);
        }

        // A reload can have replaced the tile.
        if (_tiles.TryGetValue(item.Id, out var current))
            tile = current;
        if (success)
        {
            VisualStateManager.GoToState(tile, "LaunchSucceeded", false);
        }
        else
        {
            _failedItemId = item.Id;
            ShowFailedTile();
            ShowMessage(Localization.Format("LaunchFailed", item.Name, error ?? "").TrimEnd());
            // The message takes some of the tiles' space.
            tile.StartBringIntoView();
        }

        if (success && !launchedByGameBar)
            await TryMinimizeAfterCompanionLaunchAsync(launchId);
    }

    /// <summary>
    /// After the widget was suspended, its tiles are back before the companion is. A press then waits instead of failing.
    /// </summary>
    /// <param name="launchGeneration">From when the user pressed the tile or button.</param>
    /// <returns>
    /// False if the user has closed Game Bar in the meantime, and no longer expects anything to open. True does not
    /// mean that the companion is connected.
    /// </returns>
    private async Task<bool> WaitForCompanionAsync(int launchGeneration)
    {
        if (App.CompanionConnection == null)
        {
            IconProgress.IsActive = true;
            try
            {
                await Task.WhenAny(EnsureCompanionAsync(), Task.Delay(CompanionTimeout));
            }
            finally
            {
                IconProgress.IsActive = false;
            }
        }
        return !_released && !_hidden && launchGeneration == _launchGeneration;
    }

    private static async Task<bool> TryLaunchWithGameBarAsync(string path, string launchId)
    {
        var widget = App.Widget;
        if (widget == null)
            return false;

        try
        {
            var launched = await widget.LaunchUriAsync(new Uri(path));
            CompanionClient.RemoteLog($"widget-launch[{launchId}]: LaunchUriAsync returned {launched}");
            return launched;
        }
        catch (Exception ex)
        {
            CompanionClient.RemoteLog($"widget-launch[{launchId}]: LaunchUriAsync failed {ex.GetType().Name}: {ex.Message}");
            return false;
        }
    }

    private async Task TryMinimizeAfterCompanionLaunchAsync(string launchId)
    {
        var widget = App.Widget;
        if (widget == null)
            return;

        try
        {
            if (!widget.Pinned)
            {
                CompanionClient.RemoteLog($"widget-launch[{launchId}]: minimizing unpinned widget after companion launch");
                _minimizedAfterLaunch = true;
                await widget.MinimizeAsync();
            }
            else
            {
                CompanionClient.RemoteLog($"widget-launch[{launchId}]: widget pinned; leaving visible after companion launch");
            }
        }
        catch (Exception ex)
        {
            _minimizedAfterLaunch = false;
            // Some Game Bar host states reject MinimizeAsync; launching still succeeded.
            CompanionClient.RemoteLog($"widget-launch[{launchId}]: MinimizeAsync failed {ex.GetType().Name}: {ex.Message}");
        }
    }

    private void LogLayout(string reason) =>
        CompanionClient.RemoteLog($"widget-layout: {reason} {WidgetDiagnostics.Describe(_state)}");

    private static void LogWidgetException(string source, Exception ex)
    {
        CompanionClient.RemoteLog($"widget-lifecycle: {source} failed {ex.GetType().Name}: {ex.Message}");
    }

    private void OnTileGotFocus(object sender, RoutedEventArgs e)
    {
        var tile = (Button)sender;
        // Focus events arrive late, so this can be a tile that a reload has already replaced.
        var itemId = GetItem(tile).Id;
        if (_tiles.TryGetValue(itemId, out var current) && current == tile)
            _state.SetFocusedItem(itemId);
        VisualStateManager.GoToState(tile, "TileFocused", true);
    }

    private void OnTileLostFocus(object sender, RoutedEventArgs e) =>
        VisualStateManager.GoToState((Button)sender, "TileUnfocused", true);

    private async void OnEditClick(object sender, RoutedEventArgs e)
    {
        // Not by disabling the button, which would take the focus away from it.
        if (_openingEditor)
            return;

        _openingEditor = true;
        try
        {
            ShowMessage(null);
            if (!await WaitForCompanionAsync(_launchGeneration))
                return;

            if (!await CompanionClient.OpenEditorAsync())
                ShowMessage(Localization.Get(App.CompanionConnection == null ? "ErrorCompanionNotConnected" : "ErrorEditorNotOpened"));
        }
        catch (Exception ex)
        {
            LogWidgetException("OnEditClick", ex);
        }
        finally
        {
            _openingEditor = false;
        }
    }
}
