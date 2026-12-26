using LaunchDeck.Companion.Editor;
using LaunchDeck.Shared;

namespace LaunchDeck.Tests;

public sealed class EditorModelTests : IDisposable
{
    private const string TwoPages = """
        {"schemaVersion":2,"defaultPageId":"home","pages":[
          {"id":"home","name":"Home","items":[
            {"id":"a","name":"A","path":"a.exe"},
            {"id":"b","name":"B","path":"b.exe","columnSpan":2},
            {"id":"c","name":"C","path":"c.exe"}]},
          {"id":"games","name":"Games","items":[{"id":"d","name":"D","path":"d.exe"}]}]}
        """;

    private readonly string _dir = Directory.CreateTempSubdirectory("launchdeck-model-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void Load_ShowsTheDefaultPageWithNothingSelected()
    {
        var model = Load(TwoPages.Replace("\"defaultPageId\":\"home\"", "\"defaultPageId\":\"games\""));

        Assert.Equal("games", model.CurrentPage.Id);
        Assert.Equal(["d"], Ids(model));
        Assert.Null(model.SelectedItem);
        Assert.False(model.IsDirty);
    }

    [Fact]
    public void Load_MissingFile_StartsWithOneEmptyPage()
    {
        var model = new EditorModel();
        model.Load(Path.Combine(_dir, "missing.json"));

        Assert.Single(model.Pages);
        Assert.Empty(model.Items);
        Assert.True(model.FocusLaunchedApps);
    }

    [Fact]
    public void Add_AppendsToTheCurrentPageAndSelects()
    {
        var model = Load(TwoPages);
        model.SelectPage("games");

        var item = model.Add(LaunchItemType.Url, "Site", "https://example.com");

        Assert.Equal(["d", item.Id], Ids(model));
        Assert.Same(item, model.SelectedItem);
        Assert.Equal(LaunchItemType.Url, item.Type);
        Assert.Equal(3, model.Pages[0].Items.Count);
        Assert.True(model.IsDirty);
    }

    [Theory]
    [InlineData("a", "b")]
    [InlineData("b", "c")]
    [InlineData("c", "b")]
    public void Remove_SelectsTheItemThatTakesItsPlace(string removed, string selected)
    {
        var model = Load(TwoPages);
        model.SelectItem(removed);

        Assert.True(model.Remove(removed));

        Assert.Equal(selected, model.SelectedItemId);
        Assert.DoesNotContain(removed, Ids(model));
    }

    [Fact]
    public void Remove_AnUnselectedItem_KeepsTheSelection()
    {
        var model = Load(TwoPages);
        model.SelectItem("c");

        model.Remove("a");

        Assert.Equal("c", model.SelectedItem!.Id);
    }

    [Fact]
    public void Remove_TheOnlyItem_ClearsTheSelection()
    {
        var model = Load(TwoPages);
        model.SelectPage("games");
        model.SelectItem("d");

        model.Remove("d");

        Assert.Null(model.SelectedItemId);
    }

    [Theory]
    [InlineData("b", -1, "b,a,c")]
    [InlineData("b", 1, "a,c,b")]
    [InlineData("a", 1, "b,a,c")]
    [InlineData("c", -1, "a,c,b")]
    public void Move_ShiftsTheItemOnePlaceAndKeepsItSelected(string id, int direction, string expected)
    {
        var model = Load(TwoPages);
        model.SelectItem(id);

        Assert.True(model.Move(id, direction));

        Assert.Equal(expected.Split(','), Ids(model));
        Assert.Equal(id, model.SelectedItemId);
        Assert.True(model.IsDirty);
    }

    [Theory]
    [InlineData("a", -1)]
    [InlineData("c", 1)]
    [InlineData("d", 1)]
    public void Move_PastAnEndOrFromAnotherPage_ChangesNothing(string id, int direction)
    {
        var model = Load(TwoPages);

        Assert.False(model.Move(id, direction));

        Assert.Equal(["a", "b", "c"], Ids(model));
        Assert.False(model.IsDirty);
    }

    [Fact]
    public void SelectingItemsAndPages_IsNotAChange()
    {
        var model = Load(TwoPages);

        model.SelectItem("a");
        Assert.True(model.SelectPage("games"));

        Assert.Null(model.SelectedItemId);
        Assert.False(model.IsDirty);
    }

    [Fact]
    public void SelectItem_OnAnotherPage_SelectsNothing()
    {
        var model = Load(TwoPages);

        model.SelectItem("d");

        Assert.Null(model.SelectedItemId);
    }

    [Fact]
    public void Validate_CoversEveryPageAndNamesIt()
    {
        var model = Load(TwoPages);
        model.SelectPage("games");
        model.Update("d", i => i.Path = "");
        model.SelectPage("home");

        var warning = Assert.Single(model.Validate());

        Assert.StartsWith("Games", warning);
        Assert.Contains("'D'", warning);
    }

    [Theory]
    [InlineData(LaunchItemType.Exe, "App", "a.exe", "")]
    [InlineData(LaunchItemType.Exe, " ", "a.exe", "EmptyName")]
    [InlineData(LaunchItemType.Exe, "App", "", "EmptyPath")]
    [InlineData(LaunchItemType.Url, "Site", "example.com", "UrlScheme")]
    [InlineData(LaunchItemType.Url, "Site", "HTTPS://example.com", "")]
    [InlineData(LaunchItemType.Url, "Site", "https://", "EmptyPath")]
    [InlineData(LaunchItemType.Store, "Spotify", "spotify:", "StorePrefix")]
    [InlineData(LaunchItemType.Store, "Spotify", @"shell:AppsFolder\Spotify!App", "")]
    [InlineData(LaunchItemType.Url, "", "", "EmptyName,EmptyPath")]
    public void GetIssues_ReportsWhatStopsAnItemFromLaunching(LaunchItemType type, string name, string path, string expected)
    {
        var issues = EditorModel.GetIssues(new LaunchItemConfig { Type = type, Name = name, Path = path });

        Assert.Equal(expected, string.Join(",", issues));
    }

    [Fact]
    public void Save_WritesEveryPageThenNotifiesAndIsClean()
    {
        var path = Path.Combine(_dir, "config.json");
        var model = Load(TwoPages);
        model.FocusLaunchedApps = false;
        model.Move("c", -1);
        var notified = 0;

        model.Save(path, () => notified++);

        Assert.Equal(1, notified);
        Assert.False(model.IsDirty);
        var saved = ConfigLoader.Load(path).Config!;
        Assert.False(saved.FocusLaunchedApps);
        Assert.Equal(["a", "c", "b"], saved.Pages[0].Items.Select(i => i.Id));
        Assert.Equal(2, saved.Pages[0].Items[2].ColumnSpan);
        Assert.Equal("d", Assert.Single(saved.Pages[1].Items).Id);
    }

    private EditorModel Load(string json)
    {
        var path = Path.Combine(_dir, "config.json");
        File.WriteAllText(path, json);
        var model = new EditorModel();
        model.Load(path);
        return model;
    }

    private static IEnumerable<string> Ids(EditorModel model) => model.Items.Select(i => i.Id);
}
