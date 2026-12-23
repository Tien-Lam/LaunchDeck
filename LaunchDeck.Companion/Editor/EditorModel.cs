using System;
using System.Collections.Generic;
using LaunchDeck.Companion.Localization;
using LaunchDeck.Shared;

namespace LaunchDeck.Companion.Editor;

/// <summary>Something about an item that would stop it from launching.</summary>
public enum ItemIssue
{
    EmptyName,
    EmptyPath,
    UrlScheme,
    StorePrefix
}

/// <summary>
/// The config being edited, plus the current page and selected item. Holds no UI types.
/// Nothing is written to disk until <see cref="Save"/>.
/// </summary>
public class EditorModel
{
    private LaunchDeckConfig _config = new();
    private string _currentPageId;

    public EditorModel()
    {
        _currentPageId = _config.DefaultPageId;
    }

    public IReadOnlyList<LaunchPageConfig> Pages => _config.Pages;

    public string DefaultPageId => _config.DefaultPageId;

    public LayoutConfig Layout => _config.Layout;

    public LaunchPageConfig CurrentPage => _config.Pages.Find(p => p.Id == _currentPageId) ?? _config.DefaultPage;

    /// <summary>Items on the current page.</summary>
    public IReadOnlyList<LaunchItemConfig> Items => CurrentPage.Items;

    /// <summary>Always an item on the current page, or null. An ID, so it survives reordering.</summary>
    public string? SelectedItemId { get; private set; }

    public LaunchItemConfig? SelectedItem => SelectedItemId == null ? null : Find(SelectedItemId);

    /// <summary>Why the existing config could not be read, or null. The editor starts empty when set.</summary>
    public string? LoadError { get; private set; }

    /// <summary>True when there are changes to save. Selecting items and switching pages don't count.</summary>
    public bool IsDirty { get; private set; }

    public bool FocusLaunchedApps
    {
        get => _config.FocusLaunchedApps;
        set
        {
            if (_config.FocusLaunchedApps == value) return;
            _config.FocusLaunchedApps = value;
            IsDirty = true;
        }
    }

    public void Load(string configPath)
    {
        var result = ConfigLoader.Load(configPath);
        _config = result.Config ?? new LaunchDeckConfig();
        LoadError = result.ErrorMessage;
        _currentPageId = _config.DefaultPageId;
        SelectedItemId = null;
        IsDirty = false;
    }

    public PageLayout Arrange(double viewportWidth) => GridLayout.Arrange(Items, Layout, viewportWidth);

    /// <summary>Shows another page and clears the selection.</summary>
    public bool SelectPage(string pageId)
    {
        if (pageId == CurrentPage.Id || !_config.Pages.Exists(p => p.Id == pageId)) return false;
        _currentPageId = pageId;
        SelectedItemId = null;
        return true;
    }

    /// <summary>Selects an item on the current page, or nothing when it isn't there.</summary>
    public void SelectItem(string? itemId) =>
        SelectedItemId = itemId != null && Find(itemId) != null ? itemId : null;

    /// <summary>Adds an item to the end of the current page and selects it.</summary>
    public LaunchItemConfig Add(LaunchItemType type, string name, string path)
    {
        var item = new LaunchItemConfig { Id = LaunchItemConfig.NewId(), Name = name, Type = type, Path = path };
        CurrentPage.Items.Add(item);
        SelectedItemId = item.Id;
        IsDirty = true;
        return item;
    }

    /// <summary>Changes an item's launch fields. Use <see cref="Move"/> to change its place.</summary>
    public bool Update(string itemId, Action<LaunchItemConfig> change)
    {
        var item = Find(itemId);
        if (item == null) return false;
        change(item);
        IsDirty = true;
        return true;
    }

    /// <summary>Removes an item. If it was selected, the item that takes its place is selected instead.</summary>
    public bool Remove(string itemId)
    {
        var items = CurrentPage.Items;
        var index = items.FindIndex(i => i.Id == itemId);
        if (index < 0) return false;

        items.RemoveAt(index);
        if (SelectedItemId == itemId)
            SelectedItemId = items.Count == 0 ? null : items[Math.Min(index, items.Count - 1)].Id;
        IsDirty = true;
        return true;
    }

    /// <summary>Moves an item one place earlier (-1) or later (1) in the page's order.</summary>
    public bool Move(string itemId, int direction)
    {
        if (!CanMove(itemId, direction)) return false;

        // Inserting before the item two places on moves an item one place later.
        var index = CurrentPage.Items.FindIndex(i => i.Id == itemId);
        return Apply(LayoutEditor.PlanMove(_config, itemId, CurrentPage.Id, direction < 0 ? index - 1 : index + 2));
    }

    public bool CanMove(string itemId, int direction)
    {
        var index = CurrentPage.Items.FindIndex(i => i.Id == itemId);
        return index >= 0 && (direction < 0 ? index > 0 : index < Items.Count - 1);
    }

    private bool Apply(LayoutEditResult plan)
    {
        if (plan.Change == null || plan.Change.IsEmpty) return false;
        if (LayoutEditor.Apply(_config, plan.Change) != LayoutEditError.None) return false;
        IsDirty = true;
        return true;
    }

    public static List<ItemIssue> GetIssues(LaunchItemConfig item)
    {
        var issues = new List<ItemIssue>();
        if (string.IsNullOrWhiteSpace(item.Name))
            issues.Add(ItemIssue.EmptyName);

        if (string.IsNullOrWhiteSpace(item.Path))
            issues.Add(ItemIssue.EmptyPath);
        else if (item.Type == LaunchItemType.Url &&
                 !item.Path.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
                 !item.Path.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            issues.Add(ItemIssue.UrlScheme);
        else if (item.Type == LaunchItemType.Store &&
                 !item.Path.StartsWith(@"shell:AppsFolder\", StringComparison.OrdinalIgnoreCase))
            issues.Add(ItemIssue.StorePrefix);

        return issues;
    }

    /// <summary>Warnings for every page. Items are numbered within their page.</summary>
    public List<string> Validate()
    {
        var warnings = new List<string>();
        foreach (var page in _config.Pages)
        {
            for (var i = 0; i < page.Items.Count; i++)
            {
                foreach (var issue in GetIssues(page.Items[i]))
                {
                    var warning = Strings.Format("Validation" + issue, i + 1, page.Items[i].Name);
                    warnings.Add(_config.Pages.Count == 1 ? warning : Strings.Format("ValidationOnPage", page.Name, warning));
                }
            }
        }
        return warnings;
    }

    public void Save(string configPath, Action? onSaved = null)
    {
        Log.Write($"EditorModel.Save: path={configPath} pages={_config.Pages.Count}");
        try
        {
            ConfigLoader.Save(configPath, _config);
        }
        catch (Exception ex)
        {
            Log.Write($"EditorModel.Save: FAILED — {ex.Message}");
            throw;
        }
        IsDirty = false;
        onSaved?.Invoke();
    }

    private LaunchItemConfig? Find(string itemId) => CurrentPage.Items.Find(i => i.Id == itemId);
}
