using LaunchDeck.Shared;

namespace LaunchDeck.Tests;

public sealed class ConfigSaveTests : IDisposable
{
    private const string V1 = """{"items":[{"name":"Old","type":"exe","path":"old.exe"}]}""";

    private readonly string _dir = Directory.CreateTempSubdirectory("launchdeck-save-").FullName;
    private readonly string _path;

    public ConfigSaveTests() => _path = Path.Combine(_dir, "config.json");

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static LaunchDeckConfig ConfigWith(string name)
    {
        var config = new LaunchDeckConfig();
        config.DefaultPage.Items.Add(new LaunchItemConfig { Name = name, Path = "app.exe" });
        return config;
    }

    private string[] FileNames() => Directory.GetFiles(_dir).Select(f => Path.GetFileName(f)!).Order().ToArray();

    [Fact]
    public void Load_DoesNotUpgradeTheFile()
    {
        File.WriteAllText(_path, V1);

        ConfigLoader.Load(_path);

        Assert.Equal(V1, File.ReadAllText(_path));
        Assert.Equal(new[] { "config.json" }, FileNames());
    }

    // Prevents: the editor ending without a message, and the widget calling a valid file invalid.
    [Fact]
    public void Load_WhileAnotherProgramHoldsTheFile_IsALoadErrorWithTheReason()
    {
        File.WriteAllText(_path, V1);
        using var held = new FileStream(_path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        var result = ConfigLoader.Load(_path);

        Assert.Equal(ConfigLoadStatus.LoadError, result.Status);
        Assert.False(string.IsNullOrEmpty(result.ErrorMessage));
        Assert.Null(result.Config);
    }

    [Fact]
    public void Save_CreatesMissingDirectory()
    {
        var nested = Path.Combine(_dir, "new", "config.json");

        ConfigLoader.Save(nested, ConfigWith("A"));

        Assert.Equal("A", ConfigLoader.Load(nested).Config!.DefaultPage.Items[0].Name);
    }

    [Fact]
    public void Save_ReplacesTheFileAndKeepsThePreviousVersion()
    {
        File.WriteAllText(_path, V1);

        ConfigLoader.Save(_path, ConfigWith("First"));
        Assert.Equal(V1, File.ReadAllText(ConfigLoader.GetBackupPath(_path)));

        ConfigLoader.Save(_path, ConfigWith("Second"));
        Assert.Equal("First", ConfigLoader.Load(ConfigLoader.GetBackupPath(_path)).Config!.DefaultPage.Items[0].Name);
        Assert.Equal("Second", ConfigLoader.Load(_path).Config!.DefaultPage.Items[0].Name);
        Assert.Equal(new[] { "config.json", "config.json.bak" }, FileNames());
    }

    [Fact]
    public void Save_OverUnreadableFile_KeepsItAndTheLastGoodBackup()
    {
        File.WriteAllText(_path, V1);
        ConfigLoader.Save(_path, ConfigWith("First"));
        File.WriteAllText(_path, "{ broken by hand");

        ConfigLoader.Save(_path, ConfigWith("Second"));

        Assert.Equal(V1, File.ReadAllText(ConfigLoader.GetBackupPath(_path)));
        Assert.Equal("{ broken by hand", File.ReadAllText(ConfigLoader.GetInvalidPath(_path)));
        Assert.Equal("Second", ConfigLoader.Load(_path).Config!.DefaultPage.Items[0].Name);
    }

    [Theory]
    [InlineData(1)] // writing the backup
    [InlineData(2)] // replacing the config
    public void Save_WhenAReplaceFails_LeavesTheConfigAndNoTempFiles(int failingCall)
    {
        File.WriteAllText(_path, V1);
        var calls = 0;

        var ex = Assert.Throws<ConfigSaveException>(() => ConfigLoader.Save(_path, ConfigWith("New"), (source, destination) =>
        {
            if (++calls == failingCall)
                throw new IOException("disk says no");
            File.Move(source, destination, overwrite: true);
        }));

        Assert.Contains(_path, ex.Message);
        Assert.Contains("disk says no", ex.Message);
        Assert.Equal(V1, File.ReadAllText(_path));
        Assert.DoesNotContain(FileNames(), n => n.EndsWith(".tmp"));
    }

    [Fact]
    public void Save_WhileAnotherProcessHoldsTheConfig_FailsAndLeavesItIntact()
    {
        // Uses the real Windows replace, which cannot rename over a file opened without delete sharing.
        File.WriteAllText(_path, V1);
        using (new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Assert.Throws<ConfigSaveException>(() => ConfigLoader.Save(_path, ConfigWith("New")));
        }

        Assert.Equal(V1, File.ReadAllText(_path));
        Assert.DoesNotContain(FileNames(), n => n.EndsWith(".tmp"));
    }

    [Fact]
    public void Save_AfterClearingReadOnly_SucceedsAgain()
    {
        File.WriteAllText(_path, V1);
        File.SetAttributes(_path, FileAttributes.ReadOnly);
        Assert.Throws<ConfigSaveException>(() => ConfigLoader.Save(_path, ConfigWith("New")));

        File.SetAttributes(_path, FileAttributes.Normal);
        ConfigLoader.Save(_path, ConfigWith("New"));

        Assert.Equal("New", ConfigLoader.Load(_path).Config!.DefaultPage.Items[0].Name);
    }

    [Fact]
    public void Save_IgnoresLeftoverTempFileFromACrash()
    {
        File.WriteAllText(_path, V1);
        File.WriteAllText(_path + ".tmp", new string('x', 100_000));

        ConfigLoader.Save(_path, ConfigWith("New"));

        Assert.Equal("New", ConfigLoader.Load(_path).Config!.DefaultPage.Items[0].Name);
        Assert.Equal(new[] { "config.json", "config.json.bak" }, FileNames());
    }

    [Fact]
    public void Save_InvalidConfig_WritesNothing()
    {
        File.WriteAllText(_path, V1);
        var config = ConfigWith("Wide");
        config.DefaultPage.Items[0].ColumnSpan = 9;

        Assert.Throws<ConfigValidationException>(() => ConfigLoader.Save(_path, config));

        Assert.Equal(V1, File.ReadAllText(_path));
        Assert.Equal(new[] { "config.json" }, FileNames());
    }
}
