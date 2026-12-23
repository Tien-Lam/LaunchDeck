using System.Windows.Input;
using System.Windows.Media;
using LaunchDeck.Companion.Editor;
using LaunchDeck.Shared;

namespace LaunchDeck.Tests;

/// <summary>What dragging, resizing, renaming and shortcuts do, without a window or a mouse.</summary>
public sealed class EditorGestureTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("launchdeck-gesture-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void Drag_ShowsExactlyWhatDroppingGives()
    {
        var vm = Open();
        var tile = Tile(vm, "a");

        vm.DragTo(tile, 1000, 1000);
        var preview = Places(vm);
        Assert.True(tile.IsDragged);
        Assert.False(vm.IsDirty);
        Assert.Equal(["a", "b", "c", "d"], vm.Tiles.Select(t => t.Id));

        vm.CommitGesture();

        Assert.Equal(preview, Places(vm));
        Assert.Equal(["b", "c", "d", "a"], vm.Tiles.Select(t => t.Id));
        Assert.False(tile.IsDragged);

        vm.UndoCommand.Execute(null);
        Assert.Equal(["a", "b", "c", "d"], vm.Tiles.Select(t => t.Id));
        Assert.False(vm.IsDirty);
    }

    [Fact]
    public void Drag_IsMeasuredAgainstTheOriginalPlaces()
    {
        var vm = Open();
        var tile = vm.SelectedTile = Tile(vm, "a");
        vm.ResizeCommand.Execute(TileSize.Large);

        for (var y = 5; y < vm.PreviewHeight; y += 20)
        {
            for (var x = 5; x < vm.PreviewWidth; x += 20)
            {
                vm.DragTo(tile, x, y);
                var first = Places(vm);
                // The tiles have moved, some from under the pointer. That must not change the result.
                vm.DragTo(tile, x + 1, y);
                Assert.Equal(first, Places(vm));
            }
        }
    }

    [Fact]
    public void Drag_CanceledOrDroppedOutside_ChangesNothing()
    {
        var vm = Open();
        var tile = Tile(vm, "a");
        var before = Places(vm);

        vm.DragTo(tile, 1000, 1000);
        vm.CancelGesture();
        Assert.Equal(before, Places(vm));

        vm.DragTo(tile, 1000, 1000);
        vm.DragOutside(tile);
        Assert.Equal(before, Places(vm));
        vm.CommitGesture();

        Assert.Equal(before, Places(vm));
        Assert.False(vm.IsDirty);
        Assert.False(vm.UndoCommand.CanExecute(null));
    }

    [Theory]
    [InlineData("page")]
    [InlineData("undo")]
    [InlineData("delete")]
    public void Drag_EndsWhenThePageChangesUnderIt(string change)
    {
        var vm = Open();
        vm.FocusLaunchedApps = false;
        var tile = vm.SelectedTile = Tile(vm, "a");
        vm.DragTo(tile, 1000, 1000);

        if (change == "page") vm.SelectedPage = vm.Pages[1];
        if (change == "undo") vm.UndoCommand.Execute(null);
        if (change == "delete") vm.DeleteCommand.Execute(null);

        Assert.Null(vm.GestureTile);
        Assert.False(tile.IsDragged);
        var after = Places(vm);
        vm.CommitGesture();
        Assert.Equal(after, Places(vm));
    }

    [Theory]
    [InlineData(80, 80, 1, 1)]
    [InlineData(123, 80, 1, 1)]
    [InlineData(125, 80, 2, 1)]
    [InlineData(168, 168, 2, 2)]
    [InlineData(5000, 5000, 4, 4)]
    [InlineData(-50, -50, 1, 1)]
    public void Resize_SnapsToTheNearestSupportedSize(double width, double height, int columns, int rows)
    {
        var vm = Open();
        var tile = Tile(vm, "a");

        vm.ResizeTo(tile, width, height);
        var preview = Places(vm);
        Assert.False(vm.IsDirty);
        vm.CommitGesture();

        Assert.Equal(new TileSize(columns, rows), tile.Size);
        Assert.Equal(preview, Places(vm));
        Assert.Equal(columns * rows > 1, vm.IsDirty);
    }

    [Fact]
    public void Resize_OnlyTheHeightOfANarrowedTile_KeepsItsStoredWidth()
    {
        // Six columns wide, but the 400px preview has room for four.
        var vm = Open("""{"schemaVersion":2,"layout":{"maxColumns":6},"pages":[{"name":"P","items":[{"id":"a","name":"A","columnSpan":6}]}]}""");
        var tile = vm.Tiles[0];

        vm.ResizeTo(tile, tile.Width, 2 * tile.Height);
        vm.CommitGesture();

        Assert.Equal(new TileSize(6, 2), tile.Size);
    }

    [Fact]
    public void SizeChoices_ResizeTheTileAndFollowIt()
    {
        var vm = Open();
        var tile = vm.SelectedTile = Tile(vm, "a");

        tile.IsLarge = true;
        // What the radio button that was on reports afterwards.
        tile.IsSmall = false;
        Assert.Equal(TileSize.Large, tile.Size);
        Assert.Same(tile, vm.SelectedTile);

        vm.ResizeCommand.Execute(TileSize.Wide);
        Assert.True(tile.IsWide);
        Assert.False(tile.IsLarge);
    }

    [Theory]
    [InlineData(Key.Left, ModifierKeys.Control, "b,a,c,d", 1, 1)]
    [InlineData(Key.Down, ModifierKeys.Control, "a,c,b,d", 1, 1)]
    [InlineData(Key.Right, ModifierKeys.Shift, "a,b,c,d", 2, 1)]
    [InlineData(Key.Down, ModifierKeys.Shift, "a,b,c,d", 1, 2)]
    [InlineData(Key.Up, ModifierKeys.Shift, "a,b,c,d", 1, 1)]
    [InlineData(Key.Delete, ModifierKeys.None, "a,c,d", 1, 1)]
    public void Shortcuts_ActOnTheFocusedTile(Key key, ModifierKeys modifiers, string order, int columns, int rows)
    {
        // Selected already, or only reached with Tab.
        foreach (var selected in new[] { "b", null })
        {
            var vm = Open();
            var tile = Tile(vm, "b");
            vm.SelectedTile = selected == null ? null : tile;

            vm.GetTileShortcut(tile, key, modifiers)!();

            Assert.Equal(order.Split(','), vm.Tiles.Select(t => t.Id));
            Assert.Equal(new TileSize(columns, rows), tile.Size);
        }
    }

    [Fact]
    public void PlainArrowKeys_AreLeftToTheList()
    {
        var vm = Open();
        var tile = vm.SelectedTile = Tile(vm, "b");

        Assert.Null(vm.GetTileShortcut(tile, Key.Left, ModifierKeys.None));
        Assert.Null(vm.GetTileShortcut(tile, Key.Tab, ModifierKeys.None));

        // With nothing selected yet, the first one selects the focused tile instead of its neighbor.
        vm.SelectedTile = null;
        vm.GetTileShortcut(tile, Key.Left, ModifierKeys.None)!();
        Assert.Same(tile, vm.SelectedTile);
    }

    [Theory]
    [InlineData("  New name ", "New name", true)]
    [InlineData("   ", "A", false)]
    [InlineData("A", "A", false)]
    [InlineData("B", "B", true)]
    public void Rename_TrimsAndIgnoresABlankName(string typed, string expected, bool dirty)
    {
        var vm = Open();
        var tile = vm.SelectedTile = Tile(vm, "a");
        vm.RenameCommand.Execute(null);
        Assert.Equal("A", tile.RenameText);

        tile.RenameText = typed;
        Assert.Equal("A", tile.Name);
        vm.CommitRename(tile);

        Assert.Equal((expected, false, dirty), (tile.Name, tile.IsRenaming, vm.IsDirty));
    }

    [Fact]
    public void Rename_Canceled_IsNotAppliedWhenTheBoxThenLosesFocus()
    {
        var vm = Open();
        var tile = vm.SelectedTile = Tile(vm, "a");
        vm.RenameCommand.Execute(null);
        tile.RenameText = "Unwanted";

        tile.EndRename();
        vm.CommitRename(tile);

        Assert.Equal("A", tile.Name);
        Assert.False(vm.IsDirty);
    }

    [Fact]
    public void ATypedUrl_NamesANewItemInOneUndoStep()
    {
        var vm = Open();
        vm.AddUrlCommand.Execute(null);
        var tile = vm.SelectedTile!;
        var placeholder = tile.Name;

        tile.Path = "https://www.exam";
        tile.Path = "https://www.example.com/page";
        Assert.Equal("example.com", tile.Name);
        Assert.False(tile.HasSuggestedName);

        // The editor chose that name, so it may replace it again.
        tile.Path = "https://other.test";
        Assert.Equal("other.test", tile.Name);

        vm.UndoCommand.Execute(null);
        Assert.Equal((placeholder, "https://"), (tile.Name, tile.Path));
    }

    [Fact]
    public void ASuggestion_ReplacesTheUsersNameOnlyWhenAccepted()
    {
        var vm = Open();
        vm.AddUrlCommand.Execute(null);
        var tile = vm.SelectedTile!;
        tile.Name = "Mine";

        tile.Path = "https://example.com";
        Assert.Equal("Mine", tile.Name);
        Assert.True(tile.HasSuggestedName);

        vm.UseSuggestedNameCommand.Execute(null);
        Assert.Equal("example.com", tile.Name);
        Assert.False(tile.HasSuggestedName);
    }

    [Fact]
    public void ThePickers_KeepANameTheUserChose()
    {
        var vm = Open();
        var named = Tile(vm, "a");
        vm.SetStoreApp(named, "Spotify", "Spotify!App");
        Assert.Equal(("A", @"shell:AppsFolder\Spotify!App", "Spotify"), (named.Name, named.Path, named.SuggestedName));

        vm.AddExeCommand.Execute(null);
        var added = vm.SelectedTile!;
        vm.SetExePath(added, @"C:\Missing\My Tool.exe");
        Assert.Equal("My Tool", added.Name);
    }

    [Fact]
    public void ANameTheUserTyped_IsKeptEvenIfTheEditorGaveItBefore()
    {
        var vm = Open();
        vm.AddUrlCommand.Execute(null);
        var tile = vm.SelectedTile!;
        tile.Path = "https://e.com";
        tile.Name = "Mine";
        tile.Name = "e.com";

        tile.Path = "https://f.com";

        Assert.Equal(("e.com", "f.com"), (tile.Name, tile.SuggestedName));
    }

    [Fact]
    public void UndoingATypedName_LetsTheEditorChooseItAgain()
    {
        var vm = Open();
        vm.AddUrlCommand.Execute(null);
        var tile = vm.SelectedTile!;
        tile.Name = "Mine";
        vm.UndoCommand.Execute(null);

        tile.Path = "https://e.com";

        Assert.Equal("e.com", tile.Name);
    }

    [Fact]
    public void ASuggestion_IsOnlyOfferedForThePathItCameFrom()
    {
        var vm = Open();
        var tile = vm.SelectedTile = Tile(vm, "a");
        vm.SetExePath(tile, @"C:\Missing\Foo.exe");
        Assert.True(tile.HasSuggestedName);

        vm.UndoCommand.Execute(null);
        Assert.False(tile.HasSuggestedName);
        vm.RedoCommand.Execute(null);
        Assert.Equal("Foo", tile.SuggestedName);
    }

    [Fact]
    public void ChoosingTheSameFileAgain_IsNotAChange()
    {
        var vm = Open();
        var tile = vm.SelectedTile = Tile(vm, "a");
        tile.Name = "Changed";
        vm.UndoCommand.Execute(null);

        vm.SetExePath(tile, tile.Path);

        Assert.False(vm.IsDirty);
        Assert.True(vm.RedoCommand.CanExecute(null));
    }

    [Fact]
    public void ChoosingTwoIcons_TakesTwoUndoSteps()
    {
        var vm = Open();
        var tile = vm.SelectedTile = Tile(vm, "a");
        vm.SetCustomIcon(tile, "1.png");
        vm.SetCustomIcon(tile, "2.png");

        vm.UndoCommand.Execute(null);

        Assert.Equal("1.png", tile.CustomIcon);
    }

    [Theory]
    [InlineData(LaunchItemType.Url, "https://WWW.Example.com:8080/x?y", "example.com")]
    [InlineData(LaunchItemType.Url, "https://", null)]
    [InlineData(LaunchItemType.Url, "https://www.", null)]
    [InlineData(LaunchItemType.Url, "example.com", null)]
    [InlineData(LaunchItemType.Exe, @"C:\Missing\Some App.exe", "Some App")]
    [InlineData(LaunchItemType.Exe, "", null)]
    [InlineData(LaunchItemType.Store, @"shell:AppsFolder\X!App", null)]
    public void NameSuggestion_UsesTheHostOrFileName(LaunchItemType type, string path, string? expected)
    {
        Assert.Equal(expected, NameSuggestion.ForTypedPath(type, path));
    }

    [Fact]
    public void NameSuggestion_PrefersTheExesDescription()
    {
        var exe = typeof(EditorModel).Assembly.Location;
        var description = System.Diagnostics.FileVersionInfo.GetVersionInfo(exe).FileDescription;
        var renamed = Path.Combine(_dir, "renamed.exe");
        File.Copy(exe, renamed);

        Assert.Equal(description, NameSuggestion.ForExe(renamed));
    }

    [Theory]
    [InlineData(0, 300, -16)]
    [InlineData(16, 300, -8)]
    [InlineData(150, 300, 0)]
    [InlineData(300, 300, 16)]
    [InlineData(301, 300, 0)]
    [InlineData(-1, 300, 0)]
    [InlineData(15, 30, 0)]
    public void AutoScroll_OnlyNearTheEdges(double position, double length, double expected)
    {
        Assert.Equal(expected, AutoScroll.GetStep(position, length), 3);
    }

    private const string FourTiles = """
        {"schemaVersion":2,"defaultPageId":"home","pages":[
          {"id":"home","name":"Home","items":[
            {"id":"a","name":"A","path":"a.exe"},{"id":"b","name":"B","path":"b.exe"},
            {"id":"c","name":"C","path":"c.exe"},{"id":"d","name":"D","path":"d.exe","columnSpan":2}]},
          {"id":"games","name":"Games","items":[]}]}
        """;

    private EditorViewModel Open(string json = FourTiles)
    {
        var path = Path.Combine(_dir, "config.json");
        File.WriteAllText(path, json);
        return new EditorViewModel(path, null, (_, _) => Task.FromResult<ImageSource?>(null), TimeSpan.Zero);
    }

    private static TileViewModel Tile(EditorViewModel vm, string id) => vm.Tiles.Single(t => t.Id == id);

    private static IEnumerable<(string, double, double, double, double)> Places(EditorViewModel vm) =>
        vm.Tiles.Select(t => (t.Id, t.X, t.Y, t.Width, t.Height)).OrderBy(t => t.Id).ToList();
}
