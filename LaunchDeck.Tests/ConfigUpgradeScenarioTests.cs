using System.Text.Json;
using LaunchDeck.Companion.Editor;
using LaunchDeck.Shared;

namespace LaunchDeck.Tests;

/// <summary>Whole paths from a version 1 file through the editor and a save to what the widget shows.</summary>
public sealed class ConfigUpgradeScenarioTests : IDisposable
{
    private const string V1 = """
        {
          "focusLaunchedApps": false,
          "items": [
            {"name":"Editor","type":"exe","path":"C:\\e.exe","args":"-n","icon":"C:\\e.png"},
            {"name":"Site","type":"url","path":"https://example.com"},
            {"name":"Game","type":"store","path":"shell:AppsFolder\\Game!App"}
          ]
        }
        """;

    private readonly string _dir = Directory.CreateTempSubdirectory("launchdeck-upgrade-").FullName;
    private readonly WidgetState _widget = new();
    private readonly string _path;

    public ConfigUpgradeScenarioTests()
    {
        _path = Path.Combine(_dir, "config.json");
        File.WriteAllText(_path, V1);
        _widget.Resize(400);
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    /// <summary>Loads the file as the companion does and hands it to the widget as JSON.</summary>
    private void Reload(WidgetState widget)
    {
        var result = ConfigLoader.Load(_path);
        var received = result.Config == null ? null : ConfigLoader.ParseJson(JsonSerializer.Serialize(result.Config));
        Assert.True(widget.CompleteLoad(widget.BeginLoad(), result.Status, received, result.ErrorMessage));
    }

    // Prevents: an edit, the save or the hand-over to the widget losing part of an upgraded config.
    [Fact]
    public void V1Config_EditedAndSaved_ReachesTheWidgetComplete()
    {
        Reload(_widget);
        Assert.Equal(new[] { "item-1", "item-2", "item-3" }, _widget.CurrentPage!.Items.Select(i => i.Id));

        var editor = new EditorModel();
        editor.Load(_path);
        var games = editor.AddPage("Games");
        editor.SelectPage("home");
        Assert.True(editor.MoveToPage("item-3", games.Id));
        Assert.True(editor.Move("item-2", -1));
        Assert.True(editor.Resize("item-1", 2, 1));
        Assert.True(editor.SetMaxColumns(3));
        Assert.True(editor.SetShowLabels(false));
        editor.SelectPage(games.Id);
        Assert.True(editor.Resize("item-3", 2, 2));
        Assert.True(editor.SetDefaultPage(games.Id));
        var empty = editor.AddPage("Empty");
        Assert.True(editor.MovePage(empty.Id, -1));
        editor.Save(_path);
        // A widget that is already open stays on its page, so start again to see the default one.
        var reopened = new WidgetState();
        reopened.Resize(400);
        Reload(reopened);

        using var file = JsonDocument.Parse(File.ReadAllText(_path));
        Assert.Equal(2, file.RootElement.GetProperty("schemaVersion").GetInt32());
        Assert.Equal(V1, File.ReadAllText(ConfigLoader.GetBackupPath(_path)));

        var config = reopened.Config!;
        Assert.False(config.FocusLaunchedApps);
        Assert.Equal((3, false), (config.Layout.MaxColumns, config.Layout.ShowLabels));
        Assert.Equal(new[] { "home", empty.Id, games.Id }, config.Pages.Select(p => p.Id));
        Assert.Equal(new[] { "Home", "Empty", "Games" }, config.Pages.Select(p => p.Name));
        Assert.Equal(games.Id, reopened.CurrentPage!.Id);
        Assert.Equal(("item-3", 2, 2), Assert.Single(reopened.Layout!.Placements.Select(p => (p.ItemId, p.ColumnSpan, p.RowSpan))));
        Assert.Equal(
            new (string, string, LaunchItemType, string, string?, string?)[]
            {
                ("item-2", "Site", LaunchItemType.Url, "https://example.com", null, null),
                ("item-1", "Editor", LaunchItemType.Exe, @"C:\e.exe", "-n", @"C:\e.png"),
                ("item-3", "Game", LaunchItemType.Store, @"shell:AppsFolder\Game!App", null, null),
            },
            config.Pages.SelectMany(p => p.Items).Select(i => (i.Id, i.Name, i.Type, i.Path, i.Args, i.Icon)));

        Assert.True(reopened.SelectPage("home"));
        Assert.Equal(new[] { ("item-2", 0, 1), ("item-1", 1, 2) },
            reopened.Layout!.Placements.Select(p => (p.ItemId, p.Column, p.ColumnSpan)));
    }

    // Prevents: the documented way back from a damaged config not working after an upgrade.
    [Fact]
    public void DamagedConfig_RecoversFromTheBackup()
    {
        var editor = new EditorModel();
        editor.Load(_path);
        editor.Rename("item-1", "Renamed");
        editor.Save(_path);
        Reload(_widget);
        Assert.Equal("Renamed", _widget.CurrentPage!.Items[0].Name);

        File.WriteAllText(_path, """{"schemaVersion":2,"pages":[""");
        Reload(_widget);
        Assert.Equal(WidgetStatus.InvalidConfig, _widget.Status);
        Assert.NotNull(_widget.Error);

        File.Copy(ConfigLoader.GetBackupPath(_path), _path, overwrite: true);
        Reload(_widget);
        Assert.Equal(WidgetStatus.Ready, _widget.Status);
        Assert.Equal(new[] { "Editor", "Site", "Game" }, _widget.CurrentPage!.Items.Select(i => i.Name));
    }
}
