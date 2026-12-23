using System.Text.Json;
using LaunchDeck.Shared;

namespace LaunchDeck.Tests;

/// <summary>Reorder, resize, page moves and undo.</summary>
public class LayoutEditorTests
{
    private static LaunchDeckConfig CreateConfig()
    {
        static LaunchItemConfig Item(string id) => new() { Id = id, Name = id, Path = $"C:\\{id}.exe", Args = "-x", Icon = "i.png" };
        return new LaunchDeckConfig
        {
            DefaultPageId = "one",
            Pages = new()
            {
                new() { Id = "one", Name = "One", Items = new() { Item("a"), Item("b"), Item("c"), Item("d") } },
                new() { Id = "two", Name = "Two", Items = new() { Item("x"), Item("y") } }
            }
        };
    }

    private static string Order(LaunchDeckConfig config) =>
        string.Join("|", config.Pages.Select(p => string.Concat(p.Items.Select(i => i.Id))));

    private static string ToJson(LaunchDeckConfig config) => JsonSerializer.Serialize(config);

    // Prevents: moving down landing one place too far, a cross-page move duplicating or losing an
    // item, or undo restoring a different order.
    [Theory]
    [InlineData("a", "one", 3, "bcad|xy")]
    [InlineData("a", "one", 4, "bcda|xy")]
    [InlineData("d", "one", 0, "dabc|xy")]
    [InlineData("b", "two", 1, "acd|xby")]
    [InlineData("b", "two", 2, "acd|xyb")]
    [InlineData("y", "one", 0, "yabcd|x")]
    public void Move_ReordersAndUndoes(string itemId, string pageId, int insertionIndex, string expected)
    {
        var config = CreateConfig();
        var original = ToJson(config);
        var item = config.Pages.SelectMany(p => p.Items).Single(i => i.Id == itemId);

        var change = LayoutEditor.PlanMove(config, itemId, pageId, insertionIndex).Change!;
        Assert.Equal(original, ToJson(config));
        Assert.False(change.IsEmpty);

        Assert.Equal(LayoutEditError.None, LayoutEditor.Apply(config, change));
        Assert.Equal(expected, Order(config));
        Assert.Same(item, config.Pages.SelectMany(p => p.Items).Single(i => i.Id == itemId));

        Assert.Equal(LayoutEditError.None, LayoutEditor.Apply(config, change.Reverse()));
        Assert.Equal(original, ToJson(config));
    }

    // Prevents: dropping a tile on either side of itself adding an undo step that does nothing.
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void Move_ToSamePlace_IsEmpty(int insertionIndex)
    {
        Assert.True(LayoutEditor.PlanMove(CreateConfig(), "b", "one", insertionIndex).Change!.IsEmpty);
    }

    // Prevents: a drop point and the resulting order disagreeing between the grid and the editor.
    [Fact]
    public void Move_ToInsertionPointFromGrid_PutsTileThere()
    {
        var config = CreateConfig();
        var items = config.Pages[0].Items;
        var target = GridLayout.Arrange(items, config.Layout, 400).Placements[2];
        var index = GridLayout.Arrange(items, config.Layout, 400).GetInsertionIndex(target.X + target.Width - 1, target.Y + 1);

        LayoutEditor.Apply(config, LayoutEditor.PlanMove(config, "a", "one", index).Change!);

        var moved = GridLayout.Arrange(items, config.Layout, 400).Placements.Single(t => t.ItemId == "a");
        Assert.Equal((target.Column, target.Row), (moved.Column, moved.Row));
    }

    // Prevents: a resize not reaching the grid, or undo reverting unrelated edits made since.
    [Fact]
    public void Resize_ReflowsAndUndoKeepsLaterRename()
    {
        var config = CreateConfig();
        var items = config.Pages[0].Items;

        var change = LayoutEditor.PlanResize(config, "b", 2, 2).Change!;
        Assert.Equal(1, items[1].ColumnSpan);
        Assert.Equal(LayoutEditError.None, LayoutEditor.Apply(config, change));
        Assert.Equal(
            new[] { ("a", 0, 0), ("b", 1, 0), ("c", 3, 0), ("d", 0, 1) },
            GridLayout.Arrange(items, config.Layout, 400).Placements.Select(t => (t.ItemId, t.Column, t.Row)));

        items[1].Name = "Renamed";
        Assert.Equal(LayoutEditError.None, LayoutEditor.Apply(config, change.Reverse()));
        Assert.Equal((1, 1, "Renamed"), (items[1].ColumnSpan, items[1].RowSpan, items[1].Name));
    }

    // Prevents: a rejected edit being reported as success or for the wrong reason.
    [Fact]
    public void Plan_InvalidInput_ReturnsTypedError()
    {
        var config = CreateConfig();

        Assert.Equal(LayoutEditError.ItemNotFound, LayoutEditor.PlanMove(config, "zzz", "one", 0).Error);
        Assert.Equal(LayoutEditError.PageNotFound, LayoutEditor.PlanMove(config, "a", "zzz", 0).Error);
        Assert.Equal(LayoutEditError.IndexOutOfRange, LayoutEditor.PlanMove(config, "a", "one", -1).Error);
        Assert.Equal(LayoutEditError.IndexOutOfRange, LayoutEditor.PlanMove(config, "a", "two", 3).Error);
        Assert.Equal(LayoutEditError.ItemNotFound, LayoutEditor.PlanResize(config, "zzz", 1, 1).Error);
        Assert.Equal(LayoutEditError.UnsupportedSpan, LayoutEditor.PlanResize(config, "a", 5, 1).Error);
        Assert.Equal(LayoutEditError.UnsupportedSpan, LayoutEditor.PlanResize(config, "a", 1, 0).Error);
    }

    // Prevents: a change planned against an older config corrupting the current one.
    [Fact]
    public void Apply_ConfigChangedSincePlanning_FailsAndLeavesConfigUnchanged()
    {
        AssertRejected(LayoutEditError.StaleChange, c => LayoutEditor.PlanMove(c, "a", "two", 0),
            c => c.Pages[0].Items.Reverse());
        AssertRejected(LayoutEditError.ItemNotFound, c => LayoutEditor.PlanMove(c, "a", "two", 0),
            c => c.Pages[0].Items.RemoveAt(0));
        AssertRejected(LayoutEditError.PageNotFound, c => LayoutEditor.PlanMove(c, "a", "two", 0),
            c => c.Pages.RemoveAt(1));
        AssertRejected(LayoutEditError.IndexOutOfRange, c => LayoutEditor.PlanMove(c, "a", "two", 2),
            c => c.Pages[1].Items.Clear());
        AssertRejected(LayoutEditError.UnsupportedSpan, c => LayoutEditor.PlanResize(c, "a", 4, 1),
            c => c.Layout.MaxColumns = 2);
    }

    private static void AssertRejected(
        LayoutEditError expected, Func<LaunchDeckConfig, LayoutEditResult> plan, Action<LaunchDeckConfig> interfere)
    {
        var config = CreateConfig();
        var change = plan(config).Change!;
        interfere(config);
        var before = ToJson(config);

        Assert.Equal(expected, LayoutEditor.Apply(config, change));
        Assert.Equal(before, ToJson(config));
    }
}
