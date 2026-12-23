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
    public void CancelLoads_MakesTheLoadInProgressStale()
    {
        var state = new WidgetState();
        var load = state.BeginLoad();
        state.CancelLoads();

        Assert.False(state.IsCurrent(load));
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
}
