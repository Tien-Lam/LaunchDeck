using LaunchDeck.Shared;

namespace LaunchDeck.Tests;

/// <summary>Arrow-key and controller navigation, and where focus goes after a redraw.</summary>
public class WidgetFocusTests
{
    private static readonly FocusDirection[] Directions = (FocusDirection[])Enum.GetValues(typeof(FocusDirection));

    private static LaunchItemConfig Tile(string id, int columnSpan = 1, int rowSpan = 1) =>
        new() { Id = id, Name = id, ColumnSpan = columnSpan, RowSpan = rowSpan };

    private static WidgetState Show(double width, IEnumerable<LaunchItemConfig> items, params string[] otherPages) =>
        Show(new LayoutConfig(), width, items, otherPages);

    private static WidgetState Show(LayoutConfig layout, double width, IEnumerable<LaunchItemConfig> items, params string[] otherPages)
    {
        var config = new LaunchDeckConfig
        {
            DefaultPageId = "home",
            Layout = layout,
            Pages = { [0] = new LaunchPageConfig { Id = "home", Name = "Home", Items = items.ToList() } }
        };
        config.Pages.AddRange(otherPages.Select(id => new LaunchPageConfig { Id = id, Name = id }));

        var state = new WidgetState();
        state.Resize(width);
        state.CompleteLoad(state.BeginLoad(), ConfigLoadStatus.Success, config, null);
        return state;
    }

    private static string? Move(WidgetState state, FocusTarget from, FocusDirection direction) =>
        Name(FocusNavigator.Move(state, from, direction));

    private static string? Name(FocusTarget? target) => target == null ? null : target.Value.Id ?? "edit";

    // The four-column page used below:
    //   A A b c
    //   A A d d
    //   e
    private static WidgetState MixedPage(params string[] otherPages) =>
        Show(400, new[] { Tile("A", 2, 2), Tile("b"), Tile("c"), Tile("d", 2), Tile("e") }, otherPages);

    // Prevents: moving by list order, which is wrong around large tiles.
    [Theory]
    [InlineData("A", FocusDirection.Right, "b")]
    [InlineData("A", FocusDirection.Down, "e")]
    [InlineData("b", FocusDirection.Left, "A")]
    [InlineData("b", FocusDirection.Right, "c")]
    [InlineData("c", FocusDirection.Down, "d")]
    [InlineData("d", FocusDirection.Left, "A")]
    [InlineData("d", FocusDirection.Up, "b")]
    [InlineData("d", FocusDirection.Down, "e")]
    [InlineData("e", FocusDirection.Up, "A")]
    [InlineData("e", FocusDirection.Right, null)]
    [InlineData("A", FocusDirection.Up, null)]
    [InlineData("e", FocusDirection.Down, "edit")]
    public void Move_BetweenTiles_FollowsTheScreen(string from, FocusDirection direction, string? expected) =>
        Assert.Equal(expected, Move(MixedPage(), FocusTarget.Tile(from), direction));

    // Prevents: a mix of tile sizes with a tile that can't be reached, a tile that focus can't leave, or a repeated
    // press that loops. Checks random pages at every column count.
    [Fact]
    public void Move_ReachesEveryTileFromEveryTile()
    {
        var random = new Random(9);
        for (var page = 0; page < 400; page++)
        {
            var columns = page % 7 + ConfigLimits.MinColumns;
            var layout = new LayoutConfig { MaxColumns = columns };
            var items = Enumerable.Range(0, random.Next(2, 25))
                .Select(i => Tile($"{page}-{i}", random.Next(1, columns + 1), random.Next(1, ConfigLimits.MaxRowSpan + 1))).ToArray();
            var tiles = Show(layout, 1000, items).Layout!.Placements;

            var next = tiles.Select((_, i) => Directions.Select(d => FocusNavigator.FindNeighbor(tiles, i, d))
                .Where(n => n >= 0).ToArray()).ToArray();
            for (var start = 0; start < tiles.Count; start++)
            {
                var reached = new HashSet<int> { start };
                var queue = new Queue<int>(reached);
                while (queue.Count > 0)
                    foreach (var n in next[queue.Dequeue()].Where(reached.Add))
                        queue.Enqueue(n);
                Assert.True(reached.Count == tiles.Count, $"Page {page}: tile {start} reaches {reached.Count} of {tiles.Count} tiles.");

                foreach (var direction in Directions)
                {
                    var steps = 0;
                    for (var i = start; i >= 0; i = FocusNavigator.FindNeighbor(tiles, i, direction))
                        Assert.True(++steps <= tiles.Count, $"Page {page}: {direction} from tile {start} loops.");
                }
            }
        }
    }

    // Prevents: a controller user being unable to reach or leave the page tabs and the edit button.
    [Fact]
    public void Move_ThroughTheBar()
    {
        var state = MixedPage("games", "work");
        state.SetFocusedItem("e");

        Assert.Equal("home", Move(state, FocusTarget.Tile("e"), FocusDirection.Down));
        Assert.Equal("games", Move(state, FocusTarget.PageTab("home"), FocusDirection.Right));
        Assert.Equal("edit", Move(state, FocusTarget.PageTab("work"), FocusDirection.Right));
        Assert.Equal("work", Move(state, FocusTarget.EditButton, FocusDirection.Left));
        Assert.Null(Move(state, FocusTarget.PageTab("home"), FocusDirection.Left));
        Assert.Null(Move(state, FocusTarget.EditButton, FocusDirection.Right));
        Assert.Null(Move(state, FocusTarget.PageTab("games"), FocusDirection.Down));

        Assert.Equal("e", Move(state, FocusTarget.PageTab("games"), FocusDirection.Up));
        Assert.Equal("e", Move(state, FocusTarget.EditButton, FocusDirection.Up));
    }

    // Prevents: a crash, or focus on a tile that isn't there, from the bar of an empty page or an error.
    [Fact]
    public void Move_WithoutTiles_StaysInTheBar()
    {
        var empty = Show(400, Array.Empty<LaunchItemConfig>(), "games");
        Assert.Null(Move(empty, FocusTarget.PageTab("home"), FocusDirection.Up));
        Assert.Equal("games", Move(empty, FocusTarget.EditButton, FocusDirection.Left));

        var failed = MixedPage("games");
        failed.Fail("Companion not connected");
        foreach (var direction in Directions)
        {
            Assert.Null(Move(failed, FocusTarget.EditButton, direction));
            Assert.Null(Move(failed, FocusTarget.Tile("A"), direction));
        }
    }

    // Prevents: a reload moving focus elsewhere, or asking for a tile or tab that no longer exists.
    [Fact]
    public void Restore_GoesToTheSamePlaceOrTheClosest()
    {
        var state = MixedPage("games");
        state.SetFocusedItem("d");
        Assert.Equal("d", Name(FocusNavigator.Restore(state, null)));
        Assert.Equal("d", Name(FocusNavigator.Restore(state, FocusTarget.Tile("removed"))));
        Assert.Equal("games", Name(FocusNavigator.Restore(state, FocusTarget.PageTab("games"))));
        Assert.Equal("home", Name(FocusNavigator.Restore(state, FocusTarget.PageTab("removed"))));
        Assert.Equal("edit", Name(FocusNavigator.Restore(state, FocusTarget.EditButton)));

        // The tabs are gone once only one page is left.
        Assert.Equal("A", Name(FocusNavigator.Restore(MixedPage(), FocusTarget.PageTab("home"))));

        var empty = Show(400, Array.Empty<LaunchItemConfig>(), "games");
        Assert.Equal("home", Name(FocusNavigator.Restore(empty, FocusTarget.Tile("d"))));

        state.Fail("Companion not connected");
        Assert.Equal("edit", Name(FocusNavigator.Restore(state, FocusTarget.Tile("d"))));
        Assert.Equal("edit", Name(FocusNavigator.Restore(state, FocusTarget.PageTab("home"))));
    }

    // Prevents: a focused page tab that stays partly out of view, or tabs that move for no reason.
    [Theory]
    [InlineData(0, 0, 130, 0)]
    [InlineData(0, 100, 230, 30)]
    [InlineData(300, 134, 264, 134)]
    [InlineData(100, 134, 264, 100)]
    [InlineData(0, 50, 300, 50)]
    public void ScrollToShow_ScrollsJustFarEnough(double offset, double start, double end, double expected)
    {
        Assert.Equal(expected, FocusNavigator.ScrollToShow(offset, viewport: 200, start, end));
    }
}
