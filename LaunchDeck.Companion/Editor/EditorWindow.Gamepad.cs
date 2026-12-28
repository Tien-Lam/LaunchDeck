using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace LaunchDeck.Companion.Editor;

/// <summary>
/// Use with a controller, and room for the on-screen keyboard. WPF knows neither. The controller moves the focus and
/// otherwise presses the keys that do the same, which also works in menus and in Windows' file dialog.
/// </summary>
public partial class EditorWindow
{
    // The least height to leave above the on-screen keyboard: the panel's title and one field.
    private const double MinHeightAboveKeyboard = 120;
    // With less height than this left, the header makes room too.
    private const double MinHeightWithHeader = 320;

    private const ushort UnassignedKey = 0xE8;

    private readonly Gamepad _gamepad = new();
    private readonly GamepadPresses _presses = new();
    private readonly DispatcherTimer _gamepadTimer = new(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(25) };
    private OnScreenKeyboard? _keyboard;
    private Rect _keyboardPlace = Rect.Empty;

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _keyboard = new OnScreenKeyboard(new WindowInteropHelper(this).Handle,
            place => Dispatcher.BeginInvoke(() => MakeRoomForKeyboard(place)));
        LocationChanged += (_, _) => FitAboveKeyboard();
        _gamepadTimer.Tick += OnGamepadTick;
        _gamepadTimer.Start();
    }

    protected override void OnClosed(EventArgs e)
    {
        _gamepadTimer.Stop();
        _keyboard?.Dispose();
        base.OnClosed(e);
    }

    /// <param name="place">On the screen, in physical pixels. Empty when it closes.</param>
    internal void MakeRoomForKeyboard(Rect place)
    {
        _keyboardPlace = place;
        var tooLow = FitAboveKeyboard();
        if (place.IsEmpty) return;
        // Only now, so that the user can still move the window anywhere while the keyboard is open.
        if (tooLow > 0 && WindowState == WindowState.Normal) Top -= tooLow;
        // After layout, so that it scrolls within the smaller space.
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => (Keyboard.FocusedElement as FrameworkElement)?.BringIntoView());
    }

    /// <returns>How much further up the window would have to be to show enough.</returns>
    private double FitAboveKeyboard()
    {
        // The space around the content keeps its size. The content's own is only up to date after layout.
        if (Content is not FrameworkElement content || PresentationSource.FromVisual(content) == null ||
            VisualTreeHelper.GetParent(content) is not FrameworkElement area)
            return 0;
        var (covered, tooLow) = (0.0, 0.0);
        if (!_keyboardPlace.IsEmpty)
        {
            var height = area.ActualHeight;
            var window = new Rect(area.PointToScreen(new Point()), area.PointToScreen(new Point(area.ActualWidth, height)));
            if (window.Height > 0 && window.IntersectsWith(_keyboardPlace))
            {
                covered = Math.Max(0, (window.Bottom - _keyboardPlace.Top) / window.Height * height);
                var most = Math.Max(0, height - MinHeightAboveKeyboard);
                tooLow = Math.Max(0, covered - most);
                covered = Math.Min(covered, most);
                Header.Visibility = height - covered < MinHeightWithHeader ? Visibility.Collapsed : Visibility.Visible;
            }
        }
        if (covered == 0) Header.Visibility = Visibility.Visible;
        content.Margin = new Thickness(0, 0, 0, covered);
        return tooLow;
    }

    private void OnGamepadTick(object? sender, EventArgs e)
    {
        var now = Stopwatch.GetElapsedTime(0);
        var foreground = NativeMethods.GetOwnForegroundWindow();
        // Only while the editor is in front. Otherwise the buttons are for a game or Game Bar.
        var pressed = _presses.Update(foreground == 0 ? null : _gamepad.Read(now), now);
        if (pressed.Count == 0) return;
        if (!_keyboardPlace.IsEmpty || OnScreenKeyboard.IsVisible(foreground))
        {
            // Newer versions of Windows' keyboard use the controller themselves. With older ones, this is the way out.
            if (pressed.Contains(GamepadButtons.B))
            {
                OnScreenKeyboard.Hide(foreground);
                // Also if Windows didn't say that it closed.
                MakeRoomForKeyboard(Rect.Empty);
            }
            return;
        }

        var window = HwndSource.FromHwnd(foreground)?.RootVisual as Window;
        // WPF only shows where the focus is if the keyboard was used last. This key means nothing to any app.
        if (window != null && InputManager.Current.MostRecentInputDevice is not KeyboardDevice)
            NativeMethods.PressKey(UnassignedKey);
        // After that key has arrived. Also not in this handler, because the timer waits for it, and a button can open
        // a dialog that needs the controller.
        foreach (var button in pressed)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
            {
                // The button before it can have closed the editor or opened a dialog.
                if (NativeMethods.GetOwnForegroundWindow() == foreground) OnGamepadPressed(window, button);
            });
        }
    }

    /// <param name="window">The editor or one of its dialogs, or null for a dialog of Windows.</param>
    internal void OnGamepadPressed(Window? window, GamepadButtons button)
    {
        var focused = Keyboard.FocusedElement as FrameworkElement;
        if (window == null || IsMenuOrListOpen(focused))
        {
            PressKey(GetKey(button));
            return;
        }

        switch (button)
        {
            case GamepadButtons.Up or GamepadButtons.Down or GamepadButtons.Left or GamepadButtons.Right:
                if (NeedsDirection(focused, button))
                    PressKey(GetKey(button));
                else
                    MoveFocus(window, focused, button);
                break;
            case GamepadButtons.A:
                Activate(window, focused);
                break;
            case GamepadButtons.B when window == this && !ViewModel.CanClosePanel && ViewModel is { HasSelection: true, Renaming: null } &&
                                       !TileList.IsKeyboardFocusWithin:
                FocusSelectedTile();
                break;
            case GamepadButtons.B:
                PressKey(Key.Escape);
                break;
            case GamepadButtons.X when focused is ListBoxItem:
                PressKey(Key.Apps);
                break;
            case GamepadButtons.LeftShoulder when window == this:
                ShowPage(-1);
                break;
            case GamepadButtons.RightShoulder when window == this:
                ShowPage(1);
                break;
            case GamepadButtons.Menu when window == this:
                if (ViewModel.SaveCommand.CanExecute(null)) ViewModel.SaveCommand.Execute(null);
                break;
            case GamepadButtons.View when window == this:
                Close();
                break;
        }
    }

    /// <summary>For tests, which can't press real keys.</summary>
    internal Action<Key> PressKey { get; set; } = key => NativeMethods.PressKey((ushort)KeyInterop.VirtualKeyFromKey(key));

    private static Key GetKey(GamepadButtons button) => button switch
    {
        GamepadButtons.Up => Key.Up,
        GamepadButtons.Down => Key.Down,
        GamepadButtons.Left => Key.Left,
        GamepadButtons.Right => Key.Right,
        GamepadButtons.A => Key.Enter,
        GamepadButtons.B => Key.Escape,
        // Between the parts of a file dialog.
        GamepadButtons.RightShoulder => Key.Tab,
        _ => Key.None
    };

    private static bool IsMenuOrListOpen(FrameworkElement? focused) =>
        focused is MenuItem { IsSubmenuOpen: true } or ComboBox { IsDropDownOpen: true } ||
        focused != null && PresentationSource.FromVisual(focused)?.RootVisual is not (null or Window);

    /// <summary>Whether the focused control does something else with a direction than pass the focus on.</summary>
    private static bool NeedsDirection(FrameworkElement? focused, GamepadButtons direction) => (focused, direction) switch
    {
        (Slider, GamepadButtons.Left or GamepadButtons.Right) => true,
        (TextBox box, GamepadButtons.Left) => box.CaretIndex > 0,
        (TextBox box, GamepadButtons.Right) => box.CaretIndex < box.Text.Length,
        // A long list only has controls for the items in view.
        (ListViewItem item, GamepadButtons.Up) => GetIndex(item) > 0,
        (ListViewItem item, GamepadButtons.Down) => GetIndex(item) < ItemsControl.ItemsControlFromItemContainer(item)?.Items.Count - 1,
        _ => false
    };

    private static int GetIndex(ListViewItem item) =>
        ItemsControl.ItemsControlFromItemContainer(item)?.ItemContainerGenerator.IndexFromContainer(item) ?? -1;

    private void MoveFocus(Window window, FrameworkElement? focused, GamepadButtons direction)
    {
        var targets = FindTargets(window).ToList();
        if (focused == null || !targets.Contains(focused))
        {
            if (window == this)
                FocusSelectedTileOrPage();
            else
                targets.FirstOrDefault()?.Focus();
            return;
        }

        targets.Remove(focused);
        if (FindTarget(window, focused, targets, direction) is not { } target)
        {
            // Scrolls a long message.
            if (window is MessageDialog) PressKey(GetKey(direction));
            return;
        }

        // Moving between tabs shows their pages. Passing through them goes over the one already shown.
        if (target is ListBoxItem { DataContext: PageViewModel page })
        {
            if (PageList.IsKeyboardFocusWithin)
                ViewModel.SelectedPage = page;
            else if (PageList.ItemContainerGenerator.ContainerFromItem(ViewModel.SelectedPage) is ListBoxItem shown)
                target = shown;
        }
        target.Focus();
        target.BringIntoView();
        // The panel follows the focus, as with the arrow keys, unless it shows the settings.
        if (target.DataContext is TileViewModel tile && target is ListBoxItem && !ViewModel.IsSettingsOpen)
            ViewModel.SelectedTile = tile;
        else if (target is ListViewItem item)
            item.IsSelected = true;
    }

    /// <summary>
    /// Looks in the pane that scrolls with the focused control first, also at what is out of view there. Otherwise,
    /// a button beside the pane could be nearer than the next tile. Outside the pane, only what is in view counts.
    /// </summary>
    private FrameworkElement? FindTarget(Window window, FrameworkElement from, List<FrameworkElement> targets, GamepadButtons direction)
    {
        var pane = FindAncestor<ScrollViewer>(from);
        var inPane = pane == null ? [] : targets.Where(t => FindAncestor<ScrollViewer>(t) == pane).ToList();
        var index = SpatialFocus.Find(GetBounds(from), inPane.Select(GetBounds).ToList(), direction);
        if (index >= 0) return inPane[index];

        var others = targets.Except(inPane).Where(t => !GetVisibleBounds(t).IsEmpty).ToList();
        var visible = GetVisibleBounds(from);
        // Below the end of the panel, a tile beside it would change what the panel shows, and so would adding an item.
        // Left leads there.
        if (pane == PanelScroller && direction is (GamepadButtons.Up or GamepadButtons.Down))
            others.RemoveAll(t => PreviewPane.IsAncestorOf(t));
        index = SpatialFocus.Find(visible.IsEmpty ? GetBounds(from) : visible, others.Select(GetVisibleBounds).ToList(), direction);
        return index < 0 ? null : others[index];

        Rect GetBounds(FrameworkElement element) =>
            element.TransformToAncestor(window).TransformBounds(new Rect(element.RenderSize));

        Rect GetVisibleBounds(FrameworkElement element)
        {
            var bounds = GetBounds(element);
            if (FindAncestor<ScrollViewer>(element) is { } scroller) bounds.Intersect(GetBounds(scroller));
            return bounds;
        }
    }

    /// <summary>Everything the controller can stop at.</summary>
    private static IEnumerable<FrameworkElement> FindTargets(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is UIElement { IsVisible: false }) continue;
            if (child is Control { Focusable: true, IsTabStop: true, IsEnabled: true } control and
                (ButtonBase or TextBoxBase or ComboBox or Slider or ListBoxItem or MenuItem))
                yield return control;
            foreach (var nested in FindTargets(child))
                yield return nested;
        }
    }

    private void Activate(Window window, FrameworkElement? focused)
    {
        switch (focused)
        {
            case TextBoxBase:
                OnScreenKeyboard.Show(new WindowInteropHelper(window).Handle);
                break;
            case ListBoxItem { DataContext: TileViewModel tile }:
                ViewModel.SelectedTile = tile;
                if (ViewModel.IsNarrow) ViewModel.EditItemCommand.Execute(null);
                Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => NameField.Focus());
                break;
            case ListBoxItem { DataContext: PageViewModel page }:
                ViewModel.SelectedPage = page;
                break;
            case ListViewItem or MenuItem:
                PressKey(Key.Enter);
                break;
            case ComboBox:
                PressKey(Key.F4);
                break;
            default:
                PressKey(Key.Space);
                break;
        }
    }

    private void ShowPage(int direction)
    {
        // The tile being renamed is about to go.
        ViewModel.CommitRename();
        var index = ViewModel.Pages.IndexOf(ViewModel.SelectedPage!) + direction;
        if (!ViewModel.ShowsPreview || index < 0 || index >= ViewModel.Pages.Count) return;
        ViewModel.SelectedPage = ViewModel.Pages[index];
        FocusSelectedPage();
    }
}
