using System.IO;
using LaunchDeck.Shared;
using Xunit;

namespace LaunchDeck.Tests;

public class ConfigModelsTests
{
    [Fact]
    public void Deserialize_ValidConfig_ReturnsItems()
    {
        var json = """
        {
          "items": [
            { "name": "Notepad", "type": "exe", "path": "C:\\Windows\\notepad.exe" },
            { "name": "Google", "type": "url", "path": "https://google.com" }
          ]
        }
        """;

        var config = ConfigLoader.ParseJson(json);

        Assert.NotNull(config);
        Assert.Equal(2, config.DefaultPage.Items.Count);
        Assert.True(config.FocusLaunchedApps);
        Assert.Equal("Notepad", config.DefaultPage.Items[0].Name);
        Assert.Equal(LaunchItemType.Exe, config.DefaultPage.Items[0].Type);
        Assert.Equal("C:\\Windows\\notepad.exe", config.DefaultPage.Items[0].Path);
        Assert.Null(config.DefaultPage.Items[0].Args);
        Assert.Null(config.DefaultPage.Items[0].Icon);
    }

    [Fact]
    public void Deserialize_WithOptionalFields_ParsesCorrectly()
    {
        var json = """
        {
          "items": [
            {
              "name": "Discord",
              "type": "exe",
              "path": "C:\\Discord\\Update.exe",
              "args": "--processStart Discord.exe",
              "icon": "C:\\icons\\discord.png"
            }
          ]
        }
        """;

        var config = ConfigLoader.ParseJson(json);

        Assert.Equal("--processStart Discord.exe", config.DefaultPage.Items[0].Args);
        Assert.Equal("C:\\icons\\discord.png", config.DefaultPage.Items[0].Icon);
    }

    [Fact]
    public void Deserialize_FocusLaunchedApps_ParsesCorrectly()
    {
        var json = """
        {
          "focusLaunchedApps": true,
          "items": []
        }
        """;

        var config = ConfigLoader.ParseJson(json);

        Assert.True(config.FocusLaunchedApps);
    }

    [Fact]
    public void Deserialize_FocusLaunchedApps_CanBeDisabled()
    {
        var json = """
        {
          "focusLaunchedApps": false,
          "items": []
        }
        """;

        var config = ConfigLoader.ParseJson(json);

        Assert.False(config.FocusLaunchedApps);
    }

    [Fact]
    public void Deserialize_EmptyItems_ReturnsEmptyList()
    {
        var json = """{ "items": [] }""";

        var config = ConfigLoader.ParseJson(json);

        Assert.NotNull(config);
        Assert.Empty(config.DefaultPage.Items);
    }

    [Fact]
    public void Deserialize_AllTypes_ParsesCorrectly()
    {
        var json = """
        {
          "items": [
            { "name": "App", "type": "exe", "path": "app.exe" },
            { "name": "Site", "type": "url", "path": "https://example.com" },
            { "name": "Store", "type": "store", "path": "spotify:" }
          ]
        }
        """;

        var config = ConfigLoader.ParseJson(json);

        Assert.Equal(LaunchItemType.Exe, config.DefaultPage.Items[0].Type);
        Assert.Equal(LaunchItemType.Url, config.DefaultPage.Items[1].Type);
        Assert.Equal(LaunchItemType.Store, config.DefaultPage.Items[2].Type);
    }

    [Fact]
    public void ConfigLoader_MissingFile_ReturnsFileNotFound()
    {
        var result = ConfigLoader.Load("C:\\nonexistent\\path\\config.json");
        Assert.Equal(ConfigLoadStatus.FileNotFound, result.Status);
        Assert.Null(result.Config);
    }

    [Fact]
    public void ConfigLoader_ValidFile_ReturnsSuccess()
    {
        var tempFile = Path.GetTempFileName();
        File.WriteAllText(tempFile, """{ "items": [{ "name": "Test", "type": "exe", "path": "test.exe" }] }""");

        try
        {
            var result = ConfigLoader.Load(tempFile);
            Assert.Equal(ConfigLoadStatus.Success, result.Status);
            Assert.NotNull(result.Config);
            Assert.Single(result.Config!.DefaultPage.Items);
        }
        finally
        {
            File.Delete(tempFile);
        }
    }

    [Fact]
    public void ConfigLoader_MalformedJson_ReturnsParseError()
    {
        var tempFile = Path.GetTempFileName();
        File.WriteAllText(tempFile, "{ not valid json }}}");

        try
        {
            var result = ConfigLoader.Load(tempFile);
            Assert.Equal(ConfigLoadStatus.ParseError, result.Status);
            Assert.NotNull(result.ErrorMessage);
            Assert.Null(result.Config);
        }
        finally
        {
            File.Delete(tempFile);
        }
    }

    [Fact]
    public void ConfigLoader_Save_WritesValidJson()
    {
        var config = new LaunchDeckConfig
        {
            Pages = { [0] = new() { Id = "home", Name = "Home", Items =
            {
                new() { Name = "Test", Type = LaunchItemType.Exe, Path = @"C:\test.exe" }
            } } }
        };
        var tempFile = Path.GetTempFileName();

        try
        {
            ConfigLoader.Save(tempFile, config);
            var result = ConfigLoader.Load(tempFile);
            Assert.Equal(ConfigLoadStatus.Success, result.Status);
            Assert.Single(result.Config!.DefaultPage.Items);
            Assert.Equal("Test", result.Config.DefaultPage.Items[0].Name);
        }
        finally
        {
            File.Delete(tempFile);
        }
    }

    [Fact]
    public void ConfigLoader_Save_PreservesAllFields()
    {
        var config = new LaunchDeckConfig
        {
            FocusLaunchedApps = true,
            Pages = { [0] = new() { Id = "home", Name = "Home", Items =
            {
                new()
                {
                    Name = "Discord",
                    Type = LaunchItemType.Exe,
                    Path = @"C:\Discord\Update.exe",
                    Args = "--processStart Discord.exe",
                    Icon = @"C:\icons\discord.png"
                }
            } } }
        };
        var tempFile = Path.GetTempFileName();

        try
        {
            ConfigLoader.Save(tempFile, config);
            var result = ConfigLoader.Load(tempFile);
            Assert.True(result.Config!.FocusLaunchedApps);
            Assert.Equal("--processStart Discord.exe", result.Config!.DefaultPage.Items[0].Args);
            Assert.Equal(@"C:\icons\discord.png", result.Config.DefaultPage.Items[0].Icon);
        }
        finally
        {
            File.Delete(tempFile);
        }
    }
}
