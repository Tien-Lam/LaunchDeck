using System.Text.Json;
using LaunchDeck.Shared;

namespace LaunchDeck.Tests;

/// <summary>v1 migration, v2 parsing, normalization and validation.</summary>
public class ConfigSchemaV2Tests
{
    private const string MixedV1 = """
        {
          "focusLaunchedApps": false,
          "items": [
            {"name":"Editor","type":"exe","path":"C:\\e.exe","args":"-n","icon":"C:\\e.png"},
            {"name":"Site","type":"url","path":"https://example.com"},
            {"name":"Game","type":"store","path":"shell:AppsFolder\\Game!App"}
          ]
        }
        """;

    private const string FullV2 = """
        {
          "schemaVersion": 2,
          "focusLaunchedApps": false,
          "defaultPageId": "games",
          "layout": {"maxColumns":6,"cellSize":96,"gap":4,"padding":12,"showLabels":false},
          "pages": [
            {"id":"work","name":"Work","items":[
              {"id":"a","name":"Editor","type":"Exe","path":"C:\\e.exe","args":"-n","icon":"C:\\e.png","columnSpan":2,"rowSpan":1}]},
            {"id":"games","name":"Games","items":[
              {"id":"b","name":"Game","type":"Store","path":"shell:AppsFolder\\Game!App","args":null,"icon":null,"columnSpan":2,"rowSpan":2}]}
          ]
        }
        """;

    private static string ToJson(LaunchDeckConfig config) => JsonSerializer.Serialize(config);

    [Fact]
    public void V1_BecomesOneHomePageWithEveryFieldKept()
    {
        var config = ConfigLoader.ParseJson(MixedV1);

        Assert.Equal(2, config.SchemaVersion);
        Assert.False(config.FocusLaunchedApps);
        var page = Assert.Single(config.Pages);
        Assert.Equal(("home", "Home", "home"), (page.Id, page.Name, config.DefaultPageId));
        Assert.Equal(new[] { "Editor", "Site", "Game" }, page.Items.Select(i => i.Name));
        Assert.Equal(new[] { LaunchItemType.Exe, LaunchItemType.Url, LaunchItemType.Store }, page.Items.Select(i => i.Type));
        Assert.Equal(new[] { @"C:\e.exe", "https://example.com", @"shell:AppsFolder\Game!App" }, page.Items.Select(i => i.Path));
        Assert.Equal(new[] { "-n", null, null }, page.Items.Select(i => i.Args));
        Assert.Equal(new[] { @"C:\e.png", null, null }, page.Items.Select(i => i.Icon));
        Assert.Equal(new[] { "item-1", "item-2", "item-3" }, page.Items.Select(i => i.Id));
    }

    [Fact]
    public void Defaults_ReproduceTheOriginalGrid()
    {
        var config = ConfigLoader.ParseJson(MixedV1);

        Assert.Equal(4, config.Layout.MaxColumns);
        Assert.Equal(88, config.Layout.CellSize + config.Layout.Gap);
        Assert.Equal(8, config.Layout.Padding);
        Assert.True(config.Layout.ShowLabels);
        Assert.All(config.DefaultPage.Items, i => Assert.Equal((1, 1), (i.ColumnSpan, i.RowSpan)));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"items":[]}""")]
    [InlineData("""{"schemaVersion":2,"pages":null}""")]
    [InlineData("""{"schemaVersion":2,"pages":[],"layout":null,"defaultPageId":null}""")]
    public void MissingPages_GiveOneEmptyHomePage(string json)
    {
        var config = ConfigLoader.ParseJson(json);

        Assert.Equal("home", Assert.Single(config.Pages).Id);
        Assert.Empty(config.DefaultPage.Items);
        Assert.Equal("home", config.DefaultPageId);
    }

    [Fact]
    public void V2_ReadsEveryField()
    {
        var config = ConfigLoader.ParseJson(FullV2);

        Assert.Equal("games", config.DefaultPage.Id);
        var layout = config.Layout;
        Assert.Equal((6, 96, 4, 12, false), (layout.MaxColumns, layout.CellSize, layout.Gap, layout.Padding, layout.ShowLabels));
        Assert.Equal(new[] { "Work", "Games" }, config.Pages.Select(p => p.Name));
        var item = config.Pages[0].Items[0];
        Assert.Equal(("a", "Editor", @"C:\e.exe", "-n", @"C:\e.png", 2, 1),
            (item.Id, item.Name, item.Path, item.Args, item.Icon, item.ColumnSpan, item.RowSpan));
        Assert.Equal(2, config.Pages[1].Items[0].RowSpan);
    }

    [Theory]
    [InlineData(MixedV1)]
    [InlineData(FullV2)]
    public void SerializerOutput_ParsesBackToTheSameConfig(string json)
    {
        // Also proves migration is idempotent: a second pass changes no ID or field.
        var first = ToJson(ConfigLoader.ParseJson(json));

        Assert.Equal(first, ToJson(ConfigLoader.ParseJson(first)));
    }

    [Fact]
    public void PascalCaseNames_ParseTheSameAsLowercase()
    {
        // System.Text.Json writes PascalCase when .NET Native drops [JsonPropertyName].
        var pascal = System.Text.RegularExpressions.Regex.Replace(
            FullV2, "\"([a-z])(\\w*)\":", m => $"\"{m.Groups[1].Value.ToUpperInvariant()}{m.Groups[2].Value}\":");
        Assert.Contains("\"ColumnSpan\":", pascal);

        Assert.Equal(ToJson(ConfigLoader.ParseJson(FullV2)), ToJson(ConfigLoader.ParseJson(pascal)));
    }

    [Fact]
    public void MissingIds_AreFilledWithoutCollidingAcrossPages()
    {
        var config = ConfigLoader.ParseJson("""
            {"defaultPageId":"gone","pages":[
              {"name":"A","items":[{"name":"x"},{"name":"y","id":" "}]},
              {"id":"page-1","name":"B","items":[{"name":"z","id":"item-1"}]}]}
            """);

        Assert.Equal(new[] { "page-2", "page-1" }, config.Pages.Select(p => p.Id));
        Assert.Equal(new[] { "item-2", "item-3", "item-1" }, config.Pages.SelectMany(p => p.Items).Select(i => i.Id));
        Assert.Equal("page-2", config.DefaultPageId);
    }

    [Theory]
    [InlineData("""{"schemaVersion":3}""", "schemaVersion 3")]
    [InlineData("""{"schemaVersion":0}""", "schemaVersion 0")]
    [InlineData("""{"schemaVersion":"2"}""", "schemaVersion must be a whole number")]
    [InlineData("""[]""", "must be a JSON object")]
    [InlineData("""{"pages":{}}""", "pages must be an array")]
    [InlineData("""{"pages":[null]}""", "pages[0] must be a JSON object")]
    [InlineData("""{"layout":[]}""", "layout must be a JSON object")]
    [InlineData("""{"layout":{"gap":1.5}}""", "layout.gap must be a whole number")]
    [InlineData("""{"focusLaunchedApps":"no"}""", "focusLaunchedApps must be true or false")]
    [InlineData("""{"items":[{"name":5}]}""", "items[0].name must be a string")]
    [InlineData("""{"items":[{"name":"\ud800"}]}""", "UTF-16")]
    [InlineData("""{"\ud800":1}""", "UTF-16")]
    [InlineData("""{"items":[{"type":"exee"}]}""", "items[0].type must be")]
    [InlineData("""{"items":[{"type":9}]}""", "items[0].type must be")]
    [InlineData("""{"pages":[{"name":"A","items":[{},{"rowSpan":"2"}]}]}""", "pages[0].items[1].rowSpan must be a whole number")]
    [InlineData("""{"items":[{}],"pages":[{"name":"A"}]}""", "both \"pages\" and top-level \"items\"")]
    public void MalformedFields_AreRejectedByName(string json, string expected)
    {
        var ex = Assert.ThrowsAny<JsonException>(() => ConfigLoader.ParseJson(json));

        Assert.Contains(expected, ex.Message);
    }

    [Theory]
    [InlineData("""{"layout":{"maxColumns":1}}""", "layout.maxColumns must be from 2 to 8, but is 1.")]
    [InlineData("""{"layout":{"cellSize":121}}""", "layout.cellSize must be from 48 to 120, but is 121.")]
    [InlineData("""{"layout":{"gap":-1}}""", "layout.gap must be from 0 to 24, but is -1.")]
    [InlineData("""{"layout":{"padding":17}}""", "layout.padding must be from 0 to 16, but is 17.")]
    [InlineData("""{"pages":[{"name":" "}]}""", "Page 1: name must not be empty.")]
    [InlineData("""{"pages":[{"name":"A","id":"p"},{"name":"B","id":"p"}]}""", "Page 2 (\"B\"): id \"p\" is already used by Page 1 (\"A\").")]
    [InlineData("""{"pages":[{"name":"A","items":[{"id":"i"}]},{"name":"B","items":[{"id":"i"}]}]}""", "Page 2 (\"B\"), item 1: id \"i\" is already used by Page 1 (\"A\"), item 1.")]
    [InlineData("""{"items":[{"name":"X","columnSpan":5}]}""", "Page 1 (\"Home\"), item 1 (\"X\"): columnSpan must be from 1 to 4, but is 5.")]
    [InlineData("""{"items":[{"name":"X","rowSpan":0}]}""", "Page 1 (\"Home\"), item 1 (\"X\"): rowSpan must be from 1 to 4, but is 0.")]
    public void BrokenRules_NameThePlaceAndTheRule(string json, string expected)
    {
        var ex = Assert.Throws<ConfigValidationException>(() => ConfigLoader.ParseJson(json));

        Assert.Contains(expected, Assert.Single(ex.Errors));
    }

    [Fact]
    public void DuplicatePageNames_AreAllowed()
    {
        var config = ConfigLoader.ParseJson("""{"pages":[{"name":"A"},{"name":"A"}]}""");

        Assert.Equal(new[] { "page-1", "page-2" }, config.Pages.Select(p => p.Id));
    }

    [Fact]
    public void LargestLayout_StillFitsTwoColumnsInTheNarrowestWidget()
    {
        const int minimumWidgetWidth = 300;

        Assert.True(2 * ConfigLimits.MaxCellSize + ConfigLimits.MaxGap + 2 * ConfigLimits.MaxPadding <= minimumWidgetWidth);
    }

    [Fact]
    public void SampleConfig_IsValidV2AndShowsEveryTilePreset()
    {
        var config = ConfigLoader.ParseJson(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "config.sample.json")));

        Assert.True(config.Pages.Count > 1);
        var spans = config.Pages.SelectMany(p => p.Items).Select(i => (i.ColumnSpan, i.RowSpan)).ToHashSet();
        Assert.Superset(new HashSet<(int, int)> { (1, 1), (2, 1), (2, 2) }, spans);
    }
}
