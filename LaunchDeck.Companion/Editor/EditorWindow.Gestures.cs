using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;

namespace LaunchDeck.Companion.Editor;

/// <summary>
/// Mouse, touch and keyboard input on the preview and the page list. What a drag or resize results in is decided by
/// <see cref="EditorViewModel"/>; this only follows the pointer.
/// </summary>
public partial class EditorWindow
{
    private readonly DispatcherTimer _autoScroll = new(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(16) };

    // The pressed tile, and where in the window and in the tile. Becomes a drag once the pointer moves far enough.
    private TileViewModel? _pressed;
    private Point _pressedAt;
    private Vector _grabOffset;
    private bool _dragging;
    private FrameworkElement? _dropArea;

    // The finger that holds or drags a tile. It is followed directly, because Windows only passes a touch on as
    // the mouse when it is over.
    private TouchDevice? _finger;
    private bool _fingerHeld;
    private long _heldUntil;
    private readonly DispatcherTimer _holdTimer = new() { Interval = TimeSpan.FromMilliseconds(400) };

    // How far a finger can move and still count as staying in one place.
    private const double FingerSlack = 10;

    private TileViewModel? _resizing;
    private Point _resizeFrom;
    private Size _resizeStart;

    /// <summary>
    /// The scrolling pane around a resize handle or slider would take the finger to scroll, and the mouse input
    /// that they work with would then stop. A handled touch can't start scrolling but still acts as the mouse.
    /// </summary>
    private void OnTouchDown(object sender, TouchEventArgs e)
    {
        var source = e.OriginalSource as DependencyObject;
        e.Handled = FindAncestor<Thumb>(source) != null || FindAncestor<Slider>(source) != null;
    }

    /// <summary>
    /// Holding a tile picks it up, as on the Start menu. Moving the finger before that scrolls the preview, and
    /// lifting it without moving opens the tile's menu.
    /// </summary>
    private void OnSurfaceTouchDown(object sender, TouchEventArgs e)
    {
        if (_finger != null)
        {
            // A second finger, for example to scroll with two.
            EndDrag(commit: false);
            return;
        }
        if (_dragging || e.OriginalSource is not DependencyObject source || GetTile(source) is not { } tile ||
            FindAncestor<TextBoxBase>(source) != null || FindAncestor<Thumb>(source) != null)
            return;

        _finger = e.TouchDevice;
        // Without a touch up when Windows takes the finger, for example for a gesture of its own.
        _finger.Deactivated += OnFingerGone;
        Press(tile);
        _holdTimer.Start();
    }

    private void OnHeld(object? sender, EventArgs e)
    {
        _holdTimer.Stop();
        if (_finger == null || _pressed == null) return;
        _fingerHeld = true;
        // Stops the scrolling that the finger would otherwise start.
        PreviewScroller.PanningMode = PanningMode.None;
        PreviewSurface.CaptureTouch(_finger);
        // The list would select each tile that the finger passes.
        TileList.ReleaseMouseCapture();
        // Shows that the tile can be moved now.
        ViewModel.SelectedTile = _pressed;
    }

    private void OnWindowTouchMove(object sender, TouchEventArgs e)
    {
        if (e.TouchDevice != _finger || _pressed == null) return;
        if (!_dragging)
        {
            if ((GetPointer(this) - _pressedAt).Length < FingerSlack)
            {
                e.Handled = _fingerHeld;
                return;
            }
            if (!_fingerHeld)
            {
                EndHold();
                return;
            }
            StartDrag(_pressed);
        }

        FollowPointer();
        e.Handled = true;
    }

    private void OnWindowTouchUp(object sender, TouchEventArgs e)
    {
        if (e.TouchDevice != _finger) return;
        if (!_fingerHeld)
        {
            // A tap, which arrives as a mouse click.
            EndHold();
            return;
        }

        e.Handled = true;
        if (_dragging)
        {
            EndDrag(commit: true);
            return;
        }

        EndHold();
        // Takes the focus, and gives it to the tile when it closes.
        var menu = TileList.ContextMenu!;
        // Below the tile instead of at the mouse pointer, which is somewhere else.
        menu.PlacementTarget = TileList;
        if (ViewModel.SelectedTile is { } tile)
            menu.PlacementRectangle = new Rect(tile.X, tile.Y, tile.Width, tile.Height);
        menu.Placement = PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    private void OnFingerGone(object? sender, EventArgs e)
    {
        if (sender != _finger) return;
        if (_dragging)
            EndDrag(commit: false);
        else
            EndHold();
    }

    private void EndHold()
    {
        _holdTimer.Stop();
        if (_finger is not { } finger) return;
        // Cleared first, because releasing the touch can call this again.
        _finger = null;
        if (_fingerHeld) _heldUntil = Environment.TickCount64;
        _fingerHeld = false;
        if (!_dragging) _pressed = null;
        finger.Deactivated -= OnFingerGone;
        PreviewSurface.ReleaseTouchCapture(finger);
        PreviewScroller.PanningMode = PanningMode.Both;
    }

    /// <summary>
    /// Whether the mouse input stands for a finger that holds a tile, or did just now. Windows can pass it on during
    /// the touch or after it, and it must not select or drag anything a second time.
    /// </summary>
    private bool IsFromHeldFinger(MouseEventArgs e) =>
        _fingerHeld || (e.StylusDevice != null && Environment.TickCount64 - _heldUntil < 300);

    // For the whole window, because the finger can be lifted anywhere, such as on another page's tab.
    private void OnWindowMouseInput(object sender, MouseEventArgs e)
    {
        if (IsFromHeldFinger(e)) e.Handled = true;
    }

    private Point GetPointer(IInputElement relativeTo) =>
        _finger?.GetTouchPoint(relativeTo).Position ?? Mouse.GetPosition(relativeTo);

    private void Press(TileViewModel tile)
    {
        _pressed = tile;
        _pressedAt = GetPointer(this);
        _grabOffset = GetPointer(PreviewSurface) - new Point(tile.X, tile.Y);
    }

    private void OnSurfaceMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (_finger != null) return;
        _pressed = null;
        // The rename box and the resize handle use the mouse themselves.
        if (e.OriginalSource is not DependencyObject source || GetTile(source) is not { } tile ||
            FindAncestor<TextBoxBase>(source) != null || FindAncestor<Thumb>(source) != null)
            return;

        if (e.ClickCount == 2)
        {
            // Ctrl+click may have deselected it.
            ViewModel.SelectedTile = tile;
            tile.BeginRename();
            FocusSelectedTile();
            e.Handled = true;
            return;
        }

        Press(tile);
    }

    private void OnSurfaceMouseMove(object sender, MouseEventArgs e)
    {
        if (_pressed == null || _finger != null) return;
        if (e.LeftButton != MouseButtonState.Pressed)
        {
            EndDrag(commit: false);
            return;
        }

        if (!_dragging)
        {
            // Not measured on the page, which scrolls by itself when the pressed tile was partly out of view.
            var moved = GetPointer(this) - _pressedAt;
            if (Math.Abs(moved.X) < SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(moved.Y) < SystemParameters.MinimumVerticalDragDistance)
                return;
            if (!PreviewSurface.CaptureMouse())
            {
                _pressed = null;
                return;
            }
            StartDrag(_pressed);
        }

        FollowPointer();
        e.Handled = true;
    }

    private void StartDrag(TileViewModel tile)
    {
        _dragging = true;
        // When the whole page is in view, everything below it is the end of the page. Decided once, because the
        // previewed move can make the page longer.
        _dropArea = PreviewScroller.ScrollableHeight > 0 ? PreviewScroller : TileArea;
        // On a fast start, the list box may already have selected a tile the pointer passed over.
        ViewModel.SelectedTile = tile;
        DragGhost.DataContext = tile;
        DragGhost.Width = tile.Width;
        DragGhost.Height = tile.Height;
        DragGhost.Visibility = Visibility.Visible;
        _autoScroll.Start();
        FollowPointer(first: true);
    }

    private void FollowPointer(bool first = false)
    {
        // Something else changed the page, such as undo. The drag no longer means anything.
        if (!first && ViewModel.GestureTile != _pressed)
        {
            EndDrag(commit: false);
            return;
        }

        var ghost = GetPointer(DragLayer) - _grabOffset;
        Canvas.SetLeft(DragGhost, ghost.X);
        Canvas.SetTop(DragGhost, ghost.Y);

        if (new Rect(_dropArea!.RenderSize).Contains(GetPointer(_dropArea)))
        {
            var onPage = GetPointer(PreviewSurface);
            ViewModel.DragTo(_pressed!, onPage.X, onPage.Y);
        }
        else if (GetPageUnderPointer() is { } page)
        {
            ViewModel.DragToPage(_pressed!, page);
        }
        else
        {
            ViewModel.DragOutside(_pressed!);
        }
    }

    private PageViewModel? GetPageUnderPointer() =>
        PageList.InputHitTest(GetPointer(PageList)) is DependencyObject hit
            ? FindAncestor<ListBoxItem>(hit)?.DataContext as PageViewModel
            : null;

    private void OnAutoScroll(object? sender, EventArgs e)
    {
        var pointer = GetPointer(PreviewScroller);
        if (!new Rect(PreviewScroller.RenderSize).Contains(pointer)) return;

        var x = AutoScroll.GetStep(pointer.X, PreviewScroller.ViewportWidth);
        var y = AutoScroll.GetStep(pointer.Y, PreviewScroller.ViewportHeight);
        if (x == 0 && y == 0) return;

        PreviewScroller.ScrollToHorizontalOffset(PreviewScroller.HorizontalOffset + x);
        PreviewScroller.ScrollToVerticalOffset(PreviewScroller.VerticalOffset + y);
        // The page moved under the pointer.
        PreviewScroller.UpdateLayout();
        FollowPointer();
    }

    private void OnSurfaceMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_finger != null) return;
        if (_dragging) e.Handled = true;
        EndDrag(commit: true);
    }

    // Also raised for children, such as the list box losing the mouse to the surface when a drag starts.
    private void OnSurfaceLostCapture(object sender, MouseEventArgs e)
    {
        if (e.OriginalSource == PreviewSurface && _finger == null)
            EndDrag(commit: false);
    }

    private void EndDrag(bool commit)
    {
        var wasDragging = _dragging;
        commit &= ViewModel.GestureTile == _pressed;
        // The list can have selected a tile that the pointer passed.
        if (wasDragging && commit) ViewModel.SelectedTile = _pressed;
        // Cleared first, because releasing the mouse calls this again.
        _pressed = null;
        _dragging = false;
        EndHold();
        if (!wasDragging) return;

        _autoScroll.Stop();
        DragGhost.Visibility = Visibility.Collapsed;
        DragGhost.DataContext = null;
        PreviewSurface.ReleaseMouseCapture();
        if (commit)
            ViewModel.CommitGesture();
        else
            ViewModel.CancelGesture();
        FocusSelectedTile();
    }

    private void OnResizeStarted(object sender, DragStartedEventArgs e)
    {
        if (GetTile((DependencyObject)e.OriginalSource) is not { } tile) return;
        _resizing = tile;
        _resizeFrom = Mouse.GetPosition(PreviewSurface);
        _resizeStart = new Size(tile.Width, tile.Height);
        ViewModel.ResizeTo(tile, tile.Width, tile.Height);
    }

    private void OnResizeDelta(object sender, DragDeltaEventArgs e)
    {
        if (_resizing == null) return;
        // Something else changed the page, such as undo. The resize no longer means anything.
        if (ViewModel.GestureTile != _resizing)
        {
            _resizing = null;
            return;
        }
        // Measured from the start. The handle itself moves with the tile, so its own delta can't be used.
        var moved = Mouse.GetPosition(PreviewSurface) - _resizeFrom;
        ViewModel.ResizeTo(_resizing, _resizeStart.Width + moved.X, _resizeStart.Height + moved.Y);
    }

    private void OnResizeCompleted(object sender, DragCompletedEventArgs e)
    {
        if (_resizing != null && !e.Canceled && ViewModel.GestureTile == _resizing)
            ViewModel.CommitGesture();
        else
            ViewModel.CancelGesture();
        _resizing = null;
        FocusSelectedTile();
    }

    private void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && ViewModel.GestureTile != null)
        {
            _resizing = null;
            EndDrag(commit: false);
            ViewModel.CancelGesture();
            e.Handled = true;
            return;
        }

        var command = (Keyboard.Modifiers, e.Key) switch
        {
            (ModifierKeys.Control, Key.Z) => ViewModel.UndoCommand,
            (ModifierKeys.Control, Key.Y) or (ModifierKeys.Control | ModifierKeys.Shift, Key.Z) => ViewModel.RedoCommand,
            (ModifierKeys.Control, Key.S) => ViewModel.SaveCommand,
            _ => null
        };
        if (command == null) return;
        // A name being typed on a tile or page isn't in the model yet, so its own undo applies.
        if (ViewModel.Renaming != null && command != ViewModel.SaveCommand) return;

        var tilesHadFocus = TileList.IsKeyboardFocusWithin;
        var pagesHadFocus = PageList.IsKeyboardFocusWithin;
        if (command.CanExecute(null))
            command.Execute(null);
        if (tilesHadFocus)
            FocusSelectedTile();
        else if (pagesHadFocus)
            FocusSelectedPage();
        // Changing the text from outside puts the cursor at its start.
        else if (command != ViewModel.SaveCommand && Keyboard.FocusedElement is TextBox field)
            field.CaretIndex = field.Text.Length;
        // The field may be about to disappear with its item.
        Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, FocusIfLost);
        e.Handled = true;
    }

    // Not the preview event, so that Escape first closes a list or menu.
    private void OnWindowKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape || !ViewModel.CanClosePanel) return;
        ClosePanel();
        e.Handled = true;
    }

    private void OnClosePanelClick(object sender, RoutedEventArgs e) => FocusAfterClosing(ViewModel.IsSettingsOpen);

    private void ClosePanel()
    {
        FocusAfterClosing(ViewModel.IsSettingsOpen);
        ViewModel.ClosePanelCommand.Execute(null);
    }

    private void FocusAfterClosing(bool settings)
    {
        if (settings)
            SettingsButton.Focus();
        else
            FocusSelectedTile();
    }

    private void OnEditItemClick(object sender, RoutedEventArgs e) =>
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => ClosePanelButton.Focus());

    private void OnTileKeyDown(object sender, KeyEventArgs e)
    {
        if (e.OriginalSource is TextBox)
        {
            OnRenameKeyDown(e);
            return;
        }

        if (e.OriginalSource is not DependencyObject source || GetTile(source) is not { } tile) return;
        if (e.Key == Key.Escape && Keyboard.Modifiers == ModifierKeys.None && ViewModel.HasSelection)
        {
            // Keeps the focus on the tile.
            ViewModel.SelectedTile = null;
            e.Handled = true;
            return;
        }

        if (ViewModel.GetTileShortcut(tile, e.Key, Keyboard.Modifiers) is not { } action) return;
        action();
        FocusSelectedTile();
        e.Handled = true;
    }

    private void OnPageKeyDown(object sender, KeyEventArgs e)
    {
        if (e.OriginalSource is TextBox)
        {
            OnRenameKeyDown(e);
            return;
        }

        if (ViewModel.GetPageShortcut(e.Key, Keyboard.Modifiers) is not { } command) return;
        if (command.CanExecute(null))
            command.Execute(null);
        FocusSelectedPage();
        e.Handled = true;
    }

    private void OnPageDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left || e.OriginalSource is not DependencyObject source ||
            FindAncestor<TextBoxBase>(source) != null || FindAncestor<ListBoxItem>(source) == null)
            return;
        ViewModel.RenamePageCommand.Execute(null);
        FocusSelectedPage();
        e.Handled = true;
    }

    private void OnRenameKeyDown(KeyEventArgs e)
    {
        if (ViewModel.Renaming is not { } renamed || e.Key is not (Key.Enter or Key.Escape)) return;
        if (e.Key == Key.Enter)
            ViewModel.CommitRename(renamed);
        else
            renamed.EndRename();
        if (renamed is PageViewModel)
            FocusSelectedPage();
        else
            FocusSelectedTile();
        e.Handled = true;
    }

    private void OnRenameLostFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        // The box gets the focus back when its Cut, Copy and Paste menu closes.
        if (e.NewFocus is DependencyObject focused &&
            FindAncestor<ContextMenu>(focused) is { PlacementTarget: TextBox })
            return;
        if (e.OriginalSource is TextBox { DataContext: RenamableViewModel renamed })
            ViewModel.CommitRename(renamed);
    }

    /// <summary>
    /// The menu acts on the selected tile. A right-click selects the tile by itself, but the menu key
    /// can be used on a tile that only has the focus.
    /// </summary>
    private void OnTileMenuOpening(object sender, ContextMenuEventArgs e)
    {
        // A held finger opens it when it is lifted. Windows can ask for it as well.
        if (_finger != null || TileList.ContextMenu!.IsOpen)
            e.Handled = true;
        else if (e.OriginalSource is DependencyObject source && GetTile(source) is { } tile)
            ViewModel.SelectedTile = tile;
    }

    private void OnTileMenuClosed(object sender, RoutedEventArgs e)
    {
        TileList.ContextMenu!.PlacementRectangle = Rect.Empty;
        FocusSelectedTile();
    }

    // The button hides itself.
    private void OnUseSuggestedNameClick(object sender, RoutedEventArgs e) => NameField.Focus();

    /// <summary>For touch, and for anyone who doesn't think of a right-click.</summary>
    private void OnPageOptionsClick(object sender, RoutedEventArgs e)
    {
        var menu = PageList.ContextMenu!;
        menu.PlacementTarget = PageOptionsButton;
        menu.Placement = PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    /// <summary>The tabs only scroll sideways, which the wheel doesn't do by itself.</summary>
    private void OnPageListWheel(object sender, MouseWheelEventArgs e)
    {
        if (FindDescendant<ScrollViewer>(PageList) is not { ScrollableWidth: > 0 } scroller) return;
        scroller.ScrollToHorizontalOffset(scroller.HorizontalOffset - e.Delta);
        e.Handled = true;
    }

    /// <summary>A narrower window would otherwise leave the tab of the page shown out of view.</summary>
    private void OnPageListSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (e.WidthChanged && PageList.SelectedItem != null) PageList.ScrollIntoView(PageList.SelectedItem);
    }

    private void OnPageMenuClosed(object sender, RoutedEventArgs e) => FocusSelectedPage();

    private void OnPageButtonClick(object sender, RoutedEventArgs e) => FocusSelectedPage();

    /// <summary>A button that turns itself off, such as "Move up" at the top, would drop the focus.</summary>
    private void OnButtonEnabledChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (((UIElement)sender).IsKeyboardFocused)
            FocusSelectedTileOrPage();
    }

    /// <summary>
    /// The pane itself gets the focus when the field or button that had it is hidden, for example
    /// because undo removed the item.
    /// </summary>
    private void OnInspectorFocused(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (e.OriginalSource == sender && Mouse.LeftButton == MouseButtonState.Released)
            FocusSelectedTileOrPage();
    }

    /// <summary>
    /// The window itself gets the focus when undo hides a menu that had it, because a menu is its own focus scope,
    /// or when a whole pane is hidden.
    /// </summary>
    private void FocusIfLost()
    {
        if (Keyboard.FocusedElement == this)
            FocusSelectedTileOrPage();
    }

    private void FocusSelectedTileOrPage()
    {
        if (ViewModel.HasSelection)
            FocusSelectedTile();
        else
            FocusSelectedPage();
    }

    private void OnDeleteClick(object sender, RoutedEventArgs e) => FocusSelectedTile();

    private void FocusSelectedTile() => FocusSelected(TileList, () => ViewModel.SelectedTile);

    private void FocusSelectedPage() => FocusSelected(PageList, () => ViewModel.SelectedPage);

    /// <summary>
    /// Focuses the selected tile or page, or its name while renaming. A moved one gets a new container,
    /// which would otherwise lose the keyboard focus. Scrolls to it if needed. Waits for that container to exist.
    /// </summary>
    private void FocusSelected(ListBox list, Func<RenamableViewModel?> getSelected) => Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
    {
        if (!list.IsVisible)
        {
            // The panel has taken its place in a narrow window.
            ClosePanelButton.Focus();
            return;
        }

        var selected = getSelected();
        if (selected == null || list.ItemContainerGenerator.ContainerFromItem(selected) is not ListBoxItem container)
        {
            // Keys only work on an item, not on the list around it. With nothing selected, stay on the
            // item that has the focus, or start at the first.
            if (list.IsKeyboardFocusWithin && !list.IsKeyboardFocused) return;
            (list.ItemContainerGenerator.ContainerFromIndex(0) as UIElement ?? list).Focus();
            return;
        }

        container.BringIntoView();
        if (selected.IsRenaming && container.Template.FindName("RenameBox", container) is TextBox box)
        {
            box.Focus();
            box.SelectAll();
        }
        else
        {
            container.Focus();
        }
    });

    private TileViewModel? GetTile(DependencyObject source) => FindAncestor<ListBoxItem>(source)?.DataContext as TileViewModel;
}
