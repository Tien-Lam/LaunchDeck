using LaunchDeck.Companion;
using LaunchDeck.Companion.Editor;
using LaunchDeck.Shared;

namespace LaunchDeck.Tests;

public sealed class EditorSaveTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("launchdeck-editor-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void Save_KeepsOtherPagesLayoutAndIds()
    {
        var path = Path.Combine(_dir, "config.json");
        File.WriteAllText(path, """
            {"schemaVersion":2,"defaultPageId":"b","layout":{"maxColumns":6},"pages":[
              {"id":"a","name":"A","items":[{"id":"1","name":"One","path":"1.exe","columnSpan":2}]},
              {"id":"b","name":"B","items":[{"id":"2","name":"Two","path":"2.exe"}]}]}
            """);
        var model = new EditorModel();
        model.Load(path);
        model.Add(LaunchItemType.Exe, "Three", "3.exe");

        model.Save(path);

        var saved = ConfigLoader.Load(path).Config!;
        Assert.Equal(6, saved.Layout.MaxColumns);
        Assert.Equal("b", saved.DefaultPageId);
        Assert.Equal(2, Assert.Single(saved.Pages[0].Items).ColumnSpan);
        Assert.Equal(new[] { "Two", "Three" }, saved.Pages[1].Items.Select(i => i.Name));
        Assert.Equal("2", saved.Pages[1].Items[0].Id);
    }

    [Fact]
    public void AddedItem_DoesNotReuseTheIdOfARemovedOne()
    {
        var path = Path.Combine(_dir, "config.json");
        File.WriteAllText(path, """{"items":[{"name":"One","path":"1.exe"}]}""");
        var model = new EditorModel();
        model.Load(path);
        var removedId = model.Items[0].Id;
        model.Remove(removedId);
        model.Add(LaunchItemType.Url, "Site", "https://example.com");

        model.Save(path);

        Assert.NotEqual(removedId, ConfigLoader.Load(path).Config!.DefaultPage.Items[0].Id);
    }

    [Fact]
    public void FailedSave_StaysDirtyShowsTheReasonAndDoesNotNotify()
    {
        // A file where the directory should be makes the save fail.
        var blocker = Path.Combine(_dir, "blocker");
        File.WriteAllText(blocker, "");
        var notified = false;
        string? shown = null;
        var vm = new EditorViewModel(Path.Combine(blocker, "config.json"), () => notified = true)
        {
            ShowErrorAction = (message, _) => shown = message
        };
        vm.FocusLaunchedApps = false;

        Assert.False(vm.TrySave());

        Assert.True(vm.IsDirty);
        Assert.False(notified);
        Assert.Contains("config.json", shown);
    }

    [Fact]
    public void ErrorsInTheLog_LeaveOutPaths()
    {
        var error = new ConfigSaveException(@"C:\Users\Someone\config.json", new UnauthorizedAccessException("Someone"));

        var text = Log.Describe(error);

        Assert.StartsWith("ConfigSaveException (0x", text);
        Assert.Contains("UnauthorizedAccessException (0x80070005)", text);
        Assert.DoesNotContain("Someone", text);
    }

    [Fact]
    public void UnreadableConfig_TellsTheUserWhyTheListIsEmpty()
    {
        var path = Path.Combine(_dir, "config.json");
        File.WriteAllText(path, """{"items":[{"id":"a","name":"One"},{"id":"a","name":"Copy"}]}""");
        string? shown = null;
        var vm = new EditorViewModel(path, null) { ShowErrorAction = (message, _) => shown = message };

        Assert.True(vm.ShowLoadError());

        Assert.Empty(vm.Tiles);
        Assert.Contains("\"a\" is already used", shown);
    }

    // Prevents: a config that a sync or backup tool holds for a moment being replaced with an empty one.
    [Fact]
    public void ConfigInUse_CanNeitherBeEditedNorSavedOver()
    {
        const string json = """{"items":[{"name":"One","path":"1.exe"}]}""";
        var path = Path.Combine(_dir, "config.json");
        File.WriteAllText(path, json);
        string? shown = null;
        var model = new EditorModel();
        EditorViewModel vm;
        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            model.Load(path);
            vm = new EditorViewModel(path, null) { ShowErrorAction = (message, _) => shown = message };
        }

        Assert.False(vm.ShowLoadError());
        Assert.DoesNotContain(".invalid", shown);
        Assert.Throws<InvalidOperationException>(() => model.Save(path));
        Assert.Equal(json, File.ReadAllText(path));
    }

    // Prevents: changes made in a text editor, or by a sync tool, being replaced without a word.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AConfigChangedElsewhere_IsOnlyReplacedAfterAsking(bool agree)
    {
        var path = Path.Combine(_dir, "config.json");
        File.WriteAllText(path, """{"items":[{"name":"One","path":"1.exe"}]}""");
        var asked = 0;
        var vm = new EditorViewModel(path, null) { ConfirmAction = (_, _) => { asked++; return agree; } };
        vm.FocusLaunchedApps = false;
        // The editor's own saves don't count.
        Assert.True(vm.TrySave());
        vm.FocusLaunchedApps = true;
        Assert.True(vm.TrySave());
        Assert.Equal(0, asked);

        const string other = """{"items":[{"name":"Other","path":"2.exe"}]}""";
        File.WriteAllText(path, other);
        vm.FocusLaunchedApps = false;

        Assert.Equal(agree, vm.TrySave());
        Assert.Equal(1, asked);
        Assert.Equal(!agree, vm.IsDirty);
        Assert.Equal(!agree, File.ReadAllText(path) == other);
    }

    // Prevents: a damaged config that can't be replaced with an empty one, because nothing was changed.
    [Fact]
    public void ADamagedConfig_CanBeReplacedRightAway()
    {
        var path = Path.Combine(_dir, "config.json");
        File.WriteAllText(path, "{");
        var vm = new EditorViewModel(path, null);

        Assert.True(vm.SaveCommand.CanExecute(null));
        vm.SaveCommand.Execute(null);

        Assert.False(vm.SaveCommand.CanExecute(null));
        Assert.Equal(ConfigLoadStatus.Success, ConfigLoader.Load(path).Status);
    }

    [Fact]
    public void DecliningValidationWarnings_DoesNotCountAsSaved()
    {
        var path = Path.Combine(_dir, "config.json");
        File.WriteAllText(path, """{"items":[{"name":"No path"}]}""");
        var vm = new EditorViewModel(path, null) { ConfirmAction = (_, _) => false };
        vm.FocusLaunchedApps = false;

        // The window stays open on false, so declining no longer discards the changes.
        Assert.False(vm.TrySave());
        Assert.True(vm.IsDirty);
    }
}
