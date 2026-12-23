using System;
using System.Collections.Generic;
using LaunchDeck.Companion.Localization;
using LaunchDeck.Shared;

namespace LaunchDeck.Companion.Editor;

public class EditorModel
{
    private LaunchDeckConfig _config = new();

    /// <summary>Items on the default page. Other pages and layout settings are kept as loaded.</summary>
    public List<LaunchItemConfig> Items => _config.DefaultPage.Items;
    /// <summary>Why the existing config could not be read, or null. The editor starts empty when set.</summary>
    public string? LoadError { get; private set; }

    public int SelectedIndex { get; set; } = -1;

    public bool FocusLaunchedApps
    {
        get => _config.FocusLaunchedApps;
        set => _config.FocusLaunchedApps = value;
    }

    public void Load(string configPath)
    {
        var result = ConfigLoader.Load(configPath);
        _config = result.Config ?? new LaunchDeckConfig();
        LoadError = result.ErrorMessage;
        SelectedIndex = Items.Count > 0 ? 0 : -1;
    }

    public void AddExe()
    {
        Items.Add(new LaunchItemConfig
        {
            Id = LaunchItemConfig.NewId(),
            Name = "New App",
            Type = LaunchItemType.Exe,
            Path = ""
        });
        SelectedIndex = Items.Count - 1;
    }

    public void AddExe(string path, string displayName)
    {
        Items.Add(new LaunchItemConfig
        {
            Id = LaunchItemConfig.NewId(),
            Name = displayName,
            Type = LaunchItemType.Exe,
            Path = path
        });
        SelectedIndex = Items.Count - 1;
    }

    public void AddUrl()
    {
        Items.Add(new LaunchItemConfig
        {
            Id = LaunchItemConfig.NewId(),
            Name = "New URL",
            Type = LaunchItemType.Url,
            Path = "https://"
        });
        SelectedIndex = Items.Count - 1;
    }

    public void AddStore()
    {
        Items.Add(new LaunchItemConfig
        {
            Id = LaunchItemConfig.NewId(),
            Name = "New Store App",
            Type = LaunchItemType.Store,
            Path = ""
        });
        SelectedIndex = Items.Count - 1;
    }

    public void AddStore(string name, string path)
    {
        Items.Add(new LaunchItemConfig
        {
            Id = LaunchItemConfig.NewId(),
            Name = name,
            Type = LaunchItemType.Store,
            Path = path
        });
        SelectedIndex = Items.Count - 1;
    }

    public bool Remove(int index)
    {
        if (index < 0 || index >= Items.Count) return false;
        Items.RemoveAt(index);
        SelectedIndex = Items.Count == 0 ? -1 : Math.Clamp(index, 0, Items.Count - 1);
        return true;
    }

    public bool MoveUp(int index)
    {
        if (index <= 0 || index >= Items.Count) return false;
        (Items[index], Items[index - 1]) = (Items[index - 1], Items[index]);
        SelectedIndex = index - 1;
        return true;
    }

    public bool MoveDown(int index)
    {
        if (index < 0 || index >= Items.Count - 1) return false;
        (Items[index], Items[index + 1]) = (Items[index + 1], Items[index]);
        SelectedIndex = index + 1;
        return true;
    }

    public List<string> Validate()
    {
        var errors = new List<string>();
        for (int i = 0; i < Items.Count; i++)
        {
            var item = Items[i];
            if (string.IsNullOrWhiteSpace(item.Name))
                errors.Add(Strings.Format("ValidationEmptyName", i + 1));

            if (string.IsNullOrWhiteSpace(item.Path))
            {
                errors.Add(Strings.Format("ValidationEmptyPath", i + 1, item.Name));
                continue;
            }

            if (item.Type == LaunchItemType.Url &&
                !item.Path.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
                !item.Path.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                errors.Add(Strings.Format("ValidationUrlScheme", i + 1, item.Name));
            }

            if (item.Type == LaunchItemType.Store &&
                !item.Path.StartsWith(@"shell:AppsFolder\", StringComparison.OrdinalIgnoreCase))
            {
                errors.Add(Strings.Format("ValidationStorePrefix", i + 1, item.Name));
            }
        }
        return errors;
    }

    public void Save(string configPath, Action? onSaved = null)
    {
        Log.Write($"EditorModel.Save: path={configPath} items={Items.Count}");
        try
        {
            ConfigLoader.Save(configPath, _config);
        }
        catch (Exception ex)
        {
            Log.Write($"EditorModel.Save: FAILED — {ex.Message}");
            throw;
        }
        onSaved?.Invoke();
    }
}
