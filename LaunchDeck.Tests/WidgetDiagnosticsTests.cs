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

    // Prevents: rejected settings that can't be found from the log, or the names and paths in an error being logged.
    [Fact]
    public void Describe_RejectedConfig_KeepsTheRuleWithoutQuotedText()
    {
        var state = Load("""
            { "layout": { "cellSize": 500 }, "pages": [ { "name": "Home", "items": [
                { "name": "C:\\Users\\me\\secret.exe", "type": "exe", "path": "x", "rowSpan": 9 } ] } ] }
            """);

        Assert.Equal("status=InvalidConfig rejected: layout.cellSize must be from 48 to 120, but is 500.; " +
            "Page 1 (\"...\"), item 1 (\"...\"): rowSpan must be from 1 to 4, but is 9.", WidgetDiagnostics.Describe(state));

        state.CompleteLoad(state.BeginLoad(), ConfigLoadStatus.ParseError, null, "Access to the path 'C:\\Users\\me\\config.json' is denied.");
        Assert.DoesNotContain("Users", WidgetDiagnostics.Describe(state));
    }

    // Prevents: one broken config flooding the log.
    [Fact]
    public void Describe_ManyErrors_AreCutShort()
    {
        var state = new WidgetState();
        state.CompleteLoad(state.BeginLoad(), ConfigLoadStatus.ParseError, null, string.Join("\n", Enumerable.Range(1, 100)));

        Assert.Equal("status=InvalidConfig rejected: 1; 2; 3; 4; 5; and 95 more", WidgetDiagnostics.Describe(state));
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
