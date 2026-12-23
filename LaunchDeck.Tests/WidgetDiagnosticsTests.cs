using LaunchDeck.Shared;

namespace LaunchDeck.Tests;

/// <summary>What the widget writes to the log about its layout.</summary>
public class WidgetDiagnosticsTests
{
    private static WidgetState Load(string json)
    {
        var state = new WidgetState();
        state.Resize(300);
        try
        {
            state.CompleteLoad(state.BeginLoad(), ConfigLoadStatus.Success, ConfigLoader.ParseJson(json), null);
        }
        catch (Exception ex)
        {
            state.CompleteLoad(state.BeginLoad(), ConfigLoadStatus.ParseError, null, ex.Message);
        }
        return state;
    }

    // Prevents: a layout report that can't be diagnosed from the log, or one that leaks what the user launches.
    [Fact]
    public void Describe_Layout_HasTheNumbersButNoItemDetails()
    {
        var state = Load("""
            { "pages": [ { "id": "games", "name": "Private", "items": [
                { "name": "Secret", "type": "exe", "path": "C:\\Users\\me\\secret.exe", "args": "--token", "columnSpan": 4 },
                { "name": "Other", "type": "url", "path": "https://secret.example" } ] } ] }
            """);

        Assert.Equal("status=Ready schema=2 pages=1 page=games items=2 columns=3 rows=2 narrowed=1", WidgetDiagnostics.Describe(state));
    }

    // Prevents: rejected settings that can't be found from the log.
    [Theory]
    [InlineData("""{ "layout": { "cellSize": 500, "gap": -1 } }""",
        "layout.cellSize must be from 48 to 120, but is 500; layout.gap must be from 0 to 24, but is -1")]
    [InlineData("""{ "pages": [ { "name": "Home", "items": [ { "name": "a", "type": "url", "path": "x", "rowSpan": 9 } ] } ] }""",
        "rowSpan must be from 1 to 4, but is 9")]
    [InlineData("""{ "pages": [ { "name": "Home", "items": [ { "name": "a", "type": "url", "path": "x", "rowSpan": "2" } ] } ] }""",
        "pages[0].items[0].rowSpan must be a whole number")]
    [InlineData("""{ "layout": [] }""", "layout must be a JSON object")]
    [InlineData("""{ "pages": [ { "id": "a" } ] }""", "no layout errors, see the message in the widget")]
    public void Describe_RejectedConfig_NamesTheBrokenLayoutRules(string json, string expected) =>
        Assert.Equal($"status=InvalidConfig rejected: {expected}", WidgetDiagnostics.Describe(Load(json)));

    // Prevents: a name or path in an error message reaching the log, including one with quotes or line breaks in it.
    [Theory]
    [InlineData("Play \"C:\\Users\\me\\secret.exe\" now")]
    [InlineData("a\nC:\\Users\\me\\secret.exe")]
    [InlineData("O'Brien \") secret")]
    public void Describe_RejectedConfig_LeavesOutNames(string name)
    {
        var item = new { name, type = "exe", path = "x", rowSpan = 9 };
        var json = System.Text.Json.JsonSerializer.Serialize(new { pages = new[] { new { name, items = new[] { item } } } });

        Assert.Equal("status=InvalidConfig rejected: rowSpan must be from 1 to 4, but is 9", WidgetDiagnostics.Describe(Load(json)));

        var state = new WidgetState();
        state.CompleteLoad(state.BeginLoad(), ConfigLoadStatus.ParseError, null, $"Access to the path '{name}' is denied.");
        Assert.DoesNotContain("secret", WidgetDiagnostics.Describe(state));
    }

    // Prevents: one broken config flooding the log.
    [Fact]
    public void Describe_ManyErrors_AreCutShort()
    {
        var state = new WidgetState();
        state.CompleteLoad(state.BeginLoad(), ConfigLoadStatus.ParseError, null, string.Join("\n", Enumerable.Range(10, 100).Select(i => $"rowSpan must be from 1 to 4, but is {i}.")));

        Assert.EndsWith("but is 13; rowSpan must be from 1 to 4, but is 14; and 95 more", WidgetDiagnostics.Describe(state));
    }

    // Prevents: a path in an operating system error reaching the log, or a crash before the first load.
    [Fact]
    public void Describe_WithoutConfig_OnlyHasTheStatus()
    {
        var state = new WidgetState();
        Assert.Equal("status=Loading", WidgetDiagnostics.Describe(state));

        state.Fail(@"Can't read C:\Users\me\config.json");
        Assert.Equal("status=LoadError", WidgetDiagnostics.Describe(state));
    }
}
