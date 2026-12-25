using System.Runtime.CompilerServices;
using System.Windows.Input;
using System.Windows.Media;
using System.Xml.Linq;
using LaunchDeck.Companion.Editor;
using LaunchDeck.Shared;

namespace LaunchDeck.Tests;

/// <summary>Managing pages, moving items between them, and the layout settings.</summary>
public sealed class EditorPageTests : IDisposable
{
    private const string ThreePages = """
        {"schemaVersion":2,"defaultPageId":"home","layout":{"maxColumns":6},"pages":[
          {"id":"home","name":"Home","items":[
            {"id":"a","name":"A","type":"exe","path":"a.exe","args":"-x","icon":"a.png","columnSpan":2,"rowSpan":2},
            {"id":"b","name":"B","path":"b.exe"}]},
          {"id":"games","name":"Games","items":[{"id":"c","name":"C","path":"c.exe","columnSpan":5}]},
          {"id":"work","name":"Work","items":[]}]}
        """;

    private readonly string _dir = Directory.CreateTempSubdirectory("launchdeck-pages-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void AddingAPage_ShowsItAtTheEndReadyToBeNamed()
    {
        var vm = OpenEditor();
        vm.SelectedTile = vm.Tiles[0];

        vm.AddPageCommand.Execute(null);

        Assert.Equal(4, vm.Pages.Count);
        Assert.Same(vm.Pages[3], vm.SelectedPage);
        Assert.True(vm.Pages[3].IsRenaming);
        Assert.Empty(vm.Tiles);
        Assert.Null(vm.SelectedTile);

        vm.Pages[3].RenameText = " Tools ";
        vm.CommitRename();
        Assert.Equal("Tools", vm.Pages[3].Name);
        Assert.True(vm.TrySave());
        Assert.Equal("Tools", ConfigLoader.Load(ConfigPath).Config!.Pages[3].Name);
    }

    [Fact]
    public void Duplicate_CopiesTheItemsUnderNewIdsNextToTheOriginal()
    {
        var model = Load();

        var copy = model.DuplicatePage("home", "Home (copy)")!;

        Assert.Equal(["home", copy.Id, "games", "work"], model.Pages.Select(p => p.Id));
        Assert.Same(copy, model.CurrentPage);
        Assert.Equal(["A", "B"], copy.Items.Select(i => i.Name));
        Assert.Equal((2, "-x", "a.png"), (copy.Items[0].ColumnSpan, copy.Items[0].Args, copy.Items[0].Icon));
        var ids = model.Pages.Select(p => p.Id).Concat(model.Pages.SelectMany(p => p.Items).Select(i => i.Id)).ToList();
        Assert.Equal(ids.Count, ids.Distinct().Count());

        // The copy must not share items with the original.
        model.Update(copy.Items[0].Id, i => i.Name = "Changed");
        Assert.Equal("A", model.Pages[0].Items[0].Name);
        model.Save(ConfigPath);
    }

    [Theory]
    [InlineData("home", 1, "games,home,work")]
    [InlineData("work", -1, "home,work,games")]
    [InlineData("home", -1, null)]
    [InlineData("work", 1, null)]
    public void MovePage_ChangesTheSavedOrderAndNothingElse(string id, int direction, string? expected)
    {
        var model = Load();

        Assert.Equal(expected != null, model.CanMovePage(id, direction));
        Assert.Equal(expected != null, model.MovePage(id, direction));

        Assert.Equal("home", model.CurrentPage.Id);
        Assert.Equal(expected != null, model.IsDirty);
        model.Save(ConfigPath);
        var saved = ConfigLoader.Load(ConfigPath).Config!;
        Assert.Equal((expected ?? "home,games,work").Split(','), saved.Pages.Select(p => p.Id));
        Assert.Equal("home", saved.DefaultPageId);
    }

    [Theory]
    [InlineData("home", "home", "games", "games")]
    [InlineData("work", "home", "games", "home")]
    [InlineData("games", "games", "work", "work")]
    [InlineData("games", "home", "work", "home")]
    public void RemovePage_RepairsTheShownAndDefaultPage(string removed, string startPage, string shown, string opensFirst)
    {
        var model = Load(ThreePages.Replace("\"defaultPageId\":\"home\"", $"\"defaultPageId\":\"{startPage}\""));
        model.SelectPage(removed);

        Assert.True(model.RemovePage(removed));

        Assert.Equal(shown, model.CurrentPage.Id);
        Assert.Equal(opensFirst, model.DefaultPageId);
        model.Save(ConfigPath);
    }

    [Fact]
    public void RemovingAnotherPage_KeepsTheShownPageAndSelection()
    {
        var model = Load();
        model.SelectItem("a");

        model.RemovePage("games");

        Assert.Equal(("home", "a"), (model.CurrentPage.Id, model.SelectedItemId));
    }

    [Fact]
    public void TheLastPage_CannotBeRemoved()
    {
        var model = Load();
        model.RemovePage("home");
        model.RemovePage("games");

        Assert.False(model.RemovePage("work"));

        Assert.Single(model.Pages);
    }

    [Theory]
    [InlineData("home", "home", true)]
    [InlineData("work", "work", true)]
    [InlineData("games", "home", true)]
    [InlineData("work", "home", false)]
    public void DeletingAPage_AsksWhenItHasItemsOrOpensFirst(string id, string opensFirst, bool asks)
    {
        var vm = OpenEditor(ThreePages.Replace("\"defaultPageId\":\"home\"", $"\"defaultPageId\":\"{opensFirst}\""));
        vm.SelectedPage = vm.Pages.First(p => p.Id == id);
        var questions = new List<string>();
        vm.ConfirmAction = (message, _) => { questions.Add(message); return false; };

        vm.DeletePageCommand.Execute(null);

        Assert.Equal(asks ? 1 : 0, questions.Count);
        Assert.Equal(asks ? 3 : 2, vm.Pages.Count);
        Assert.Equal(!asks, vm.IsDirty);
        // The second paragraph names the page that will open first instead.
        if (asks) Assert.Equal(id == opensFirst, questions[0].Contains("\n\n"));

        vm.ConfirmAction = (_, _) => true;
        if (asks) vm.DeletePageCommand.Execute(null);
        Assert.Equal(2, vm.Pages.Count);
        Assert.NotNull(vm.SelectedPage);
        Assert.Single(vm.Pages, p => p.IsDefault);
    }

    [Theory]
    [InlineData("  ")]
    [InlineData("Home")]
    public void RenamePage_BlankOrUnchanged_IsNotAChange(string name)
    {
        var model = Load();

        Assert.False(model.RenamePage("home", name));

        Assert.False(model.IsDirty);
        Assert.Equal("Home", model.Pages[0].Name);
    }

    [Fact]
    public void DefaultPage_IsMarkedAndFollowsTheChoice()
    {
        var vm = OpenEditor();
        Assert.True(vm.IsDefaultPage);
        vm.SelectedPage = vm.Pages[1];
        Assert.True(vm.CanSetDefaultPage);

        vm.IsDefaultPage = true;

        Assert.False(vm.CanSetDefaultPage);
        Assert.Equal([false, true, false], vm.Pages.Select(p => p.IsDefault));
        Assert.True(vm.IsDirty);
        vm.MovePageEarlierCommand.Execute(null);
        Assert.True(vm.TrySave());
        Assert.Equal("games", ConfigLoader.Load(ConfigPath).Config!.DefaultPageId);
    }

    [Theory]
    [InlineData(Key.F2, ModifierKeys.None, "Home,Games,Work", true)]
    [InlineData(Key.Down, ModifierKeys.Control, "Games,Home,Work", false)]
    [InlineData(Key.Delete, ModifierKeys.None, "Games,Work", false)]
    public void PageShortcuts_ActOnTheCurrentPage(Key key, ModifierKeys modifiers, string order, bool renaming)
    {
        var vm = OpenEditor();
        vm.ConfirmAction = (_, _) => true;

        vm.GetPageShortcut(key, modifiers)!.Execute(null);

        Assert.Equal(order.Split(','), vm.Pages.Select(p => p.Name));
        Assert.Equal(renaming, vm.Renaming is PageViewModel);
        Assert.Null(vm.GetPageShortcut(Key.Down, ModifierKeys.None));
    }

    [Fact]
    public void MovingAnItemToAPage_KeepsEverythingAboutIt()
    {
        var model = Load();
        model.SelectItem("a");
        var item = model.SelectedItem!;

        Assert.True(model.MoveToPage("a", "games"));

        Assert.Equal(["c", "a"], model.Pages[1].Items.Select(i => i.Id));
        Assert.Same(item, model.Pages[1].Items[1]);
        Assert.Equal(("A", "a.exe", "-x", "a.png", 2, 2),
            (item.Name, item.Path, item.Args, item.Icon, item.ColumnSpan, item.RowSpan));
        // The page stays open, so that several items can be moved in a row.
        Assert.Equal(("home", "b"), (model.CurrentPage.Id, model.SelectedItemId));

        model.Undo();
        Assert.Equal(("home", "a"), (model.CurrentPage.Id, model.SelectedItemId));
        Assert.Equal(["a", "b"], model.Items.Select(i => i.Id));
    }

    [Theory]
    [InlineData("a", "home")]
    [InlineData("a", "missing")]
    [InlineData("missing", "games")]
    [InlineData("c", "work")]
    public void MovingAnItemToAPage_ThatIsNotPossible_ChangesNothing(string item, string page)
    {
        var model = Load();

        Assert.False(model.MoveToPage(item, page));

        Assert.False(model.IsDirty);
        Assert.False(model.CanUndo);
        AssertOneOfEach(model.Pages.SelectMany(p => p.Items).Select(i => i.Id));
    }

    [Fact]
    public void MoveToPage_NeedsATileAndAnotherPage()
    {
        var vm = OpenEditor();
        vm.ConfirmAction = (_, _) => true;
        Assert.False(vm.CanMoveToPage);

        var notified = new List<string?>();
        vm.PropertyChanged += (_, e) => notified.Add(e.PropertyName);
        vm.SelectedTile = vm.Tiles[0];
        Assert.True(vm.CanMoveToPage);
        Assert.Contains(nameof(vm.CanMoveToPage), notified);

        vm.DeletePageCommand.Execute(null);
        vm.DeletePageCommand.Execute(null);
        vm.AddUrlCommand.Execute(null);
        Assert.False(vm.CanMoveToPage);
    }

    [Fact]
    public void EachItem_StaysOnExactlyOnePage()
    {
        var vm = OpenEditor();
        var games = vm.Pages[1];
        var actions = new Action[]
        {
            () => { vm.DragToPage(vm.Tiles[0], games); vm.CancelGesture(); },
            () => { vm.DragToPage(vm.Tiles[0], games); vm.DragOutside(vm.Tiles[0]); vm.CommitGesture(); },
            () => { vm.DragToPage(vm.Tiles[0], games); vm.CommitGesture(); },
            () => vm.MoveToPageCommand.Execute(games),
            () => vm.UndoCommand.Execute(null),
            () => vm.UndoCommand.Execute(null),
            () => vm.RedoCommand.Execute(null),
            () => { vm.SelectedPage = games; vm.SelectedTile = vm.Tiles[0]; vm.MoveToPageCommand.Execute(vm.Pages[2]); },
            () => vm.MovePageEarlierCommand.Execute(null)
        };

        foreach (var action in actions)
        {
            action();
            AssertOneOfEach(AllItems(vm));
        }
        Assert.Equal(["a"], vm.Tiles.Select(t => t.Id));
    }

    [Fact]
    public void DraggingOverAPage_MarksItAndChangesNothingUntilDropped()
    {
        var vm = OpenEditor();
        var tile = vm.Tiles[0];
        var places = vm.Tiles.Select(t => (t.Id, t.X, t.Y)).ToList();

        vm.DragToPage(tile, vm.Pages[1]);
        Assert.Equal([false, true, false], vm.Pages.Select(p => p.IsDropTarget));
        Assert.Equal(places, vm.Tiles.Select(t => (t.Id, t.X, t.Y)));
        Assert.False(vm.IsDirty);

        // The page it is already on is not a target.
        vm.DragToPage(tile, vm.Pages[0]);
        Assert.DoesNotContain(vm.Pages, p => p.IsDropTarget);
        vm.CommitGesture();
        Assert.False(vm.IsDirty);

        vm.DragToPage(tile, vm.Pages[1]);
        vm.CommitGesture();
        Assert.DoesNotContain(vm.Pages, p => p.IsDropTarget);
        Assert.Equal(["b"], vm.Tiles.Select(t => t.Id));
        Assert.Equal(["a", "b", "c"], AllItems(vm).Order());
    }

    [Fact]
    public void LayoutSettings_ChangeThePreviewAtOnceAsTheWidgetWould()
    {
        var vm = OpenEditor();
        vm.WindowWidth = 600;
        Assert.False(vm.IsDirty);

        vm.MaxColumns = 4;
        vm.CellSize = 100;
        vm.Gap = 20;
        vm.ShowLabels = false;

        var expected = GridLayout.Arrange(
            [new() { Id = "a", ColumnSpan = 2, RowSpan = 2 }, new() { Id = "b" }],
            new LayoutConfig { MaxColumns = 4, CellSize = 100, Gap = 20 }, 600);
        Assert.Equal(expected.Placements.Select(p => (p.X, p.Y, p.Width)), vm.Tiles.Select(t => (t.X, t.Y, t.Width)));
        Assert.Equal(expected.Grid.ContentWidth, vm.PreviewWidth);
        Assert.All(vm.Tiles, t => Assert.False(t.Metrics.ShowLabel));
        Assert.True(vm.IsDirty);
    }

    [Theory]
    [InlineData(300, 3)]
    [InlineData(400, 4)]
    [InlineData(600, 6)]
    public void WindowWidth_ShowsTheColumnsThatFit(int width, int columns)
    {
        var vm = OpenEditor();

        vm.WindowWidth = width;

        Assert.EndsWith(columns.ToString(), vm.ColumnsShown);
        Assert.Equal(width, vm.PreviewWidth);
        Assert.False(vm.IsDirty);
    }

    [Fact]
    public void DraggingAtAnotherWidth_ShowsExactlyWhatDroppingGives()
    {
        var vm = OpenEditor();
        vm.WindowWidth = 600;

        vm.DragTo(vm.Tiles[0], 599, 1);
        var preview = vm.Tiles.Select(t => (t.Id, t.X, t.Y)).Order().ToList();
        vm.CommitGesture();

        Assert.Equal(["b", "a"], vm.Tiles.Select(t => t.Id));
        Assert.Equal(preview, vm.Tiles.Select(t => (t.Id, t.X, t.Y)).Order());
    }

    [Fact]
    public void WindowWidths_AreThoseInTheManifest()
    {
        var size = XDocument.Load(RepositoryFile("LaunchDeck.Package/Package.appxmanifest"))
            .Descendants().Single(e => e.Name.LocalName == "Size").Elements()
            .ToDictionary(e => e.Name.LocalName, e => (int)e);

        Assert.Equal([size["MinWidth"], size["Width"], size["MaxWidth"]], EditorViewModel.WindowWidths);
        Assert.Equal(size["Width"], OpenEditor().WindowWidth);
    }

    [Fact]
    public void LayoutSettings_StayInTheirRanges()
    {
        var model = Load();

        model.SetMaxColumns(99);
        model.SetCellSize(1);
        model.SetGap(-5);

        Assert.Equal((ConfigLimits.MaxColumns, ConfigLimits.MinCellSize, ConfigLimits.MinGap),
            (model.Layout.MaxColumns, model.Layout.CellSize, model.Layout.Gap));
        model.Save(ConfigPath);
    }

    [Fact]
    public void FewerColumns_NarrowTilesOnEveryPageAndUndoRestoresThem()
    {
        var model = Load();

        model.SetMaxColumns(3);

        Assert.Equal(3, model.Pages[1].Items[0].ColumnSpan);
        Assert.Equal(2, model.Pages[0].Items[0].ColumnSpan);
        model.Save(ConfigPath);

        model.Undo();
        Assert.Equal((6, 5), (model.Layout.MaxColumns, model.Pages[1].Items[0].ColumnSpan));
    }

    [Fact]
    public void DraggingASlider_IsOneUndoStepPerDrag()
    {
        var vm = OpenEditor();
        vm.CellSize = 81;
        vm.CellSize = 90;
        vm.EndTyping();
        vm.CellSize = 100;
        vm.Gap = 10;
        vm.Gap = 12;

        vm.UndoCommand.Execute(null);
        Assert.Equal((100, 8), (vm.CellSize, vm.Gap));
        vm.UndoCommand.Execute(null);
        Assert.Equal(90, vm.CellSize);
        vm.UndoCommand.Execute(null);
        Assert.Equal(80, vm.CellSize);
        Assert.False(vm.IsDirty);
    }

    /// <summary>Compares every property before and after, so that a new one can't be forgotten.</summary>
    [Fact]
    public void EveryPropertyThatChanges_IsReported()
    {
        var vm = OpenEditor();
        vm.ConfirmAction = (_, _) => true;
        var properties = typeof(EditorViewModel).GetProperties()
            .Where(p => p.GetMethod!.IsStatic == false && !typeof(ICommand).IsAssignableFrom(p.PropertyType)).ToList();
        var actions = new Action[]
        {
            () => vm.SelectedTile = vm.Tiles[0],
            () => vm.ResizeCommand.Execute(new TileSize(6, 4)),
            () => vm.MoveToPageCommand.Execute(vm.Pages[1]),
            () => vm.SelectedPage = vm.Pages[1],
            () => vm.SelectedPage = vm.Pages[2],
            () => vm.IsDefaultPage = true,
            () => vm.MaxColumns = 3,
            () => vm.CellSize = 120,
            () => vm.Gap = 24,
            () => vm.ShowLabels = false,
            () => vm.WindowWidth = 600,
            () => vm.FocusLaunchedApps = false,
            () => vm.AddUrlCommand.Execute(null),
            () => vm.DeletePageCommand.Execute(null),
            () => vm.TrySave(),
            () => vm.UndoCommand.Execute(null)
        };
        var reported = new HashSet<string?>();
        vm.PropertyChanged += (_, e) => reported.Add(e.PropertyName);
        var changedAtAll = new HashSet<string>();

        foreach (var action in actions)
        {
            var before = properties.Select(p => p.GetValue(vm)).ToList();
            reported.Clear();
            action();
            var changed = properties.Where((p, i) => !Equals(p.GetValue(vm), before[i])).Select(p => p.Name).ToList();
            Assert.Empty(changed.Except(reported));
            changedAtAll.UnionWith(changed);
        }
        Assert.Superset(
            new HashSet<string> { "CanSetDefaultPage", "ColumnsShown", "OtherPages", "IsPageEmpty", "PreviewHeight" }, changedAtAll);
    }

    private string ConfigPath => Path.Combine(_dir, "config.json");

    private EditorModel Load(string json = ThreePages)
    {
        File.WriteAllText(ConfigPath, json);
        var model = new EditorModel();
        model.Load(ConfigPath);
        return model;
    }

    private EditorViewModel OpenEditor(string json = ThreePages)
    {
        File.WriteAllText(ConfigPath, json);
        return new EditorViewModel(ConfigPath, null, (_, _) => Task.FromResult<ImageSource?>(null), TimeSpan.Zero);
    }

    /// <summary>What saving now would write. Leaves the editor's undo history alone.</summary>
    private List<string> AllItems(EditorViewModel vm)
    {
        Assert.True(vm.TrySave());
        return ConfigLoader.Load(ConfigPath).Config!.Pages.SelectMany(p => p.Items).Select(i => i.Id).ToList();
    }

    private static void AssertOneOfEach(IEnumerable<string> ids) => Assert.Equal(["a", "b", "c"], ids.Order());

    private static string RepositoryFile(string path, [CallerFilePath] string thisFile = "") =>
        Path.Combine(Path.GetDirectoryName(thisFile)!, "..", path);
}
