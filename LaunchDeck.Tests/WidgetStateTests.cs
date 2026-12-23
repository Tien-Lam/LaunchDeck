using LaunchDeck.Shared;

namespace LaunchDeck.Tests;

/// <summary>What the widget shows after loads, resizes and focus changes.</summary>
public class WidgetStateTests
{
    private static LaunchItemConfig Tile(string id, int columnSpan = 1, int rowSpan = 1) =>
        new() { Id = id, Name = id, ColumnSpan = columnSpan, RowSpan = rowSpan };

    private static LaunchDeckConfig Config(params LaunchItemConfig[] items) =>
        new() { Pages = { [0] = new LaunchPageConfig { Id = "home", Name = "Home", Items = items.ToList() } } };

    private static WidgetState Load(LaunchDeckConfig config, double width = 400)
    {
        var state = new WidgetState();
        state.Resize(width);
        Assert.True(Reload(state, config));
        return state;
    }

    private static bool Reload(WidgetState state, LaunchDeckConfig config) =>
        state.CompleteLoad(state.BeginLoad(), ConfigLoadStatus.Success, config, null);

    private static IEnumerable<string> TileIds(WidgetState state) => state.Layout!.Placements.Select(p => p.ItemId);

    // Prevents: showing the first page instead of the default one, or placing its tiles for the wrong width.
    [Fact]
    public void Load_ShowsDefaultPageAtTheReportedWidth()
    {
        var config = Config(Tile("a"));
        config.Pages.Add(new LaunchPageConfig { Id = "games", Name = "Games", Items = { Tile("b", 2, 2), Tile("c") } });
        config.DefaultPageId = "games";

        var state = Load(config, width: 300);

        Assert.Equal(WidgetStatus.Ready, state.Status);
        Assert.Equal("games", state.CurrentPage!.Id);
        Assert.Equal(3, state.Layout!.Grid.Columns);
        Assert.Equal(new[] { (0, 0, 2, 2), (2, 0, 1, 1) },
            state.Layout.Placements.Select(p => (p.Column, p.Row, p.ColumnSpan, p.RowSpan)));
        Assert.Equal("b", state.FocusedItemId);
    }

    // Prevents: a slow earlier load replacing the tiles from a newer one.
    [Fact]
    public void Load_FinishingAfterANewerOne_IsIgnored()
    {
        var state = new WidgetState();
        var older = state.BeginLoad();
        var newer = state.BeginLoad();

        Assert.True(state.CompleteLoad(newer, ConfigLoadStatus.Success, Config(Tile("new")), null));
        Assert.False(state.CompleteLoad(older, ConfigLoadStatus.Success, Config(Tile("old")), null));

        Assert.Equal(new[] { "new" }, TileIds(state));
    }

    // Prevents: a load or icon that finishes after the widget closed touching its released UI.
    [Fact]
    public void CancelWork_MakesLoadsAndIconsInProgressStale()
    {
        var state = new WidgetState();
        var load = state.BeginLoad();
        var view = state.View;
        state.CancelWork();

        Assert.NotEqual(view, state.View);
        Assert.False(state.CompleteLoad(load, ConfigLoadStatus.Success, Config(Tile("a")), null));
        Assert.Equal(WidgetStatus.Loading, state.Status);
    }

    // Prevents: a failed load being shown as the wrong message, or leaving old tiles behind it.
    [Theory]
    [InlineData(ConfigLoadStatus.FileNotFound, WidgetStatus.NoItems, null)]
    [InlineData(ConfigLoadStatus.ParseError, WidgetStatus.InvalidConfig, "details")]
    [InlineData(ConfigLoadStatus.LoadError, WidgetStatus.LoadError, "details")]
    public void FailedLoad_ReplacesTilesWithItsReason(ConfigLoadStatus result, WidgetStatus status, string? error)
    {
        var state = Load(Config(Tile("a")));

        state.CompleteLoad(state.BeginLoad(), result, null, error);

        Assert.Equal((status, error), (state.Status, state.Error));
        Assert.Null(state.Layout);
        Assert.False(state.Resize(500));
    }

    // Prevents: an old error staying on screen after the config is fixed, and focus jumping to the first tile.
    [Fact]
    public void Load_AfterAFailure_ClearsTheErrorAndRestoresFocus()
    {
        var state = Load(Config(Tile("a"), Tile("b")));
        state.SetFocusedItem("b");
        state.Fail("Companion not connected");

        Reload(state, Config(Tile("a"), Tile("b")));

        Assert.Equal((WidgetStatus.Ready, null, "b"), (state.Status, state.Error, state.FocusedItemId));
    }

    // Prevents: an empty page rendering as a blank widget with no explanation.
    [Fact]
    public void Load_WithNoItems_ReportsIt()
    {
        var state = Load(Config(Tile("a")));

        Reload(state, Config());

        Assert.Equal(WidgetStatus.NoItems, state.Status);
        Assert.Null(state.Layout);
    }

    // Prevents: clipped or stale tile positions after a resize, a needless redraw, and focus being lost.
    [Fact]
    public void Resize_ReflowsTilesAndKeepsFocus()
    {
        var config = Config(Tile("a"), Tile("b"), Tile("c"), Tile("d", 2));
        var state = Load(config, width: 600);
        state.SetFocusedItem("d");

        Assert.False(state.Resize(600));
        Assert.True(state.Resize(300));

        Assert.Equal(3, state.Layout!.Grid.Columns);
        Assert.All(state.Layout.Placements, p => Assert.InRange(p.X + p.Width, 0, 300));
        Assert.Equal("d", state.FocusedItemId);
        Assert.Same(config, state.Config);
    }

    // Prevents: tiles cut off or overlapping the edge at a real widget width, with the smallest to largest settings.
    [Theory]
    [InlineData(300, 80, 3, 2)]
    [InlineData(400, 80, 4, 1)]
    [InlineData(600, 80, 6, 0)]
    [InlineData(300, 120, 2, 2)]
    [InlineData(300, 48, 5, 1)]
    public void Resize_MixedSpans_FitEveryWidth(double width, int cellSize, int columns, int narrowed)
    {
        var config = Config(Tile("a", 2, 2), Tile("b", 4), Tile("c"), Tile("d", 6, 1), Tile("e", 1, 3));
        config.Layout = new LayoutConfig { MaxColumns = 8, CellSize = cellSize };

        var state = Load(config, width: 1000);
        state.Resize(width);

        Assert.Equal(columns, state.Layout!.Grid.Columns);
        Assert.All(state.Layout.Placements, p => Assert.True(p.X >= 0 && p.X + p.Width <= width));
        Assert.Contains($"narrowed={narrowed}", WidgetDiagnostics.Describe(state));
    }

    // Prevents: an icon for the previous tiles being drawn after a reload, page switch or failure replaced them, or
    // icon loading being abandoned by a resize, which keeps the tiles.
    [Fact]
    public void View_ChangesExactlyWhenTilesAreReplaced()
    {
        var config = Pages("home", ("home", new[] { "a" }), ("games", new[] { "b" }));
        var state = Load(config);
        var views = new List<int> { state.View };

        state.Resize(300);
        state.SetFocusedItem("a");
        state.BeginLoad();
        Assert.Equal(views[0], state.View);

        Reload(state, config);
        views.Add(state.View);
        state.SelectPage("games");
        views.Add(state.View);
        state.Fail("error");
        views.Add(state.View);
        Assert.Equal(views.Count, views.Distinct().Count());
    }

    // Prevents: focus going to a tile that a reload removed, or moving when its tile is still there.
    [Fact]
    public void Reload_KeepsFocusOnlyWhileTheTileExists()
    {
        var state = Load(Config(Tile("a"), Tile("b")));
        state.SetFocusedItem("b");

        Reload(state, Config(Tile("b"), Tile("a")));
        Assert.Equal("b", state.FocusedItemId);

        Reload(state, Config(Tile("a"), Tile("c")));
        Assert.Equal("a", state.FocusedItemId);
    }

    // Prevents: a late focus event from a removed tile becoming the next focus target.
    [Fact]
    public void SetFocusedItem_IgnoresTilesNotOnThePage()
    {
        var state = Load(Config(Tile("a")));

        state.SetFocusedItem("removed");

        Assert.Equal("a", state.FocusedItemId);
    }

    private static LaunchDeckConfig Pages(string defaultPageId, params (string Id, string[] Items)[] pages) =>
        new()
        {
            DefaultPageId = defaultPageId,
            Pages = pages.Select(p => new LaunchPageConfig
            {
                Id = p.Id, Name = p.Id, Items = p.Items.Select(i => Tile(i)).ToList()
            }).ToList()
        };

    // Prevents: a reload or a lost connection throwing the user back to the default page.
    [Fact]
    public void SelectedPage_SurvivesReloadsAndFailures()
    {
        var config = Pages("home", ("home", new[] { "a" }), ("games", new[] { "b" }));
        var state = Load(config);
        Assert.Equal("home", state.CurrentPage!.Id);

        Assert.True(state.SelectPage("games"));
        Assert.Equal(new[] { "b" }, TileIds(state));

        state.Fail("Companion not connected");
        Assert.False(state.HasPageTabs);
        Reload(state, Pages("home", ("home", new[] { "a" }), ("games", new[] { "b", "c" })));
        Assert.Equal(new[] { "b", "c" }, TileIds(state));
    }

    // Prevents: a blank widget, or an arbitrary page, after the open page is deleted in the editor.
    [Fact]
    public void DeletedPage_FallsBackToTheDefaultPage()
    {
        var state = Load(Pages("home", ("home", new[] { "a" }), ("games", new[] { "b" }), ("work", new[] { "c" })));
        state.SelectPage("games");

        Reload(state, Pages("work", ("home", new[] { "a" }), ("work", new[] { "c" })));

        Assert.Equal("work", state.CurrentPage!.Id);
    }

    // Prevents: clicking the current tab reloading its tiles, and a stale tab click breaking the widget.
    [Fact]
    public void SelectPage_CurrentOrUnknown_ChangesNothing()
    {
        var state = Load(Pages("home", ("home", new[] { "a" }), ("games", new[] { "b" })));
        var view = state.View;

        Assert.False(state.SelectPage("home"));
        Assert.False(state.SelectPage("deleted"));
        Assert.Equal((view, "home"), (state.View, state.CurrentPage!.Id));
    }

    // Prevents: switching page while a reload is running discarding the reloaded config.
    [Fact]
    public void SelectPage_DuringALoad_KeepsBoth()
    {
        var state = Load(Pages("home", ("home", new[] { "a" }), ("games", new[] { "b" })));
        var load = state.BeginLoad();
        var iconView = state.View;

        state.SelectPage("games");

        Assert.NotEqual(iconView, state.View);
        Assert.True(state.CompleteLoad(load, ConfigLoadStatus.Success,
            Pages("home", ("home", new[] { "a" }), ("games", new[] { "new" })), null));
        Assert.Equal(new[] { "new" }, TileIds(state));
    }

    // Prevents: an empty page hiding the tabs, which would leave no way back to the other pages.
    [Fact]
    public void EmptyPage_KeepsTheTabs()
    {
        var state = Load(Pages("home", ("home", new[] { "a" }), ("games", Array.Empty<string>())));

        state.SelectPage("games");

        Assert.Equal((WidgetStatus.EmptyPage, true, null), (state.Status, state.HasPageTabs, state.FocusedItemId));
        Assert.True(state.SelectPage("home"));
        Assert.Equal(WidgetStatus.Ready, state.Status);
    }

    // Prevents: a single page using space for tabs.
    [Fact]
    public void SinglePage_HasNoTabs() => Assert.False(Load(Config(Tile("a"))).HasPageTabs);

    // Prevents: focus on one page overwriting the remembered tile of another.
    [Fact]
    public void FocusedItem_IsRememberedForEachPage()
    {
        var state = Load(Pages("home", ("home", new[] { "a", "b" }), ("games", new[] { "c", "d", "e" })));
        state.SetFocusedItem("b");
        state.SelectPage("games");
        Assert.Equal("c", state.FocusedItemId);
        state.SetFocusedItem("d");

        state.SelectPage("home");
        Assert.Equal("b", state.FocusedItemId);
        state.SelectPage("games");
        Assert.Equal("d", state.FocusedItemId);
    }

    // Prevents: focus jumping to the first tile when the focused one is removed.
    [Theory]
    [InlineData("b", "c")]
    [InlineData("d", "c")]
    public void RemovedItem_FocusGoesToItsNeighbor(string removed, string expected)
    {
        var items = new[] { "a", "b", "c", "d" };
        var state = Load(Pages("home", ("home", items)));
        state.SetFocusedItem(removed);

        Reload(state, Pages("home", ("home", items.Where(i => i != removed).ToArray())));

        Assert.Equal(expected, state.FocusedItemId);
    }
}
