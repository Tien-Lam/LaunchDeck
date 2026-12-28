using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using LaunchDeck.Companion.Editor;
using LaunchDeck.Companion.Localization;

namespace LaunchDeck.Tests;

/// <summary>
/// Opens the real editor window off-screen. XAML errors such as a missing resource or a bad
/// binding path only show up when the window loads, not when it compiles.
/// </summary>
public sealed class EditorWindowTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("launchdeck-window-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void Preview_DrawsEachTileAtItsPlacementAndSelectsById() => WithWindow((window, vm) =>
    {
        var list = (ListBox)window.FindName("TileList");
        foreach (var tile in vm.Tiles)
        {
            var container = (ListBoxItem)list.ItemContainerGenerator.ContainerFromItem(tile);
            var position = container.TranslatePoint(new Point(), list);
            Assert.Equal(tile.X, position.X, 6);
            Assert.Equal(tile.Y, position.Y, 6);
            Assert.Equal((tile.Width, tile.Height), (container.ActualWidth, container.ActualHeight));
        }

        list.SelectedItem = vm.Tiles[1];
        vm.MoveEarlierCommand.Execute(null);
        Pump();

        Assert.Equal("b", vm.SelectedTile!.Id);
        Assert.Same(vm.Tiles[0], list.SelectedItem);
        Assert.Contains(FindAll<TextBox>(window), box => box.IsVisible && box.Text == "B");
    });

    [Theory]
    [InlineData("a", "b")]
    [InlineData("b", "a")]
    public void Delete_OutlinesTheTileThatIsSelectedNext(string deleted, string next) => WithWindow((window, vm) =>
    {
        vm.SelectedTile = vm.Tiles.First(t => t.Id == deleted);
        Pump();

        vm.DeleteCommand.Execute(null);
        Pump();

        Assert.Equal(next, vm.SelectedTile!.Id);
        Assert.True(Container(window, "TileList", vm.SelectedTile).IsSelected);
    });

    [Fact]
    public void DeselectingThePage_HighlightsItAgain() => WithWindow((window, vm) =>
    {
        Container(window, "PageList", vm.Pages[0]).IsSelected = false;
        Pump();

        Assert.True(Container(window, "PageList", vm.Pages[0]).IsSelected);
    });

    [Fact]
    public void InspectorFields_LeaveUndoToTheEditor() => WithWindow((window, vm) =>
    {
        vm.SelectedTile = vm.Tiles[0];
        FindAll<Expander>(window).Single().IsExpanded = true;
        Pump();
        var fields = FindAll<TextBox>(window).Where(b => b.IsVisible).ToList();

        // A box with its own undo history could bring one tile's text into another.
        Assert.Equal(4, fields.Count);
        Assert.All(fields, field => Assert.False(field.IsUndoEnabled));
    });

    [Fact]
    public void Renaming_ShowsABoxOnThatTileOnly() => WithWindow((window, vm) =>
    {
        vm.SelectedTile = vm.Tiles[1];
        vm.RenameCommand.Execute(null);
        Pump();

        var list = (ListBox)window.FindName("TileList");
        var box = Assert.Single(FindAll<TextBox>(list), b => b.IsVisible);
        Assert.Equal("B", box.Text);
        box.Text = "Typed";
        vm.CommitRename(vm.Tiles[1]);
        Assert.Equal("Typed", vm.Tiles[1].Name);
    });

    [Fact]
    public void OnlyTheSelectedTile_HasAResizeHandle() => WithWindow((window, vm) =>
    {
        vm.SelectedTile = vm.Tiles[0];
        Pump();

        var handle = Assert.Single(FindAll<Thumb>((ListBox)window.FindName("TileList")), t => t.IsVisible);
        Assert.Same(vm.Tiles[0], handle.DataContext);
    });

    [Fact]
    public void Save_IncludesTheNameBeingTypedOnATile() => WithWindow((window, vm) =>
    {
        vm.SelectedTile = vm.Tiles[1];
        vm.RenameCommand.Execute(null);
        vm.SelectedTile.RenameText = "Typed";

        vm.SaveCommand.Execute(null);

        Assert.False(vm.IsDirty);
        Assert.False(vm.SelectedTile.IsRenaming);
        Assert.Contains("\"Typed\"", File.ReadAllText(Path.Combine(_dir, "config.json")));
    });

    // Prevents: a save without a change, which replaces the backup with a copy of the same config.
    [Fact]
    public void SaveIsOff_UntilThereIsAChange() => WithWindow((window, vm) =>
    {
        var path = Path.Combine(_dir, "config.json");
        var press = UseGamepad(window, []);
        Assert.False(vm.SaveCommand.CanExecute(null));
        press(GamepadButtons.Menu);
        // A name that stays the same isn't a change either.
        vm.Tiles[1].BeginRename();
        press(GamepadButtons.Menu);
        Assert.False(vm.Tiles[1].IsRenaming);
        Assert.False(File.Exists(path + ".bak"));

        vm.Tiles[1].BeginRename();
        Assert.True(vm.SaveCommand.CanExecute(null));
        vm.Tiles[1].RenameText = "Typed";
        press(GamepadButtons.Menu);

        Assert.True(File.Exists(path + ".bak"));
        Assert.Equal("Typed", vm.Tiles[1].Name);
        Assert.False(vm.SaveCommand.CanExecute(null));
    });

    // Prevents: a name being typed getting lost when a shoulder button shows another page.
    [Fact]
    public void SwitchingPagesWithAController_KeepsTheNameBeingTyped() => WithWindow((window, vm) =>
    {
        var press = UseGamepad(window, []);
        vm.Tiles[1].BeginRename();
        vm.Tiles[1].RenameText = "Typed";

        press(GamepadButtons.RightShoulder);
        Assert.Same(vm.Pages[1], vm.SelectedPage);
        press(GamepadButtons.LeftShoulder);

        Assert.Equal("Typed", vm.Tiles[1].Name);
    });

    [Theory]
    [InlineData("Save", true, true)]
    [InlineData("Don't Save", true, false)]
    [InlineData("Cancel", false, false)]
    public void ClosingWithChanges_DoesWhatTheButtonSays(string button, bool closes, bool saves) => WithWindow((window, vm) =>
    {
        vm.Tiles[0].Name = "Changed";
        window.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
        {
            var dialog = window.OwnedWindows[0]!;
            var buttons = FindAll<Button>(dialog).ToDictionary(b => (string)b.Content);
            // Closes the dialog also when the button isn't there, so that the test can't hang.
            if (buttons.TryGetValue(button, out var found)) found.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            else dialog.Close();
        });

        window.Close();

        Assert.Equal(closes, !window.IsVisible);
        Assert.Equal(saves, File.ReadAllText(Path.Combine(_dir, "config.json")).Contains("Changed"));
        Assert.Equal(!saves, vm.IsDirty);
    });

    // Prevents: an update of LaunchDeck closing the editor and losing the changes.
    [Fact]
    public void UnsavedChanges_IncludeANameBeingTyped() => WithWindow((window, vm) =>
    {
        Assert.False(window.HasUnsavedChanges);

        vm.Tiles[0].BeginRename();
        Assert.True(window.HasUnsavedChanges);
        vm.Tiles[0].EndRename();
        Assert.False(window.HasUnsavedChanges);

        vm.SelectedTile = vm.Tiles[1];
        vm.MoveEarlierCommand.Execute(null);
        Assert.True(window.HasUnsavedChanges);
    });

    /// <summary>A pane that scrolls by touch would otherwise take the finger, and they would not move.</summary>
    [Fact]
    public void ResizeHandleAndSliders_KeepTheFinger() => WithWindow((window, vm) =>
    {
        vm.IsSettingsOpen = true;
        Pump();
        Assert.Equal(2, FindAll<Slider>(window).Count());
        Assert.All(FindAll<Slider>(window), slider => Assert.True(Touch(slider)));

        vm.SelectedTile = vm.Tiles[1];
        Pump();
        var tiles = (ListBox)window.FindName("TileList");

        Assert.True(Touch(Assert.Single(FindAll<Thumb>(tiles), t => t.IsVisible)));
        Assert.False(Touch(Container(window, "TileList", vm.Tiles[1])));

        static bool Touch(UIElement target)
        {
            var args = new TouchEventArgs(new Finger(), 0) { RoutedEvent = UIElement.TouchDownEvent };
            target.RaiseEvent(args);
            return args.Handled;
        }
    });

    private sealed class Finger() : TouchDevice(1)
    {
        public override TouchPointCollection GetIntermediateTouchPoints(IInputElement relativeTo) => [];

        public override TouchPoint GetTouchPoint(IInputElement relativeTo) =>
            new(this, new Point(), new Rect(), TouchAction.Down);
    }

    // A finger that WPF follows like a real one, including the scrolling.
    private sealed class RealFinger : TouchDevice
    {
        private static int _nextId = 100;
        private readonly Visual _root;
        private Point _at;

        public RealFinger(Visual root, Point at) : base(_nextId++)
        {
            (_root, _at) = (root, at);
            SetActiveSource(PresentationSource.FromVisual(root)!);
            Activate();
            ReportDown();
        }

        public void MoveTo(Point at)
        {
            _at = at;
            ReportMove();
            Pump();
        }

        public void Lift()
        {
            ReportUp();
            Deactivate();
            Pump();
        }

        public void Lose()
        {
            Deactivate();
            Pump();
        }

        public override TouchPointCollection GetIntermediateTouchPoints(IInputElement relativeTo) => [GetTouchPoint(relativeTo)];

        public override TouchPoint GetTouchPoint(IInputElement? relativeTo)
        {
            var at = relativeTo is UIElement element && element != _root ? _root.TransformToVisual(element).Transform(_at) : _at;
            return new TouchPoint(this, at, new Rect(at, new Size(1, 1)), TouchAction.Move);
        }
    }

    private static void Wait(int milliseconds)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(TimeSpan.FromMilliseconds(milliseconds), DispatcherPriority.Background,
            (_, _) => frame.Continue = false, Dispatcher.CurrentDispatcher);
        Dispatcher.PushFrame(frame);
        timer.Stop();
    }

    private static Point MiddleOf(FrameworkElement element, Visual root) =>
        element.TransformToAncestor(root).Transform(new Point(element.ActualWidth / 2, element.ActualHeight / 2));

    [Theory]
    [InlineData("lift")]
    [InlineData("lose")]
    [InlineData("menu")]
    [InlineData("tab")]
    [InlineData("swipe")]
    public void AFinger_DragsATileItHeldFirst(string how) => WithWindow((window, vm) =>
    {
        var root = (FrameworkElement)window.Content;
        var from = MiddleOf(Container(window, "TileList", vm.Tiles[1]), root);
        var finger = new RealFinger(root, from);
        if (how != "swipe") Wait(500);
        if (how != "menu")
        {
            var to = MiddleOf(Container(window, how == "tab" ? "PageList" : "TileList", how == "tab" ? vm.Pages[1] : vm.Tiles[0]), root);
            // The start of the large tile, so that the drop goes before it.
            if (how == "lift") to -= new Vector(60, 60);
            finger.MoveTo(from + (to - from) / 2);
            // As the list does when Windows passes the finger on as the mouse.
            if (how == "lift") vm.SelectedTile = vm.Tiles.First(t => t.Id == "a");
            finger.MoveTo(to);
        }
        if (how == "lose") finger.Lose();
        else finger.Lift();

        Assert.Equal(how switch { "lift" => ["b", "a"], "tab" => ["a"], _ => ["a", "b"] }, vm.Tiles.Select(t => t.Id));
        if (how == "lift") Assert.Equal("b", vm.SelectedTile!.Id);
        Assert.Null(vm.GestureTile);
        var menu = ((ListBox)window.FindName("TileList")).ContextMenu!;
        Assert.Equal(how == "menu", menu.IsOpen);
        // Below the tile, not at the mouse pointer.
        if (how == "menu") Assert.Equal((PlacementMode.Bottom, vm.Tiles[1].X), (menu.Placement, menu.PlacementRectangle.X));
        menu.IsOpen = false;
        // It scrolls again.
        Assert.Equal(PanningMode.Both, ((ScrollViewer)window.FindName("PreviewScroller")).PanningMode);
    });

    // Prevents: the menu closing at once, because the focus goes back to the tile.
    [Fact]
    public void HoldingATile_OpensItsMenuEachTime() => WithWindow((window, vm) =>
    {
        var root = (FrameworkElement)window.Content;
        var menu = ((ListBox)window.FindName("TileList")).ContextMenu!;
        for (var i = 0; i < 2; i++)
        {
            var finger = new RealFinger(root, MiddleOf(Container(window, "TileList", vm.Tiles[1]), root));
            Wait(500);
            finger.Lift();
            Wait(50);

            Assert.True(menu.IsOpen, $"Closed after hold {i + 1}");
            Assert.False(Keyboard.FocusedElement is ListBoxItem && i > 0);
            menu.IsOpen = false;
            Pump();
            Assert.Same(Container(window, "TileList", vm.Tiles[1]), Keyboard.FocusedElement);
        }
    });

    [Fact]
    public void ASecondFinger_EndsADrag() => WithWindow((window, vm) =>
    {
        var root = (FrameworkElement)window.Content;
        var from = MiddleOf(Container(window, "TileList", vm.Tiles[1]), root);
        var finger = new RealFinger(root, from);
        Wait(500);
        finger.MoveTo(from - new Vector(60, 0));
        Assert.NotNull(vm.GestureTile);

        var second = new RealFinger(root, from);

        Assert.Null(vm.GestureTile);
        Assert.False(((UIElement)window.FindName("DragGhost")).IsVisible);
        finger.Lift();
        second.Lift();
        Assert.Equal(["a", "b"], vm.Tiles.Select(t => t.Id));
        Assert.Equal(PanningMode.Both, ((ScrollViewer)window.FindName("PreviewScroller")).PanningMode);
    });

    [Fact]
    public void ASwipe_ScrollsThePreview() => WithWindow((window, vm) =>
    {
        for (var i = 0; i < 40; i++)
            vm.AddExeCommand.Execute(null);
        vm.SelectedTile = null;
        Pump();
        var scroller = (ScrollViewer)window.FindName("PreviewScroller");
        scroller.ScrollToHome();
        Pump();
        var root = (FrameworkElement)window.Content;
        var from = MiddleOf(Container(window, "TileList", vm.Tiles[5]), root);

        var finger = new RealFinger(root, from);
        for (var y = 10; y <= 120; y += 10)
        {
            finger.MoveTo(from - new Vector(0, y));
            Wait(16);
        }
        var scrolled = scroller.VerticalOffset;
        finger.Lift();

        Assert.True(scrolled > 50, $"Scrolled {scrolled}");
        Assert.False(vm.HasSelection);
    });

    /// <summary>Presses controller buttons, and passes the keys they stand for to the focused control.</summary>
    private static Action<GamepadButtons> UseGamepad(EditorWindow window, List<Key> keys)
    {
        window.PressKey = keys.Add;
        return button =>
        {
            window.OnGamepadPressed(window, button);
            Pump();
        };
    }

    [Theory]
    [InlineData(960)]
    [InlineData(600)]
    public void AController_ReachesEveryControl(double width) => WithWindow((window, vm) =>
    {
        window.Width = width;
        // With one page, because moving to another tab shows other tiles.
        vm.SelectedPage = vm.Pages[1];
        vm.DeletePageCommand.Execute(null);
        vm.SelectedTile = vm.Tiles[1];
        vm.MoveEarlierCommand.Execute(null);
        Pump();
        var press = UseGamepad(window, []);
        press(GamepadButtons.Down);
        Assert.Same(Container(window, "TileList", vm.SelectedTile!), Keyboard.FocusedElement);

        // Tries every direction from every control it gets to.
        var reached = new HashSet<object> { Keyboard.FocusedElement };
        var queue = new Queue<IInputElement>(reached.Cast<IInputElement>());
        while (queue.TryDequeue(out var from))
        {
            foreach (var direction in new[] { GamepadButtons.Up, GamepadButtons.Down, GamepadButtons.Left, GamepadButtons.Right })
            {
                from.Focus();
                // Within the text, a direction moves the cursor.
                if (from is TextBox box) box.CaretIndex = direction == GamepadButtons.Left ? 0 : box.Text.Length;
                press(direction);
                if (reached.Add(Keyboard.FocusedElement)) queue.Enqueue(Keyboard.FocusedElement);
            }
        }

        var missed = FindAll<Control>(window).Where(c => c.IsVisible && c.IsEnabled && c.Focusable && c.IsTabStop &&
            c is ButtonBase or TextBoxBase or MenuItem or ListBoxItem && c.IsVisible && c.IsEnabled && !reached.Contains(c)).ToList();
        Assert.True(missed.Count == 0, string.Join(", ", missed));
        Assert.True(reached.Count >= 12, $"Only {reached.Count} controls");
    });

    [Fact]
    public void AController_EditsATileAndGoesBack() => WithWindow((window, vm) =>
    {
        window.Width = 600;
        Pump();
        var keys = new List<Key>();
        var press = UseGamepad(window, keys);
        Container(window, "TileList", vm.Tiles[0]).Focus();

        press(GamepadButtons.Right);
        Assert.Same(vm.Tiles[1], vm.SelectedTile);

        press(GamepadButtons.A);
        Assert.True(vm.ShowsPanel);
        Assert.Same(window.FindName("NameField"), Keyboard.FocusedElement);
        press(GamepadButtons.Down);
        Assert.NotSame(window.FindName("NameField"), Keyboard.FocusedElement);

        press(GamepadButtons.B);
        Assert.Equal([Key.Escape], keys);
        vm.ClosePanelCommand.Execute(null);
        press(GamepadButtons.RightShoulder);
        Assert.Same(vm.Pages[1], vm.SelectedPage);
        Assert.Same(Container(window, "PageList", vm.Pages[1]), Keyboard.FocusedElement);
        press(GamepadButtons.View);
        Assert.False(window.IsVisible);
    });

    // Prevents: tiles and tabs that are scrolled out of view being skipped, because a button beside them is nearer.
    [Theory]
    [InlineData(960, 640)]
    [InlineData(600, 640)]
    [InlineData(600, 400)]
    public void AController_GoesThroughLongPagesAndManyTabs(double width, double height) => WithWindow((window, vm) =>
    {
        (window.Width, window.Height) = (width, height);
        for (var i = 0; i < 12; i++)
            vm.DuplicatePageCommand.Execute(null);
        vm.SelectedPage = vm.Pages[0];
        for (var i = 0; i < 40; i++)
            vm.AddExeCommand.Execute(null);
        vm.ClosePanelCommand.Execute(null);
        vm.Gap = 16;
        vm.SelectedTile = vm.Tiles[0];
        Pump();
        var press = UseGamepad(window, []);
        Container(window, "TileList", vm.Tiles[0]).Focus();

        var rows = vm.Tiles.Select(t => t.Y).Distinct().Order().ToList();
        // The first tile is two rows high.
        rows.RemoveAt(1);
        Assert.Equal(rows, Walk(GamepadButtons.Down));
        Assert.Equal(rows.AsEnumerable().Reverse(), Walk(GamepadButtons.Up));

        press(GamepadButtons.Up);
        Assert.Same(Container(window, "PageList", vm.Pages[0]), Keyboard.FocusedElement);
        for (var i = 1; i < vm.Pages.Count; i++)
        {
            press(GamepadButtons.Right);
            Assert.Same(vm.Pages[i], vm.SelectedPage);
        }

        // The rows it stops at until it leaves the tiles.
        List<double> Walk(GamepadButtons direction)
        {
            var visited = new List<double>();
            while (Keyboard.FocusedElement is ListBoxItem { DataContext: TileViewModel tile } && visited.DefaultIfEmpty(-1).Last() != tile.Y)
            {
                visited.Add(tile.Y);
                if (tile.Y == (direction == GamepadButtons.Down ? rows[^1] : rows[0])) break;
                press(direction);
            }
            return visited;
        }
    });

    // Prevents: holding Down in the fields of one item ending in those of another.
    [Fact]
    public void AController_StaysInThePanelAtItsEnd() => WithWindow((window, vm) =>
    {
        for (var i = 0; i < 40; i++)
            vm.AddExeCommand.Execute(null);
        vm.SelectedTile = vm.Tiles[1];
        Pump();
        var press = UseGamepad(window, []);
        ((UIElement)window.FindName("NameField")).Focus();

        for (var i = 0; i < 12; i++)
            press(GamepadButtons.Down);

        Assert.Same(vm.Tiles[1], vm.SelectedTile);
        Assert.IsType<ToggleButton>(Keyboard.FocusedElement);
        press(GamepadButtons.Left);
        Assert.IsType<ListBoxItem>(Keyboard.FocusedElement);
    });

    [Fact]
    public void AController_PassesTheTabsWithoutSwitchingThePage() => WithWindow((window, vm) =>
    {
        var press = UseGamepad(window, []);
        var tile = Container(window, "TileList", vm.Tiles[0]);
        // The tab of the other page is the one above it.
        var other = Container(window, "PageList", vm.Pages[1]);
        Assert.True(MiddleOf(tile, window).X > other.TranslatePoint(new Point(), window).X);
        tile.Focus();

        press(GamepadButtons.Up);
        Assert.Same(Container(window, "PageList", vm.Pages[0]), Keyboard.FocusedElement);
        Assert.Same(vm.Pages[0], vm.SelectedPage);
        press(GamepadButtons.Up);
        Assert.Same(window.FindName("SettingsButton"), Keyboard.FocusedElement);
        press(GamepadButtons.Down);
        Assert.Same(window.FindName("PageOptionsButton"), Keyboard.FocusedElement);
        // Over "+ Add page".
        press(GamepadButtons.Left);
        press(GamepadButtons.Left);
        Assert.Same(Container(window, "PageList", vm.Pages[0]), Keyboard.FocusedElement);
        press(GamepadButtons.Right);
        Assert.Same(vm.Pages[1], vm.SelectedPage);
    });

    [Fact]
    public void AController_OpensMenusAndMovesInThem() => WithWindow((window, vm) =>
    {
        var keys = new List<Key>();
        var press = UseGamepad(window, keys);
        var menu = FindAll<MenuItem>(window).First(m => m.IsVisible);
        menu.Focus();

        press(GamepadButtons.A);
        menu.IsSubmenuOpen = true;
        Pump();
        press(GamepadButtons.Down);
        press(GamepadButtons.A);
        press(GamepadButtons.B);
        menu.IsSubmenuOpen = false;

        Assert.Equal([Key.Enter, Key.Down, Key.Enter, Key.Escape], keys);
    });

    [Fact]
    public void ADirection_ChangesASliderAndMovesInText() => WithWindow((window, vm) =>
    {
        var keys = new List<Key>();
        var press = UseGamepad(window, keys);
        vm.IsSettingsOpen = true;
        Pump();
        var slider = FindAll<Slider>(window).First();
        slider.Focus();
        press(GamepadButtons.Right);
        Assert.Equal([Key.Right], keys);
        press(GamepadButtons.Down);
        Assert.Same(FindAll<Slider>(window).Last(), Keyboard.FocusedElement);
        Assert.True(vm.IsSettingsOpen);

        vm.SelectedTile = vm.Tiles[0];
        Pump();
        var name = (TextBox)window.FindName("NameField");
        name.Focus();
        name.CaretIndex = 1;
        press(GamepadButtons.Left);
        Assert.Equal([Key.Right, Key.Left], keys);
        // At the end of the text, it leaves the field.
        name.CaretIndex = 0;
        press(GamepadButtons.Left);
        Assert.Equal(2, keys.Count);
        Assert.IsType<ListBoxItem>(Keyboard.FocusedElement);
    });

    [Fact]
    public void TheOnScreenKeyboard_LeavesTheFocusedFieldInView() => WithWindow((window, vm) =>
    {
        (window.Width, window.Height) = (640, 400);
        vm.SelectedTile = vm.Tiles[0];
        vm.EditItemCommand.Execute(null);
        FindAll<Expander>(window).Single().IsExpanded = true;
        Pump();
        var content = (FrameworkElement)window.Content;
        var height = content.ActualHeight;
        var field = FindAll<TextBox>(window).Last(b => b.IsVisible);
        field.Focus();
        var top = content.PointToScreen(new Point(0, 200));

        window.MakeRoomForKeyboard(new Rect(top.X - 100, top.Y, 2000, 1000));
        Pump();
        Assert.Equal(200, content.ActualHeight, 1);
        Assert.InRange(MiddleOf(field, content).Y, 0, 200);

        // The space left stays the same when it is reported again, also before the window was laid out.
        window.MakeRoomForKeyboard(new Rect(top.X - 100, top.Y - 20, 2000, 1000));
        window.MakeRoomForKeyboard(new Rect(top.X - 100, top.Y, 2000, 1000));
        Pump();
        Assert.Equal(200, content.ActualHeight, 1);

        // Too low on the screen to show anything above the keyboard.
        var from = window.Top;
        window.MakeRoomForKeyboard(new Rect(top.X - 100, top.Y - 180, 2000, 1000));
        Pump();
        Assert.Equal(from - 100, window.Top, 1);
        Assert.Equal(120, content.ActualHeight, 1);

        window.MakeRoomForKeyboard(Rect.Empty);
        Pump();
        Assert.Equal(height, content.ActualHeight, 1);
        Assert.True(((UIElement)window.FindName("SettingsButton")).IsVisible);
    });

    [Fact]
    public void UndoDuringAResize_EndsIt() => WithWindow((window, vm) =>
    {
        var tile = vm.SelectedTile = vm.Tiles[1];
        vm.ResizeCommand.Execute(TileSize.Wide);
        Pump();
        var handle = Assert.Single(FindAll<Thumb>((ListBox)window.FindName("TileList")), t => t.IsVisible);

        handle.RaiseEvent(new DragStartedEventArgs(0, 0));
        Assert.Same(tile, vm.GestureTile);
        vm.UndoCommand.Execute(null);
        handle.RaiseEvent(new DragDeltaEventArgs(1, 1));
        handle.RaiseEvent(new DragCompletedEventArgs(1, 1, canceled: false));

        Assert.Equal(TileSize.Small, tile.Size);
        Assert.False(vm.IsDirty);
        Assert.True(vm.RedoCommand.CanExecute(null));
    });

    [Fact]
    public void OpeningTheSettings_ShowsThemWithoutChangingThem() => WithWindow((window, vm) =>
    {
        vm.IsSettingsOpen = true;
        Pump();
        // A slider that gets its value before its range would clamp it, and could write that back.
        Assert.Equal([80.0, 8.0], FindAll<Slider>(window).Select(s => s.Value));
        Assert.False(vm.IsDirty);

        vm.CellSize = 120;
        Pump();
        Assert.Contains(FindAll<TextBlock>(window), t => t.IsVisible && t.Text == "120 px");
        Assert.Contains(FindAll<TextBlock>(window), t => t.IsVisible && t.Text == vm.ColumnsShown);
        Assert.EndsWith("3", vm.ColumnsShown);
    });

    [Fact]
    public void PressingAndReleasingASlider_SeparatesUndoSteps() => WithWindow((window, vm) =>
    {
        vm.IsSettingsOpen = true;
        Pump();
        var slider = FindAll<Slider>(window).First();
        vm.CellSize = 83;
        RaiseMouse(slider, Mouse.PreviewMouseDownEvent);
        vm.CellSize = 100;
        RaiseMouse(slider, Mouse.PreviewMouseUpEvent);
        vm.CellSize = 110;

        vm.UndoCommand.Execute(null);
        Assert.Equal(100, vm.CellSize);
        vm.UndoCommand.Execute(null);
        Assert.Equal(83, vm.CellSize);
    });

    [Fact]
    public void MoveToPageMenus_ListTheOtherPagesAndMoveTheTile() => WithWindow((window, vm) =>
    {
        vm.SelectedPage = vm.Pages[1];
        vm.RenamePageCommand.Execute(null);
        vm.SelectedPage.RenameText = "My_Games";
        vm.CommitRename();
        vm.SelectedPage = vm.Pages[0];
        vm.SelectedTile = vm.Tiles[0];
        Pump();
        var menu = FindAll<MenuItem>(window).Single(m => m.IsVisible && m.Items.OfType<PageViewModel>().Any());
        menu.IsSubmenuOpen = true;
        Pump();

        var target = (MenuItem)menu.ItemContainerGenerator.ContainerFromIndex(0);
        // Shown as it is, not with the underscore taken for an access key.
        Assert.Contains(FindAll<TextBlock>(target), t => t.Text == "My_Games");
        Assert.Empty(FindAll<AccessText>(target));
        target.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        menu.IsSubmenuOpen = false;

        Assert.Equal(["b"], vm.Tiles.Select(t => t.Id));
        Assert.Equal("1", vm.Pages[1].ItemCountText.Split(' ')[0]);
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AddingOrDeletingAPage_HighlightsThePageShown(bool add) => WithWindow((window, vm) =>
    {
        vm.ConfirmAction = (_, _) => true;
        (add ? vm.AddPageCommand : vm.DeletePageCommand).Execute(null);
        Pump();

        Assert.True(Container(window, "PageList", vm.SelectedPage!).IsSelected);
        Assert.Equal(add ? 1 : 0, FindAll<TextBox>((ListBox)window.FindName("PageList")).Count(b => b.IsVisible));
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void EveryControl_HasANameForScreenReaders(bool tileSelected) => WithWindow((window, vm) =>
    {
        if (tileSelected) vm.SelectedTile = vm.Tiles[0];
        else vm.IsSettingsOpen = true;
        FindAll<Expander>(window).Single().IsExpanded = true;
        vm.RenameCommand.Execute(null);
        if (tileSelected) vm.SetExePath(vm.Tiles[0], "Suggested.exe");
        Pump();

        AssertNamed(window, c => c.IsVisible, tileSelected ? 22 : 20);
    });

    [Fact]
    public void TheAppPicker_HasNamesForScreenReaders() => WpfThread.Run(() =>
    {
        // Not shown, because it would list the apps on this computer.
        var picker = new StoreAppPickerWindow();
        ((ListView)picker.FindName("AppList")).Items.Add(new PickerEntry("App", "Aumid", null));
        var content = (FrameworkElement)picker.Content;
        content.Measure(new Size(400, 500));
        content.Arrange(new Rect(0, 0, 400, 500));
        Pump();

        AssertNamed(content, _ => true, 5);
        picker.Close();
    });

    private static void AssertNamed(DependencyObject root, Func<Control, bool> include, int atLeast)
    {
        var controls = FindAll<Control>(root).Where(c =>
            c is ButtonBase or TextBoxBase or RangeBase or Selector or ListBoxItem or Thumb or MenuItem or ScrollViewer { Focusable: true } &&
            include(c) && c is not ScrollBar &&
            // Parts of a named control, such as a slider's thumb, are not separate controls. Our own templates name theirs.
            (c.TemplatedParent == null || c.Name is "RenameBox" or "ResizeHandle")).ToList();
        Assert.True(controls.Count >= atLeast, $"Only {controls.Count} controls found.");
        foreach (var control in controls)
        {
            var name = UIElementAutomationPeer.CreatePeerForElement(control).GetName();
            // Without a name, an icon button falls back to its icon character and an item to its type name.
            Assert.True(name.Any(char.IsLetterOrDigit) && !name.StartsWith("LaunchDeck."),
                $"{control.GetType().Name} {control.Name} is named \"{name}\"");
        }
    }

    [Fact]
    public void TabOrder_FollowsThePanes() => WithWindow((window, vm) =>
    {
        vm.SelectedTile = vm.Tiles[0];
        Pump();

        Assert.Equal(
        [
            "Pages", vm.Pages[0].AutomationName, "+ Add page", "Page options", vm.Tiles[0].AutomationName, "+ Add item",
            // "Move earlier" is off for the first tile, and undo, redo and save while there is no change.
            "Name", "Program file", "Browse Program file", "Small (1 × 1)", "Wide (2 × 1)", "Large (2 × 2)",
            "Move later", "Move to page", "Delete", "More options", "Layout"
        ], GetTabOrder(window));

        window.Width = 600;
        Pump();
        Assert.Equal(
        [
            "Pages", vm.Pages[0].AutomationName, "+ Add page", "Page options", vm.Tiles[0].AutomationName, "+ Add item",
            "Edit", "Move later", "Delete", "Layout"
        ], GetTabOrder(window));
    });

    private static List<string> GetTabOrder(Window window)
    {
        ((UIElement)window.FindName("PageList")).Focus();
        var visited = new List<string>();
        for (var i = 0; i < 40; i++)
        {
            var focused = (UIElement)Keyboard.FocusedElement;
            var name = UIElementAutomationPeer.CreatePeerForElement(focused).GetName();
            var help = AutomationProperties.GetHelpText(focused);
            // Name alone can't tell the two Browse buttons apart.
            if (focused is Button && help.Length > 0) name += $" {help}";
            if (visited.Contains(name)) break;
            visited.Add(name);
            focused.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
        }
        return visited;
    }

    /// <summary>Undo is outside the panel, which looks after the focus on its own as well.</summary>
    [Fact]
    public void AButtonThatTurnsItselfOff_PassesTheFocusOn() => WithWindow((window, vm) =>
    {
        vm.SelectedTile = vm.Tiles[1];
        vm.MoveEarlierCommand.Execute(null);
        Pump();
        var button = (Button)window.FindName("UndoButton");
        button.Focus();
        Assert.Same(button, Keyboard.FocusedElement);

        vm.UndoCommand.Execute(null);
        CommandManager.InvalidateRequerySuggested();
        Pump();

        Assert.False(button.IsEnabled);
        Assert.Same(Container(window, "TileList", vm.SelectedTile), Keyboard.FocusedElement);
    });

    [Fact]
    public void ATileReachedWithTab_RespondsToKeysAndEscapeDeselectsIt() => WithWindow((window, vm) =>
    {
        var container = Container(window, "TileList", vm.Tiles[1]);
        container.Focus();
        Assert.False(vm.HasSelection);

        Press(container, Key.Left);
        Assert.Same(vm.Tiles[1], vm.SelectedTile);
        Pump();
        Press(container, Key.Escape);
        Pump();
        Assert.False(vm.HasSelection);
        Assert.Same(container, Keyboard.FocusedElement);

        // Opening and closing the menu, saving and undo all return the focus this way.
        ((ListBox)window.FindName("TileList")).ContextMenu!.RaiseEvent(new RoutedEventArgs(ContextMenu.ClosedEvent));
        Pump();
        Assert.Same(container, Keyboard.FocusedElement);

        Press(container, Key.F2);
        Assert.True(vm.Tiles[1].IsRenaming);
        Assert.Same(vm.Tiles[1], vm.SelectedTile);
        Press(container, Key.Escape);
    });

    [Fact]
    public void TheMenuKey_SelectsATileThatOnlyHasTheFocus() => WithWindow((window, vm) =>
    {
        var container = Container(window, "TileList", vm.Tiles[1]);
        container.Focus();
        Assert.False(vm.HasSelection);

        // WPF raises this before it shows the menu, but only WPF can create its arguments.
        var opening = (RoutedEventArgs)Activator.CreateInstance(
            typeof(ContextMenuEventArgs), BindingFlags.Instance | BindingFlags.NonPublic, null, [container, true], null)!;
        container.RaiseEvent(opening);

        Assert.Same(vm.Tiles[1], vm.SelectedTile);
    });

    [Fact]
    public void UndoingAnItemAwayFromItsPageMenu_PassesTheFocusOn() => WithWindow((window, vm) =>
    {
        vm.AddExeCommand.Execute(null);
        Pump();
        var menu = FindAll<MenuItem>(window).Single(m => Equals(m.Header, Strings.Get("MoveToPage")));
        menu.Focus();
        Assert.Same(menu, Keyboard.FocusedElement);

        PressWithCtrl(menu, Key.Z);
        Pump();
        Assert.False(vm.HasSelection);
        Assert.Same(Container(window, "PageList", vm.SelectedPage!), Keyboard.FocusedElement);
    });

    [DllImport("user32.dll")]
    private static extern bool SetKeyboardState(byte[] keys);

    private static void PressWithCtrl(UIElement target, Key key)
    {
        var keys = new byte[256];
        keys[KeyInterop.VirtualKeyFromKey(Key.LeftCtrl)] = 0x80;
        SetKeyboardState(keys);
        try
        {
            Press(target, key);
        }
        finally
        {
            SetKeyboardState(new byte[256]);
        }
    }

    private static void Press(UIElement target, Key key) => target.RaiseEvent(
        new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(target)!, 0, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent });

    [Fact]
    public void HidingTheFocusedField_PassesTheFocusOn() => WithWindow((window, vm) =>
    {
        vm.AddExeCommand.Execute(null);
        Pump();
        ((UIElement)window.FindName("NameField")).Focus();

        vm.UndoCommand.Execute(null);
        Pump();

        Assert.False(vm.HasSelection);
        Assert.Same(Container(window, "PageList", vm.SelectedPage!), Keyboard.FocusedElement);
    });

    [Fact]
    public void AddingAnItem_FocusesIt() => WithWindow((window, vm) =>
    {
        vm.SelectedTile = vm.Tiles[0];
        Container(window, "TileList", vm.Tiles[0]).Focus();

        vm.AddUrlCommand.Execute(null);
        Pump();

        Assert.Same(vm.Tiles[^1], vm.SelectedTile);
        Assert.Same(Container(window, "TileList", vm.SelectedTile!), Keyboard.FocusedElement);
    });

    [Fact]
    public void RenamingASmallTile_ShowsAShortName() => WithWindow((window, vm) =>
    {
        var tile = vm.Tiles[1];
        Assert.Equal(TileSize.Small, tile.Size);
        var container = Container(window, "TileList", tile);
        container.Focus();
        Press(container, Key.F2);
        tile.RenameText = "Hosts file";
        Pump();

        // While it has the focus, which is when the standard box shows its clear button.
        var box = FindAll<TextBox>(container).Single();
        Assert.Same(box, Keyboard.FocusedElement);
        Assert.True(box.ExtentWidth > 0);
        Assert.InRange(box.ExtentWidth, 0, box.ViewportWidth);
        Assert.InRange(box.ExtentHeight, 0, box.ViewportHeight);

        // The old name would show above the box on a larger tile.
        var label = FindAll<TextBlock>(container).Single(t => t.Text == tile.Name);
        Assert.Equal(0, label.Opacity);
        Press(box, Key.Escape);
        Assert.Equal(1, label.Opacity);
    });

    [Fact]
    public void DeletingAPage_FocusesTheNextOne() => WithWindow((window, vm) =>
    {
        vm.ConfirmAction = (_, _) => true;
        ((UIElement)window.FindName("TileList")).Focus();

        vm.DeletePageCommand.Execute(null);
        Pump();

        Assert.Same(Container(window, "PageList", vm.SelectedPage!), Keyboard.FocusedElement);
    });

    [Fact]
    public void ADialog_StartsOnItsMainButtonAndCancelsOnTheLast() => WithWindow((window, _) =>
        WithDialog(window, "Message", MessageBoxButton.YesNoCancel, dialog =>
        {
            var buttons = FindAll<Button>(dialog).Where(b => b.TemplatedParent == null).ToList();
            Assert.Equal([true, false, false], buttons.Select(b => b.IsDefault));
            Assert.Equal([false, false, true], buttons.Select(b => b.IsCancel));
            Assert.Same(buttons[0], Keyboard.FocusedElement);
            Assert.Equal(("Title", "Message"), (dialog.Title, AutomationProperties.GetHelpText(dialog)));
        }));

    [Theory]
    [InlineData("{0}\n\nSave anyway?", MessageBoxButton.YesNo)]
    [InlineData("It could not be read.\n\n{0}", MessageBoxButton.OK)]
    [InlineData("{0}", MessageBoxButton.YesNo)]
    public void ALongDialog_FitsAndScrollsWithTheKeys(string format, MessageBoxButton buttons) => WithWindow((window, _) =>
        WithDialog(window, string.Format(format, string.Join("\n", Enumerable.Repeat("Problem", 100))), buttons, dialog =>
        {
            Assert.InRange(dialog.ActualHeight, 0, 500);
            var button = FindAll<Button>(dialog).First(b => b.IsDefault);
            Assert.InRange(button.TranslatePoint(new Point(), dialog).Y, 0, dialog.ActualHeight - button.ActualHeight);
            if (format.EndsWith("Save anyway?"))
            {
                var question = FindAll<TextBlock>(dialog).Single(t => t.Text == "Save anyway?");
                Assert.InRange(question.TranslatePoint(new Point(), dialog).Y, 0, dialog.ActualHeight - question.ActualHeight);
            }

            var details = (ScrollViewer)dialog.FindName("Details");
            var keys = new List<Key>();
            window.PressKey = keys.Add;
            window.OnGamepadPressed(dialog, GamepadButtons.Down);
            Assert.Equal([Key.Down], keys);
            Press((UIElement)Keyboard.FocusedElement, Key.End);
            details.UpdateLayout();
            Assert.True(details.VerticalOffset > 0);
            Assert.Equal(details.ScrollableHeight, details.VerticalOffset);
        }));

    [Fact]
    public void ALongDialog_FitsOnASmallScreen() => WithWindow((window, _) =>
    {
        window.Height = 352;
        Pump();
        var details = string.Join("\n", Enumerable.Repeat("Problem", 100));
        WithDialog(window, $"{details}\n\nSave anyway?", MessageBoxButton.YesNo,
            dialog => Assert.InRange(dialog.ActualHeight, 200, 352));
    });

    private static void WithDialog(Window owner, string message, MessageBoxButton buttons, Action<Window> test)
    {
        // Runs while the dialog waits for an answer.
        owner.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
        {
            var dialog = owner.OwnedWindows[0];
            try
            {
                test(dialog!);
            }
            finally
            {
                dialog!.Close();
            }
        });
        Assert.Equal(MessageBoxResult.None, MessageDialog.Show(owner, message, "Title", buttons));
    }

    [Fact]
    public void AFullPage_IsDrawnAgainWithinTheBudget() => WithWindow((window, vm) =>
    {
        while (vm.Tiles.Count < 100)
            vm.AddExeCommand.Execute(null);
        Pump();

        var best = TimeSpan.MaxValue;
        for (var i = 0; i < 5; i++)
        {
            var started = Stopwatch.GetTimestamp();
            vm.CellSize = 90 + i;
            Pump();
            // The best run, so that a busy build machine doesn't fail the test.
            best = TimeSpan.FromTicks(Math.Min(best.Ticks, Stopwatch.GetElapsedTime(started).Ticks));
        }

        Assert.True(best < TimeSpan.FromMilliseconds(250), $"Took {best.TotalMilliseconds:0} ms");
    });

    [Fact]
    public void AddingAPageToALongList_ScrollsToItsNameBox() => WithWindow((window, vm) =>
    {
        for (var i = 0; i < 30; i++)
            vm.DuplicatePageCommand.Execute(null);
        vm.SelectedPage = vm.Pages[0];
        Pump();
        var button = FindAll<Button>(window).Single(b => b.Command == vm.AddPageCommand);
        ((IInvokeProvider)new ButtonAutomationPeer(button)).Invoke();
        Pump();

        var list = (ListBox)window.FindName("PageList");
        var box = Assert.Single(FindAll<TextBox>(list), b => b.IsVisible);
        Assert.Same(vm.Pages[^1], box.DataContext);
        Assert.InRange(box.TranslatePoint(new Point(), list).X, 0, list.ActualWidth - box.ActualWidth + 0.5);
    });

    [Fact]
    public void MakingTheWindowNarrower_KeepsTheTabOfThePageShownInView() => WithWindow((window, vm) =>
    {
        for (var i = 0; i < 6; i++)
            vm.DuplicatePageCommand.Execute(null);
        vm.SelectedPage = vm.Pages[^1];
        Pump();

        window.Width = window.MinWidth;
        Pump();

        var list = (ListBox)window.FindName("PageList");
        var tab = Container(window, "PageList", vm.SelectedPage!);
        Assert.InRange(tab.TranslatePoint(new Point(), list).X, 0, list.ActualWidth - tab.ActualWidth + 0.5);
    });

    [Fact]
    public void AddingToALongPage_ScrollsToTheNewTile() => WithWindow((window, vm) =>
    {
        for (var i = 0; i < 60; i++)
            vm.AddExeCommand.Execute(null);
        Pump();

        var scroller = (ScrollViewer)window.FindName("PreviewScroller");
        var top = Container(window, "TileList", vm.SelectedTile!).TranslatePoint(new Point(), scroller).Y;
        Assert.InRange(top, 0, scroller.ViewportHeight);
    });

    [Fact]
    public void AtTheMinimumSize_NoButtonIsCutOff() => WithWindow((window, vm) =>
    {
        window.Width = window.MinWidth;
        window.Height = window.MinHeight;
        vm.SelectedTile = vm.Tiles[1];
        CheckButtons(8);
        vm.EditItemCommand.Execute(null);
        CheckButtons(8);
        vm.IsSettingsOpen = true;
        CheckButtons(4);

        void CheckButtons(int atLeast)
        {
            Pump();
            var root = (FrameworkElement)window.Content;
            var buttons = FindAll<ButtonBase>(root).Where(b => b.IsVisible && b.TemplatedParent == null).ToList();
            Assert.True(buttons.Count >= atLeast, $"Only {buttons.Count} buttons found.");
            foreach (var button in buttons)
            {
                var bounds = button.TransformToAncestor(root).TransformBounds(new Rect(button.RenderSize));
                Assert.True(bounds.Left >= 0 && bounds.Right <= root.ActualWidth, $"{button.Content} is cut off");
            }
        }
    });

    // Prevents: a small screen where neither the tiles nor the fields have enough room.
    [Fact]
    public void ANarrowWindow_ShowsThePreviewOrThePanel() => WithWindow((window, vm) =>
    {
        var preview = (UIElement)window.FindName("PreviewScroller");
        var name = (UIElement)window.FindName("NameField");
        var edit = (Button)window.FindName("EditItemButton");
        vm.SelectedTile = vm.Tiles[0];
        Pump();
        Assert.True(preview.IsVisible && name.IsVisible && !edit.IsVisible);

        window.Width = 600;
        Pump();
        Assert.True(preview.IsVisible && !name.IsVisible && edit.IsVisible);

        Click(edit);
        Assert.True(!preview.IsVisible && name.IsVisible);
        Assert.Same(window.FindName("ClosePanelButton"), Keyboard.FocusedElement);

        Click((Button)window.FindName("ClosePanelButton"));
        Assert.True(preview.IsVisible && !name.IsVisible);
        // Still selected, and ready for the keyboard.
        Assert.Same(vm.Tiles[0], vm.SelectedTile);
        Assert.Same(Container(window, "TileList", vm.Tiles[0]), Keyboard.FocusedElement);

        window.Width = 960;
        Pump();
        Assert.True(preview.IsVisible && name.IsVisible);
    });

    // Prevents: tiles that scroll between pressing and releasing the mouse, which drops them somewhere else.
    [Fact]
    public void SelectingATileInANarrowWindow_KeepsTheTilesInPlace() => WithWindow((window, vm) =>
    {
        (window.Width, window.Height) = (640, 360);
        Pump();
        var scroller = (ScrollViewer)window.FindName("PreviewScroller");
        var height = scroller.ViewportHeight;
        Assert.InRange(height, 100, 300);

        vm.SelectedTile = vm.Tiles[1];
        Pump();

        Assert.True(((UIElement)window.FindName("EditItemButton")).IsVisible);
        Assert.Equal(height, scroller.ViewportHeight);
    });

    [Fact]
    public void DeletingInANarrowWindow_GoesBackToThePreview() => WithWindow((window, vm) =>
    {
        window.Width = 600;
        vm.SelectedTile = vm.Tiles[0];
        vm.EditItemCommand.Execute(null);
        Pump();
        Assert.True(vm.ShowsPanel);
        ((UIElement)window.FindName("ClosePanelButton")).Focus();

        vm.DeleteCommand.Execute(null);
        Pump();

        Assert.True(vm.ShowsPreview);
        Assert.Same(Container(window, "TileList", vm.SelectedTile!), Keyboard.FocusedElement);
    });

    // Prevents: typing into another item's fields, because the panel stayed open on the one selected before.
    [Fact]
    public void UndoingAnAddInANarrowWindow_GoesBackToThePreview() => WithWindow((window, vm) =>
    {
        window.Width = 600;
        vm.SelectedTile = vm.Tiles[0];
        vm.AddExeCommand.Execute(null);
        Pump();
        Assert.True(vm.ShowsPanel);

        vm.UndoCommand.Execute(null);
        Pump();

        Assert.Same(vm.Tiles[0], vm.SelectedTile);
        Assert.True(vm.ShowsPreview);
    });

    // Prevents: "Add item" far away from the tiles, or out of view below a long page.
    [Theory]
    [InlineData(960)]
    [InlineData(600)]
    public void AddItem_IsRightBelowTheTiles(double width) => WithWindow((window, vm) =>
    {
        window.Width = width;
        Pump();
        var root = (FrameworkElement)window.Content;
        var add = (FrameworkElement)window.FindName("AddItemMenu");
        var page = (FrameworkElement)window.FindName("PreviewSurface");
        var gap = add.TranslatePoint(new Point(), root).Y - page.TranslatePoint(new Point(0, page.ActualHeight), root).Y;
        Assert.InRange(gap, 0, 32);

        for (var i = 0; i < 60; i++)
            vm.AddExeCommand.Execute(null);
        vm.ClosePanelCommand.Execute(null);
        Pump();
        Assert.True(((ScrollViewer)window.FindName("PreviewScroller")).ScrollableHeight > 0);
        Assert.InRange(add.TranslatePoint(new Point(0, add.ActualHeight), root).Y, 0, root.ActualHeight);
    });

    // Prevents: the standard menu style's own background winning, or the highlight spreading to other menus.
    [Fact]
    public void AddItem_IsHighlightedAndOtherMenusAreNot() => WithWindow((window, vm) =>
    {
        vm.SelectedTile = vm.Tiles[0];
        Pump();
        var add = (MenuItem)((Menu)window.FindName("AddItemMenu")).Items[0];
        var moveToPage = FindAll<MenuItem>(window).Single(m => Equals(m.Header, Strings.Get("MoveToPage")));

        Assert.Same(WindowsAccent.Fill, Fill(add));
        Assert.NotSame(WindowsAccent.Fill, Fill(moveToPage));

        add.IsSubmenuOpen = true;
        Pump();
        Assert.Same(WindowsAccent.FillHover, Fill(add));
        Assert.Equal(Colors.White, ((SolidColorBrush)((MenuItem)add.Items[0]).Foreground).Color);
        add.IsSubmenuOpen = false;

        static Brush Fill(MenuItem item) => ((Border)item.Template.FindName("Fill", item)).Background;
    });

    [Fact]
    public void DroppingATileBelowThePage_MovesItToTheEnd() => WithWindow((window, vm) =>
    {
        var root = (FrameworkElement)window.Content;
        var from = MiddleOf(Container(window, "TileList", vm.Tiles[0]), root);
        var finger = new RealFinger(root, from);
        Wait(500);
        finger.MoveTo(from + new Vector(20, 20));
        finger.MoveTo(new Point(from.X, root.ActualHeight - 30));
        finger.Lift();

        Assert.Equal(["b", "a"], vm.Tiles.Select(t => t.Id));
    });

    // Prevents: a press on a button selecting nothing, which then has no tile to act on.
    [Fact]
    public void PressingBesideTheTiles_SelectsNothing() => WithWindow((window, vm) =>
    {
        window.Width = 600;
        vm.SelectedTile = vm.Tiles[1];
        Pump();
        RaiseMouse((UIElement)window.FindName("EditItemButton"), Mouse.PreviewMouseDownEvent);
        Assert.True(vm.HasSelection);
        // Otherwise undoing the new item would not select the old one again.
        var add = (MenuItem)((Menu)window.FindName("AddItemMenu")).Items[0];
        RaiseMouse(add, Mouse.PreviewMouseDownEvent);
        Assert.True(vm.HasSelection);
        add.IsSubmenuOpen = true;
        Pump();
        var reached = false;
        var area = (UIElement)window.FindName("TileArea");
        area.PreviewMouseDown += (_, _) => reached = true;
        RaiseMouse((MenuItem)add.Items[0], Mouse.PreviewMouseDownEvent);
        add.IsSubmenuOpen = false;
        Assert.True(reached && vm.HasSelection);
        // A press on a button that is off arrives at what is around it.
        RaiseMouse((UIElement)window.FindName("ItemBar"), Mouse.PreviewMouseDownEvent);
        Assert.True(vm.HasSelection);
        RaiseMouse(Container(window, "TileList", vm.Tiles[1]), Mouse.PreviewMouseDownEvent);
        Assert.True(vm.HasSelection);

        RaiseMouse((UIElement)window.FindName("TileArea"), Mouse.PreviewMouseDownEvent);
        Assert.False(vm.HasSelection);

        vm.SelectedTile = vm.Tiles[1];
        RaiseMouse((UIElement)window.FindName("PreviewSurface"), Mouse.PreviewMouseDownEvent);
        Assert.False(vm.HasSelection);
    });

    // Prevents: a long translation pushing the buttons out of the window or onto a second line, which moves the tiles.
    [Theory]
    [InlineData("en")]
    [InlineData("de")]
    [InlineData("es")]
    [InlineData("fr")]
    [InlineData("ja")]
    [InlineData("pt-BR")]
    [InlineData("ru")]
    [InlineData("uk")]
    [InlineData("zh-Hans")]
    [InlineData("zh-Hant")]
    public void AtTheMinimumWidth_TheRowBelowTheTilesFitsInEveryLanguage(string language) => WithWindow((window, vm) =>
    {
        (window.Width, window.Height) = (window.MinWidth, window.MinHeight);
        Pump();
        var tiles = (ScrollViewer)window.FindName("PreviewScroller");
        var height = tiles.ViewportHeight;
        // Otherwise the tiles would not have to make room for a second line.
        Assert.True(tiles.ScrollableHeight > 0);

        vm.SelectedTile = vm.Tiles[1];
        Pump();

        Assert.Equal(height, tiles.ViewportHeight);
        var pane = (FrameworkElement)window.FindName("PreviewPane");
        var add = (FrameworkElement)window.FindName("AddItemMenu");
        var bar = (FrameworkElement)window.FindName("ItemBar");
        var buttons = FindAll<Button>(bar).Where(b => b.IsVisible).ToList();
        Assert.Equal(4, buttons.Count);
        Assert.Single(buttons.Select(b => b.TranslatePoint(new Point(), pane).Y).Distinct());
        Assert.True(add.TranslatePoint(new Point(add.ActualWidth, 0), pane).X <= buttons[0].TranslatePoint(new Point(), pane).X);
        Assert.True(buttons[3].TranslatePoint(new Point(buttons[3].ActualWidth, 0), pane).X <= pane.ActualWidth);
    }, language);

    // Prevents: the names of the widths and the widths themselves getting out of step.
    [Fact]
    public void TheWidgetWidth_IsChosenByNameAndNotSaved() => WithWindow((window, vm) =>
    {
        vm.IsSettingsOpen = true;
        Pump();
        var box = (ComboBox)window.FindName("WidthBox");
        Assert.Equal("Normal (400 px)", box.SelectedItem.ToString());

        box.SelectedIndex = 0;
        Pump();

        Assert.Equal(300, vm.WindowWidth);
        Assert.Equal("Narrowest (300 px)", box.SelectedItem.ToString());
        Assert.False(vm.IsDirty);
    });

    [Fact]
    public void AtTheSmallestSideBySideWidth_ThePreviewFits() => WithWindow((window, vm) =>
    {
        window.Width = EditorViewModel.SideBySideWidth;
        Pump();

        Assert.False(vm.IsNarrow);
        Assert.Equal(0, ((ScrollViewer)window.FindName("PreviewScroller")).ScrollableWidth);
    });

    [Theory]
    [InlineData("undo")]
    [InlineData("shrink")]
    [InlineData("grow")]
    public void HidingThePaneWithTheFocus_PassesTheFocusOn(string how) => WithWindow((window, vm) =>
    {
        window.Width = how == "shrink" ? 960 : 600;
        Pump();
        vm.AddExeCommand.Execute(null);
        Pump();
        var focused = (UIElement)window.FindName(how == "grow" ? "ClosePanelButton" : "NameField");
        focused.Focus();
        Assert.Same(focused, Keyboard.FocusedElement);

        if (how == "undo")
            PressWithCtrl(focused, Key.Z);
        else
            window.Width = how == "shrink" ? 600 : 960;
        Pump();

        Assert.IsType<ListBoxItem>(Keyboard.FocusedElement);
    });

    [Theory]
    [InlineData(600)]
    [InlineData(960)]
    public void Escape_ClosesTheSettings(double width) => WithWindow((window, vm) =>
    {
        window.Width = width;
        vm.IsSettingsOpen = true;
        Pump();
        var slider = FindAll<Slider>(window).First();
        slider.Focus();

        slider.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(slider)!, 0, Key.Escape)
            { RoutedEvent = Keyboard.KeyDownEvent });
        Pump();

        Assert.False(vm.IsSettingsOpen);
        Assert.False(slider.IsVisible);
        Assert.Same(window.FindName("SettingsButton"), Keyboard.FocusedElement);
    });

    [Fact]
    public void ThePageOptionsButton_OpensTheMenuOfThePageShown() => WithWindow((window, vm) =>
    {
        vm.SelectedPage = vm.Pages[1];
        Click((Button)window.FindName("PageOptionsButton"));
        var menu = ((ListBox)window.FindName("PageList")).ContextMenu!;

        Assert.True(menu.IsOpen);
        // The menu gets its commands from the list it belongs to.
        var duplicate = menu.Items.OfType<MenuItem>().Single(i => i.Command == vm.DuplicatePageCommand);
        Assert.True(duplicate.IsEnabled);
        menu.IsOpen = false;
        Pump();
    });

    private static void Click(Button button)
    {
        ((IInvokeProvider)new ButtonAutomationPeer(button)).Invoke();
        Pump();
    }

    /// <summary>Without it, touch only acts as a mouse in the installed editor, and a swipe moves tiles.</summary>
    [Fact]
    public void TheCompanion_UsesPointerInputForTouch()
    {
        var config = System.Xml.Linq.XDocument.Load(Path.Combine(TestFolder.Path, "LaunchDeck.Companion.exe.config"));

        Assert.Contains("Switch.System.Windows.Input.Stylus.EnablePointerSupport=true",
            config.Descendants("AppContextSwitchOverrides").Select(e => (string)e.Attribute("value")!));
    }

    [Theory]
    [InlineData(2736, 1776, 960, 640)]
    // A 2736x1824 screen at 300% scaling
    [InlineData(912, 560, 912, 560)]
    // A handheld's 1280x800 screen at 200% scaling
    [InlineData(640, 352, 640, 352)]
    // Smaller than the minimum size
    [InlineData(400, 300, 400, 300)]
    public void OnASmallScreen_TheWindowFits(double areaWidth, double areaHeight, double width, double height) =>
        WpfThread.Run(() =>
        {
            // Not shown, because Windows also limits it to the size of the test machine's screen.
            var window = new EditorWindow(Path.Combine(_dir, "config.json"), null);
            window.FitTo(new Size(areaWidth, areaHeight));

            Assert.Equal((width, height), (window.Width, window.Height));
            // A larger minimum size would win.
            Assert.True(window.MinWidth <= width && window.MinHeight <= height);
            window.Close();
        });

    private void WithWindow(Action<EditorWindow, EditorViewModel> test, string? language = null)
    {
        var path = Path.Combine(_dir, "config.json");
        File.WriteAllText(path, """
            {"schemaVersion":2,"defaultPageId":"home","pages":[
              {"id":"home","name":"Home","items":[
                {"id":"a","name":"A","path":"a.exe","columnSpan":2,"rowSpan":2},
                {"id":"b","name":"B","path":"b.exe"}]},
              {"id":"games","name":"Games","items":[]}]}
            """);

        WpfThread.Run(() =>
        {
            var originalLanguage = CultureInfo.CurrentUICulture;
            if (language != null) CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
            var bindingErrors = new BindingErrors();
            var window = new EditorWindow(path, null)
            {
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -10000,
                ShowActivated = false,
                ShowInTaskbar = false
            };
            try
            {
                window.Show();
                Pump();
                test(window, (EditorViewModel)window.DataContext);
                Assert.True(bindingErrors.Messages.Count == 0, string.Join("\n", bindingErrors.Messages.Take(3)));
            }
            finally
            {
                bindingErrors.Dispose();
                // Skip the unsaved changes prompt, which would wait for a click.
                ((EditorViewModel)window.DataContext).ConfirmAction = (_, _) => true;
                ((EditorViewModel)window.DataContext).TrySave();
                window.Close();
                CultureInfo.CurrentUICulture = originalLanguage;
            }
        });
    }

    private static ListBoxItem Container(Window window, string list, object item) =>
        (ListBoxItem)((ListBox)window.FindName(list)).ItemContainerGenerator.ContainerFromItem(item);

    private static void RaiseMouse(UIElement target, RoutedEvent routedEvent) =>
        target.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = routedEvent });

    /// <summary>Lets layout and binding work finish.</summary>
    private static void Pump() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

    private static IEnumerable<T> FindAll<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) yield return match;
            foreach (var nested in FindAll<T>(child)) yield return nested;
        }
    }
}
