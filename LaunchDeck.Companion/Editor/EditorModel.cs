using System;
using System.Collections.Generic;
using System.IO;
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
/// Changes can be undone. Nothing is written to disk until <see cref="Save"/>.
/// </summary>
public class EditorModel
{
    private readonly EditorHistory _history = new();
    private LaunchDeckConfig _config = new();
    private string _currentPageId;
    private int _revision;
    private int _savedRevision;
    private int _lastRevision;
    private string? _typingIn;
    /// <summary>The file's text when it was last loaded or saved here, or null if there was none.</summary>
    private string? _knownText;

    public EditorModel()
    {
        _currentPageId = _config.DefaultPageId;
    }

    public IReadOnlyList<LaunchPageConfig> Pages => _config.Pages;

    public string DefaultPageId => _config.DefaultPageId;

    public LayoutConfig Layout => _config.Layout;

    public LaunchPageConfig CurrentPage => FindPage(_currentPageId) ?? _config.DefaultPage;

    /// <summary>Items on the current page.</summary>
    public IReadOnlyList<LaunchItemConfig> Items => CurrentPage.Items;

    /// <summary>Always an item on the current page, or null. An ID, so it survives reordering.</summary>
    public string? SelectedItemId { get; private set; }

    public LaunchItemConfig? SelectedItem => SelectedItemId == null ? null : Find(SelectedItemId);

    /// <summary>Why the existing config could not be read, or null. The editor starts empty when set.</summary>
    public string? LoadError { get; private set; }

    /// <summary>
    /// The config exists but could not be opened, for example because another program is using it. Unlike a damaged one,
    /// it can be fine, so it must not be replaced with an empty one. The editor closes instead.
    /// </summary>
    public bool IsUnavailable { get; private set; }

    /// <summary>
    /// True when there are changes to save. Undoing back to the saved state makes this false again.
    /// Selecting items and switching pages don't count.
    /// </summary>
    public bool IsDirty => _revision != _savedRevision;

    public bool CanUndo => _history.CanUndo;

    public bool CanRedo => _history.CanRedo;

    public bool FocusLaunchedApps
    {
        get => _config.FocusLaunchedApps;
        set
        {
            if (_config.FocusLaunchedApps != value)
                Change(() => _config.FocusLaunchedApps = value);
        }
    }

    public void Load(string configPath)
    {
        // Read first. A change made in between then causes a needless question instead of being lost.
        _knownText = ReadText(configPath);
        var result = ConfigLoader.Load(configPath);
        _config = result.Config ?? new LaunchDeckConfig();
        LoadError = result.ErrorMessage;
        IsUnavailable = result.Status == ConfigLoadStatus.LoadError;
        _currentPageId = _config.DefaultPageId;
        SelectedItemId = null;
        _history.Clear();
        EndTyping();
        _savedRevision = _revision;
    }

    /// <summary>Whether another program or the user changed the file since it was loaded or saved here.</summary>
    public bool IsChangedOnDisk(string configPath) =>
        ReadText(configPath) is { } text && text != _knownText;

    /// <summary>The file's text, or null if it doesn't exist or can't be read. Saving then reports the reason.</summary>
    private static string? ReadText(string path)
    {
        try
        {
            return File.Exists(path) ? File.ReadAllText(path) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public PageLayout Arrange(double viewportWidth) => GridLayout.Arrange(Items, Layout, viewportWidth);

    /// <summary>Shows another page and clears the selection.</summary>
    public bool SelectPage(string pageId)
    {
        if (pageId == CurrentPage.Id || FindPage(pageId) == null) return false;
        _currentPageId = pageId;
        SelectItem(null);
        return true;
    }

    /// <summary>Selects an item on the current page, or nothing when it isn't there.</summary>
    public void SelectItem(string? itemId)
    {
        SelectedItemId = itemId != null && Find(itemId) != null ? itemId : null;
        EndTyping();
    }

    /// <summary>Adds an empty page at the end and shows it.</summary>
    public LaunchPageConfig AddPage(string name) =>
        InsertPage(_config.Pages.Count, new LaunchPageConfig { Id = LaunchItemConfig.NewId(), Name = name });

    /// <summary>Copies a page and its items, with new IDs, to just after the original and shows the copy.</summary>
    public LaunchPageConfig? DuplicatePage(string pageId, string name)
    {
        var index = _config.Pages.FindIndex(p => p.Id == pageId);
        if (index < 0) return null;

        var copy = new LaunchPageConfig { Id = LaunchItemConfig.NewId(), Name = name };
        foreach (var item in _config.Pages[index].Items)
        {
            var itemCopy = EditorHistory.Copy(item);
            itemCopy.Id = LaunchItemConfig.NewId();
            copy.Items.Add(itemCopy);
        }
        return InsertPage(index + 1, copy);
    }

    private LaunchPageConfig InsertPage(int index, LaunchPageConfig page)
    {
        Change(() =>
        {
            _config.Pages.Insert(index, page);
            _currentPageId = page.Id;
            SelectedItemId = null;
        });
        return page;
    }

    /// <summary>Renames a page. A blank name is rejected, because the config doesn't allow one.</summary>
    public bool RenamePage(string pageId, string name)
    {
        name = name.Trim();
        if (name.Length == 0 || FindPage(pageId) is not { } page || page.Name == name) return false;
        Change(() => page.Name = name);
        return true;
    }

    /// <summary>Moves a page one place earlier (-1) or later (1).</summary>
    public bool MovePage(string pageId, int direction)
    {
        if (!CanMovePage(pageId, direction)) return false;
        var index = _config.Pages.FindIndex(p => p.Id == pageId);
        Change(() => _config.Pages.Reverse(Math.Min(index, index + direction), 2));
        return true;
    }

    public bool CanMovePage(string pageId, int direction)
    {
        var index = _config.Pages.FindIndex(p => p.Id == pageId);
        return index >= 0 && index + direction >= 0 && index + direction < Pages.Count;
    }

    /// <summary>Makes a page the one that the widget opens first.</summary>
    public bool SetDefaultPage(string pageId)
    {
        if (pageId == DefaultPageId || FindPage(pageId) == null) return false;
        Change(() => _config.DefaultPageId = pageId);
        return true;
    }

    /// <summary>
    /// The page that takes over when this one is removed: the next one, or the previous one at the end.
    /// Null when it is the only page, which can't be removed.
    /// </summary>
    public LaunchPageConfig? GetReplacement(string pageId)
    {
        var index = _config.Pages.FindIndex(p => p.Id == pageId);
        if (index < 0 || Pages.Count == 1) return null;
        return Pages[index + 1 < Pages.Count ? index + 1 : index - 1];
    }

    /// <summary>
    /// Removes a page and its items. If it was shown or opened first, <see cref="GetReplacement"/> is instead.
    /// </summary>
    public bool RemovePage(string pageId)
    {
        if (GetReplacement(pageId) is not { } replacement) return false;
        Change(() =>
        {
            if (CurrentPage.Id == pageId)
            {
                _currentPageId = replacement.Id;
                SelectedItemId = null;
            }
            if (DefaultPageId == pageId)
                _config.DefaultPageId = replacement.Id;
            _config.Pages.RemoveAll(p => p.Id == pageId);
        });
        return true;
    }

    /// <summary>
    /// Moves an item from the current page to the end of another one, which is not shown.
    /// If it was selected, the item that takes its place is selected instead.
    /// </summary>
    public bool MoveToPage(string itemId, string pageId)
    {
        var index = CurrentPage.Items.FindIndex(i => i.Id == itemId);
        if (index < 0 || pageId == CurrentPage.Id || FindPage(pageId) is not { } target) return false;
        return Apply(LayoutEditor.PlanMove(_config, itemId, pageId, target.Items.Count), () => SelectNeighbor(itemId, index));
    }

    /// <summary>
    /// Sets the most columns to use. Items wider than that are narrowed in the same change, on every
    /// page, because the config doesn't allow them.
    /// </summary>
    public bool SetMaxColumns(int columns)
    {
        columns = Math.Clamp(columns, ConfigLimits.MinColumns, ConfigLimits.MaxColumns);
        if (columns == Layout.MaxColumns) return false;
        Change(() =>
        {
            Layout.MaxColumns = columns;
            foreach (var page in _config.Pages)
            {
                foreach (var item in page.Items)
                    item.ColumnSpan = Math.Min(item.ColumnSpan, columns);
            }
        });
        return true;
    }

    /// <summary>Sets the size of a 1x1 tile. Dragging a slider through several sizes is one undo step.</summary>
    public bool SetCellSize(int size)
    {
        size = Math.Clamp(size, ConfigLimits.MinCellSize, ConfigLimits.MaxCellSize);
        if (size == Layout.CellSize) return false;
        Change(() => Layout.CellSize = size, "layout/cellSize");
        return true;
    }

    /// <inheritdoc cref="SetCellSize"/>
    public bool SetGap(int gap)
    {
        gap = Math.Clamp(gap, ConfigLimits.MinGap, ConfigLimits.MaxGap);
        if (gap == Layout.Gap) return false;
        Change(() => Layout.Gap = gap, "layout/gap");
        return true;
    }

    public bool SetShowLabels(bool show)
    {
        if (show == Layout.ShowLabels) return false;
        Change(() => Layout.ShowLabels = show);
        return true;
    }

    /// <summary>Adds an item to the end of the current page and selects it.</summary>
    public LaunchItemConfig Add(LaunchItemType type, string name, string path)
    {
        var item = new LaunchItemConfig { Id = LaunchItemConfig.NewId(), Name = name, Type = type, Path = path };
        Change(() =>
        {
            CurrentPage.Items.Add(item);
            SelectedItemId = item.Id;
        });
        return item;
    }

    /// <summary>Changes an item's launch fields. Use the move and resize methods for its place and size.</summary>
    /// <param name="field">
    /// Names the field being typed in. Further edits to it are undone together,
    /// until <see cref="EndTyping"/> or any other action.
    /// </param>
    public bool Update(string itemId, Action<LaunchItemConfig> change, string? field = null)
    {
        var item = Find(itemId);
        if (item == null) return false;
        Change(() => change(item), field == null ? null : $"{itemId}/{field}");
        return true;
    }

    /// <summary>Makes the next edit a separate undo step.</summary>
    public void EndTyping() => _typingIn = null;

    /// <summary>Renames an item. A blank name is rejected, and an unchanged one is not a change.</summary>
    public bool Rename(string itemId, string name)
    {
        name = name.Trim();
        return name.Length > 0 && Find(itemId) is { } item && item.Name != name && Update(itemId, i => i.Name = name);
    }

    /// <summary>Removes an item. If it was selected, the item that takes its place is selected instead.</summary>
    public bool Remove(string itemId)
    {
        var items = CurrentPage.Items;
        var index = items.FindIndex(i => i.Id == itemId);
        if (index < 0) return false;

        Change(() =>
        {
            items.RemoveAt(index);
            SelectNeighbor(itemId, index);
        });
        return true;
    }

    /// <summary>After an item left the page, selects the one that took its place if it was selected.</summary>
    private void SelectNeighbor(string leftId, int index)
    {
        if (SelectedItemId == leftId)
            SelectedItemId = Items.Count == 0 ? null : Items[Math.Min(index, Items.Count - 1)].Id;
    }

    /// <summary>Moves an item one place earlier (-1) or later (1) in the page's order.</summary>
    public bool Move(string itemId, int direction)
    {
        if (!CanMove(itemId, direction)) return false;

        // Inserting before the item two places on moves an item one place later.
        var index = CurrentPage.Items.FindIndex(i => i.Id == itemId);
        return MoveTo(itemId, direction < 0 ? index - 1 : index + 2);
    }

    /// <summary>Moves an item to an insertion index from <see cref="PageLayout.GetInsertionIndex"/>.</summary>
    public bool MoveTo(string itemId, int insertionIndex) =>
        Apply(LayoutEditor.PlanMove(_config, itemId, CurrentPage.Id, insertionIndex));

    /// <summary>Changes how many cells an item covers. Sizes the config doesn't allow are rejected.</summary>
    public bool Resize(string itemId, int columnSpan, int rowSpan) =>
        Apply(LayoutEditor.PlanResize(_config, itemId, columnSpan, rowSpan));

    /// <summary>
    /// Where every tile on the page would be after a move, without making it. In item order after the move,
    /// so match placements by ID. Null when the move isn't possible.
    /// </summary>
    public PageLayout? PreviewMove(string itemId, int insertionIndex, double viewportWidth) =>
        Preview(LayoutEditor.PlanMove(_config, itemId, CurrentPage.Id, insertionIndex), viewportWidth);

    /// <inheritdoc cref="PreviewMove"/>
    public PageLayout? PreviewResize(string itemId, int columnSpan, int rowSpan, double viewportWidth) =>
        Preview(LayoutEditor.PlanResize(_config, itemId, columnSpan, rowSpan), viewportWidth);

    public bool CanMove(string itemId, int direction)
    {
        var index = CurrentPage.Items.FindIndex(i => i.Id == itemId);
        return index >= 0 && (direction < 0 ? index > 0 : index < Items.Count - 1);
    }

    private bool Apply(LayoutEditResult plan, Action? select = null)
    {
        if (plan.Change == null || plan.Change.IsEmpty) return false;
        Change(() =>
        {
            var error = LayoutEditor.Apply(_config, plan.Change);
            if (error != LayoutEditError.None)
                throw new InvalidOperationException($"A change planned for this config was rejected: {error}");
            select?.Invoke();
        });
        return true;
    }

    private PageLayout? Preview(LayoutEditResult plan, double viewportWidth)
    {
        if (plan.Change == null) return null;
        var copy = EditorHistory.Copy(_config);
        if (LayoutEditor.Apply(copy, plan.Change) != LayoutEditError.None) return null;
        return GridLayout.Arrange(copy.Pages.Find(p => p.Id == CurrentPage.Id)!.Items, copy.Layout, viewportWidth);
    }

    /// <summary>Undoes the latest change and shows the page and item it affected.</summary>
    public bool Undo()
    {
        if (!CanUndo) return false;
        var step = _history.Undo(_config, _revision);
        Restore(step, step.Before);
        return true;
    }

    public bool Redo()
    {
        if (!CanRedo) return false;
        var step = _history.Redo(_config, _revision);
        Restore(step, step.After);
        return true;
    }

    private void Restore(HistoryStep step, EditorView view)
    {
        _config = step.Config;
        _revision = step.Revision;
        _currentPageId = view.PageId;
        SelectItem(view.ItemId);
    }

    /// <summary>
    /// Makes an undoable change. Every change to the config goes through here.
    /// </summary>
    private void Change(Action change, string? typingIn = null)
    {
        var continues = typingIn != null && typingIn == _typingIn;
        var step = continues ? null : new HistoryStep(EditorHistory.Copy(_config), _revision, View, View);
        change();

        if (step == null)
            _history.ExtendLast(View);
        else
            _history.Add(step with { After = View });
        _typingIn = typingIn;
        // Never reused, so that a new change after an undo can't be mistaken for the saved state.
        _revision = ++_lastRevision;
    }

    private EditorView View => new(CurrentPage.Id, SelectedItemId);

    public static List<ItemIssue> GetIssues(LaunchItemConfig item)
    {
        var issues = new List<ItemIssue>();
        if (string.IsNullOrWhiteSpace(item.Name))
            issues.Add(ItemIssue.EmptyName);

        // A new URL item starts with the scheme.
        if (string.IsNullOrWhiteSpace(item.Path) ||
            (item.Type == LaunchItemType.Url && item.Path.Trim().ToLowerInvariant() is ("http://" or "https://")))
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
        if (IsUnavailable)
            throw new InvalidOperationException("The config was never loaded.");

        Log.Write($"EditorModel.Save: pages={_config.Pages.Count}");
        try
        {
            ConfigLoader.Save(configPath, _config);
        }
        catch (Exception ex)
        {
            Log.Write($"EditorModel.Save: FAILED — {Log.Describe(ex)}");
            throw;
        }
        // Later typing becomes its own step, so that undoing it returns to what was saved.
        EndTyping();
        _savedRevision = _revision;
        _knownText = ReadText(configPath);
        LoadError = null;
        onSaved?.Invoke();
    }

    private LaunchPageConfig? FindPage(string pageId) => _config.Pages.Find(p => p.Id == pageId);

    private LaunchItemConfig? Find(string itemId) => CurrentPage.Items.Find(i => i.Id == itemId);
}
