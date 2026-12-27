using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows.Input;
using LaunchDeck.Companion.Localization;
using LaunchDeck.Shared;

namespace LaunchDeck.Companion.Editor;

/// <summary>
/// Shows an <see cref="EditorModel"/> as page tabs, a live preview and a side panel.
/// Every change goes to the model first, and <see cref="Refresh"/> then updates what is on screen.
/// </summary>
public class EditorViewModel : ObservableObject
{
    /// <summary>The widget's smallest, default and largest window width, from the package manifest.</summary>
    public static IReadOnlyList<int> WindowWidths { get; } = [300, 400, 600];

    /// <summary><see cref="WindowWidths"/> with their names.</summary>
    public IReadOnlyList<WidthChoice> WidthChoices { get; } = WindowWidths
        .Zip(new[] { "WidthNarrowest", "WidthDefault", "WidthWidest" }, (pixels, key) => new WidthChoice(pixels, Strings.Format(key, pixels))).ToList();

    public static IReadOnlyList<int> ColumnChoices { get; } = Enumerable
        .Range(ConfigLimits.MinColumns, ConfigLimits.MaxColumns - ConfigLimits.MinColumns + 1).ToList();

    /// <summary>Properties that read the model, and so may change with any edit.</summary>
    private static readonly string[] ModelProperties =
    [
        nameof(IsDirty), nameof(SelectedPage), nameof(OtherPages), nameof(IsDefaultPage),
        nameof(CanSetDefaultPage), nameof(IsPageEmpty), nameof(PreviewWidth), nameof(PreviewHeight), nameof(WindowWidth),
        nameof(ColumnsShown), nameof(MaxColumns), nameof(CellSize), nameof(Gap), nameof(ShowLabels), nameof(FocusLaunchedApps)
    ];

    /// <summary>What <see cref="ShowsPreview"/> and the rest of the arrangement depends on.</summary>
    private static readonly string[] ArrangementProperties =
    [
        nameof(IsNarrow), nameof(IsSettingsOpen), nameof(ShowsPreview), nameof(ShowsPanel), nameof(ShowsItem),
        nameof(ShowsHint), nameof(ShowsItemBar), nameof(CanClosePanel)
    ];

    /// <summary>The panel and the preview of the default widget width don't fit side by side below this.</summary>
    internal const double SideBySideWidth = 800;

    private static readonly TimeSpan IconEditDelay = TimeSpan.FromMilliseconds(400);

    private readonly EditorModel _model = new();
    private readonly string _configPath;
    private readonly Action? _onSaved;
    private readonly TileIconLoader _icons;
    private PageLayout _layout;
    private int _windowWidth = 400;
    private bool _refreshing;
    private bool _isNarrow;
    private bool _isSettingsOpen;
    /// <summary>The item that "Edit" opened. Not just whether, so that deleting it or undo doesn't show another item's fields.</summary>
    private string? _openItemId;
    private Gesture? _gesture;

    /// <summary>
    /// Names given by the editor. Only these may be replaced without asking. Kept after the name
    /// changes, because undo can bring it back.
    /// </summary>
    private readonly HashSet<(string ItemId, string Name)> _automaticNames = new();

    public EditorViewModel(string configPath, Action? onSaved) : this(configPath, onSaved, IconSource.LoadAsync, IconEditDelay)
    {
    }

    internal EditorViewModel(string configPath, Action? onSaved, LoadIcon loadIcon, TimeSpan iconEditDelay)
    {
        _configPath = configPath;
        _onSaved = onSaved;
        _icons = new TileIconLoader(loadIcon, iconEditDelay);

        _model.Load(configPath);
        _layout = _model.Arrange(_windowWidth);
        Refresh();

        SaveCommand = new RelayCommand(() => TrySave(), () => CanSave);
        UndoCommand = new RelayCommand(() => ShowOtherState(_model.Undo()), () => _model.CanUndo);
        RedoCommand = new RelayCommand(() => ShowOtherState(_model.Redo()), () => _model.CanRedo);
        AddExeCommand = new RelayCommand(() => Add(LaunchItemType.Exe, "NewApp", ""));
        AddUrlCommand = new RelayCommand(() => Add(LaunchItemType.Url, "NewUrl", "https://"));
        AddStoreCommand = new RelayCommand(() => Add(LaunchItemType.Store, "NewStoreApp", ""));
        DeleteCommand = new RelayCommand(DeleteSelected, () => SelectedTile != null);
        MoveEarlierCommand = new RelayCommand(() => MoveSelected(-1), () => CanMoveSelected(-1));
        MoveLaterCommand = new RelayCommand(() => MoveSelected(1), () => CanMoveSelected(1));
        RenameCommand = new RelayCommand(() => SelectedTile?.BeginRename(), () => SelectedTile != null);
        UseSuggestedNameCommand = new RelayCommand(UseSuggestedName, () => SelectedTile?.HasSuggestedName == true);
        ResizeCommand = new RelayCommand<TileSize>(size => ResizeSelected(size), _ => SelectedTile != null);
        MoveToPageCommand = new RelayCommand<PageViewModel>(MoveSelectedToPage, _ => SelectedTile != null);

        EditItemCommand = new RelayCommand(() => Arrange(itemOpen: true), () => SelectedTile != null);
        ClosePanelCommand = new RelayCommand(() => Arrange());

        AddPageCommand = new RelayCommand(AddPage);
        RenamePageCommand = new RelayCommand(() => SelectedPage?.BeginRename());
        DuplicatePageCommand = new RelayCommand(DuplicatePage);
        DeletePageCommand = new RelayCommand(DeletePage, () => Pages.Count > 1);
        MovePageEarlierCommand = new RelayCommand(() => MovePage(-1), () => _model.CanMovePage(_model.CurrentPage.Id, -1));
        MovePageLaterCommand = new RelayCommand(() => MovePage(1), () => _model.CanMovePage(_model.CurrentPage.Id, 1));
    }

    public Func<string, string, bool>? ConfirmAction { get; set; }
    public Action<string, string>? ShowErrorAction { get; set; }

    /// <summary>Raised when the selected tile was added or moved and may be out of view.</summary>
    internal event Action? SelectionMoved;

    /// <summary>Raised when an item was added and selected.</summary>
    internal event Action? ItemAdded;

    /// <summary>Raised when the current page was deleted and another one is shown.</summary>
    internal event Action? PageDeleted;

    public ICommand SaveCommand { get; }
    public ICommand AddExeCommand { get; }
    public ICommand AddUrlCommand { get; }
    public ICommand AddStoreCommand { get; }
    public ICommand DeleteCommand { get; }
    public ICommand MoveEarlierCommand { get; }
    public ICommand MoveLaterCommand { get; }
    public ICommand UndoCommand { get; }
    public ICommand RedoCommand { get; }
    public ICommand RenameCommand { get; }
    public ICommand UseSuggestedNameCommand { get; }
    /// <summary>Takes the new <see cref="TileSize"/> as its parameter.</summary>
    public ICommand ResizeCommand { get; }
    /// <summary>Takes the destination <see cref="PageViewModel"/> as its parameter.</summary>
    public ICommand MoveToPageCommand { get; }

    /// <summary>Shows the selected tile's fields instead of the preview, in a narrow window.</summary>
    public ICommand EditItemCommand { get; }
    /// <summary>Closes the settings, or in a narrow window goes back to the preview.</summary>
    public ICommand ClosePanelCommand { get; }

    // These act on the current page.
    public ICommand AddPageCommand { get; }
    public ICommand RenamePageCommand { get; }
    public ICommand DuplicatePageCommand { get; }
    public ICommand DeletePageCommand { get; }
    public ICommand MovePageEarlierCommand { get; }
    public ICommand MovePageLaterCommand { get; }

    /// <summary>Pages in display order.</summary>
    public ObservableCollection<PageViewModel> Pages { get; } = new();

    /// <summary>Tiles on the current page, in item order. A tile keeps its instance while it stays on the page.</summary>
    public ObservableCollection<TileViewModel> Tiles { get; } = new();

    public bool IsDirty => _model.IsDirty;

    /// <summary>
    /// Whether there is something to save: a change, a name still being typed, or a damaged config to replace.
    /// Saving without a change would replace the backup with a copy of the same config.
    /// </summary>
    private bool CanSave => IsDirty || Renaming != null || _model.LoadError != null;

    public PageViewModel? SelectedPage
    {
        get => Pages.FirstOrDefault(p => p.Id == _model.CurrentPage.Id);
        set
        {
            // The list box reports null while its items change. There is always a current page.
            if (_refreshing || value == null || !_model.SelectPage(value.Id)) return;
            Refresh();
        }
    }

    /// <summary>The tile shown in the panel, or null.</summary>
    public TileViewModel? SelectedTile
    {
        get => Tiles.FirstOrDefault(t => t.Id == _model.SelectedItemId);
        set
        {
            if (_refreshing || value?.Id == _model.SelectedItemId) return;
            _model.SelectItem(value?.Id);
            OnSelectionChanged();
        }
    }

    public bool HasSelection => SelectedTile != null;

    /// <summary>
    /// Whether there is only room for the preview or the panel, not both. Selecting a tile then keeps the preview,
    /// so that it can be moved and resized, and a bar offers its most used actions.
    /// </summary>
    public bool IsNarrow
    {
        get => _isNarrow;
        set
        {
            if (_isNarrow == value) return;
            _isNarrow = value;
            Arrange(_isSettingsOpen);
        }
    }

    /// <summary>Whether the panel shows the layout settings. No tile is selected then.</summary>
    public bool IsSettingsOpen
    {
        get => _isSettingsOpen;
        set
        {
            if (_isSettingsOpen == value) return;
            if (value) SelectedTile = null;
            Arrange(settingsOpen: value);
        }
    }

    public bool ShowsPanel => !IsNarrow || IsSettingsOpen || (HasSelection && _model.SelectedItemId == _openItemId);

    public bool ShowsPreview => !IsNarrow || !ShowsPanel;

    public bool ShowsItem => HasSelection;

    public bool ShowsHint => !HasSelection && !IsSettingsOpen;

    public bool ShowsItemBar => HasSelection && !ShowsPanel;

    public bool CanClosePanel => ShowsPanel && (IsNarrow || IsSettingsOpen);

    /// <summary>Pages that the selected tile can be moved to. The same list until they change, so that menus keep their items.</summary>
    public IReadOnlyList<PageViewModel> OtherPages { get; private set; } = [];

    public bool CanMoveToPage => HasSelection && OtherPages.Count > 0;

    /// <summary>Can only be turned on. Another page has to take over for it to turn off.</summary>
    public bool IsDefaultPage
    {
        get => _model.CurrentPage.Id == _model.DefaultPageId;
        set
        {
            if (value && _model.SetDefaultPage(_model.CurrentPage.Id))
                Refresh();
        }
    }

    public bool CanSetDefaultPage => !IsDefaultPage;

    /// <summary>The window width to preview, one of <see cref="WindowWidths"/>. Not part of the config.</summary>
    public int WindowWidth
    {
        get => _windowWidth;
        set
        {
            if (_windowWidth == value) return;
            _windowWidth = value;
            Refresh();
        }
    }

    /// <summary>How many columns fit at the previewed width, which can be fewer than the most allowed.</summary>
    public string ColumnsShown => Strings.Format("ColumnsShown", _layout.Grid.Columns);

    public int MaxColumns
    {
        get => _model.Layout.MaxColumns;
        set => RefreshIf(_model.SetMaxColumns(value));
    }

    public int CellSize
    {
        get => _model.Layout.CellSize;
        set => RefreshIf(_model.SetCellSize(value));
    }

    public int Gap
    {
        get => _model.Layout.Gap;
        set => RefreshIf(_model.SetGap(value));
    }

    public bool ShowLabels
    {
        get => _model.Layout.ShowLabels;
        set => RefreshIf(_model.SetShowLabels(value));
    }

    public bool IsPageEmpty => Tiles.Count == 0;

    /// <summary>Size of the simulated widget page, including its padding.</summary>
    public double PreviewWidth => ShownLayout.Grid.ContentWidth;

    public double PreviewHeight => ShownLayout.ContentHeight;

    /// <summary>The tile being dragged or resized. The preview then shows the result, but nothing has changed yet.</summary>
    internal TileViewModel? GestureTile => _gesture?.Tile;

    private PageLayout ShownLayout => _gesture?.Layout ?? _layout;

    public bool FocusLaunchedApps
    {
        get => _model.FocusLaunchedApps;
        set
        {
            _model.FocusLaunchedApps = value;
            Refresh();
        }
    }

    /// <summary>Tells the user when the existing config was unreadable, before they save over it.</summary>
    /// <returns>Whether the editor can be used. If not, it must close.</returns>
    public bool ShowLoadError()
    {
        if (_model.LoadError == null) return true;
        Log.Write($"Editor: the config was not loaded, unavailable={_model.IsUnavailable}");
        ShowErrorAction?.Invoke(
            _model.IsUnavailable
                ? Strings.Format("ConfigUnavailableMessage", _model.LoadError)
                : Strings.Format("LoadFailedMessage", _model.LoadError),
            Strings.Get("LoadFailedTitle"));
        return !_model.IsUnavailable;
    }

    /// <summary>Fills in the app chosen in the Store picker.</summary>
    public void SetStoreApp(TileViewModel tile, string name, string aumid) =>
        ChangePath(tile, $@"shell:AppsFolder\{aumid}", name);

    /// <summary>Fills in the file chosen for an EXE.</summary>
    public void SetExePath(TileViewModel tile, string path) =>
        ChangePath(tile, path, NameSuggestion.ForExe(path));

    /// <summary>Fills in the image chosen as an icon.</summary>
    public void SetCustomIcon(TileViewModel tile, string path)
    {
        // Choosing a file is a step of its own, unlike typing its path.
        _model.EndTyping();
        tile.CustomIcon = path;
        _model.EndTyping();
    }

    private void TypePath(TileViewModel tile, string path)
    {
        if (tile.Type == LaunchItemType.Exe) path = PathText.TrimQuotes(path);
        ChangePath(tile, path, NameSuggestion.ForTypedPath(tile.Type, path), nameof(TileViewModel.Path));
    }

    /// <summary>
    /// Changes the path, and also the name if the editor chose it. A name the user chose is kept,
    /// and the suggestion is offered in <see cref="TileViewModel.SuggestedName"/>.
    /// </summary>
    private void ChangePath(TileViewModel tile, string path, string? name, string? field = null)
    {
        var rename = name != null && name != tile.Name && HasAutomaticName(tile);
        if (rename) _automaticNames.Add((tile.Id, name!));
        if (rename || path != tile.Path)
        {
            _model.Update(tile.Id, item =>
            {
                item.Path = path;
                if (rename) item.Name = name!;
            }, field);
        }
        Refresh();
        tile.SuggestName(path, name);
    }

    private bool HasAutomaticName(TileViewModel tile) =>
        string.IsNullOrWhiteSpace(tile.Name) || _automaticNames.Contains((tile.Id, tile.Name));

    private void UseSuggestedName()
    {
        if (SelectedTile is { SuggestedName: { } name } tile)
            Rename(tile, name);
    }

    /// <summary>Applies the name typed on a tile or page. A blank name keeps the old one.</summary>
    internal void CommitRename(RenamableViewModel renamed)
    {
        if (renamed.EndRename() is not { } name) return;
        if (renamed is TileViewModel tile)
            Rename(tile, name);
        else if (renamed is PageViewModel page)
            RefreshIf(_model.RenamePage(page.Id, name));
    }

    /// <summary>Applies a name still being typed on a tile or page, before something that depends on it.</summary>
    internal void CommitRename()
    {
        if (Renaming is { } renamed)
            CommitRename(renamed);
    }

    /// <summary>What is being renamed in place, or null.</summary>
    internal RenamableViewModel? Renaming =>
        Tiles.Cast<RenamableViewModel>().Concat(Pages).FirstOrDefault(r => r.IsRenaming);

    private void Rename(TileViewModel tile, string name)
    {
        if (!_model.Rename(tile.Id, name)) return;
        Refresh();
        _automaticNames.Remove((tile.Id, tile.Name));
    }

    /// <summary>Makes the next edit in the panel a separate undo step.</summary>
    internal void EndTyping() => _model.EndTyping();

    /// <summary>Previews dropping the tile at a point in the page, without changing anything.</summary>
    internal void DragTo(TileViewModel tile, double x, double y)
    {
        // Measured against the original places, not the previewed ones. Otherwise tiles that make
        // room under the pointer would change the result again and the preview would flicker.
        var index = _layout.GetInsertionIndex(x, y);
        ShowGesture(tile, $"move {index}", isDrag: true,
            () => _model.PreviewMove(tile.Id, index, _windowWidth), () => _model.MoveTo(tile.Id, index));
    }

    /// <summary>The tile was dragged to where it can't be dropped. Shows the page unchanged.</summary>
    internal void DragOutside(TileViewModel tile) =>
        ShowGesture(tile, "outside", isDrag: true, () => _layout, () => false);

    /// <summary>Previews moving the tile to the end of another page. This page is shown unchanged.</summary>
    internal void DragToPage(TileViewModel tile, PageViewModel page)
    {
        if (page.Id == _model.CurrentPage.Id)
            DragOutside(tile);
        else
            ShowGesture(tile, $"page {page.Id}", isDrag: true, () => _layout, () => _model.MoveToPage(tile.Id, page.Id), page);
    }

    /// <summary>Previews the size nearest to the dragged handle, without changing anything.</summary>
    internal void ResizeTo(TileViewModel tile, double width, double height)
    {
        var index = Tiles.IndexOf(tile);
        if (index < 0) return;
        var size = TileSize.Snap(_layout.Grid, _layout.Placements[index], tile.Size, width, height);
        ShowGesture(tile, $"size {size.Text}", isDrag: false,
            () => _model.PreviewResize(tile.Id, size.Columns, size.Rows, _windowWidth),
            () => _model.Resize(tile.Id, size.Columns, size.Rows));
    }

    /// <summary>Makes the previewed move or resize real, as one undo step.</summary>
    internal void CommitGesture()
    {
        if (_gesture is not { } gesture) return;
        gesture.Commit();
        Refresh();
        SelectionMoved?.Invoke();
    }

    /// <summary>Puts everything back as it was before the drag or resize.</summary>
    internal void CancelGesture()
    {
        if (_gesture != null)
            Refresh();
    }

    private void ShowGesture(TileViewModel tile, string result, bool isDrag, Func<PageLayout?> preview, Func<bool> commit,
        PageViewModel? target = null)
    {
        if (_gesture?.Result == result && _gesture.Tile == tile) return;
        if (!Tiles.Contains(tile) || preview() is not { } layout) return;

        _gesture = new Gesture(tile, result, layout, commit);
        tile.IsDragged = isDrag;
        foreach (var page in Pages)
            page.IsDropTarget = page == target;
        var items = _model.Items.ToDictionary(i => i.Id);
        var tiles = Tiles.ToDictionary(t => t.Id);
        foreach (var placement in layout.Placements)
            tiles[placement.ItemId].Update(items[placement.ItemId], placement, _model.Layout.ShowLabels);
        OnPropertyChanged(nameof(PreviewWidth));
        OnPropertyChanged(nameof(PreviewHeight));
    }

    /// <summary>
    /// What a key does while a tile has focus, or null if the list should handle it. Tab moves the focus to
    /// a tile without selecting it. The first key that needs a selected tile then selects the focused one.
    /// </summary>
    internal Action? GetTileShortcut(TileViewModel focused, Key key, ModifierKeys modifiers)
    {
        var size = focused.Size;
        Action? action = (modifiers, key) switch
        {
            (ModifierKeys.None, Key.F2) => focused.BeginRename,
            (ModifierKeys.None, Key.Delete) => DeleteSelected,
            (ModifierKeys.Control, Key.Left or Key.Up) => () => MoveSelected(-1),
            (ModifierKeys.Control, Key.Right or Key.Down) => () => MoveSelected(1),
            (ModifierKeys.Shift, Key.Left) => () => ResizeSelected(size with { Columns = size.Columns - 1 }),
            (ModifierKeys.Shift, Key.Right) => () => ResizeSelected(size with { Columns = size.Columns + 1 }),
            (ModifierKeys.Shift, Key.Up) => () => ResizeSelected(size with { Rows = size.Rows - 1 }),
            (ModifierKeys.Shift, Key.Down) => () => ResizeSelected(size with { Rows = size.Rows + 1 }),
            (ModifierKeys.None, Key.Left or Key.Right or Key.Up or Key.Down) when SelectedTile == null => () => { },
            _ => null
        };
        if (action == null) return null;
        return () =>
        {
            SelectedTile = focused;
            action();
        };
    }

    /// <summary>What a keyboard shortcut does while the page list has focus, or null if it isn't one.</summary>
    internal ICommand? GetPageShortcut(Key key, ModifierKeys modifiers) => (modifiers, key) switch
    {
        (ModifierKeys.None, Key.F2) => RenamePageCommand,
        (ModifierKeys.None, Key.Delete) => DeletePageCommand,
        (ModifierKeys.Control, Key.Left or Key.Up) => MovePageEarlierCommand,
        (ModifierKeys.Control, Key.Right or Key.Down) => MovePageLaterCommand,
        _ => null
    };

    /// <summary>Saves the config. Returns false, still dirty, if the user declined or the save failed.</summary>
    public bool TrySave()
    {
        CommitRename();
        // The name that was being typed can be the same as before.
        if (!CanSave) return true;

        var warnings = _model.Validate();
        if (warnings.Count > 0)
        {
            var message = string.Join("\n", warnings) + "\n\n" + Strings.Get("SaveAnyway");
            if (ConfirmAction?.Invoke(message, Strings.Get("ValidationWarningsTitle")) != true)
                return false;
        }

        if (_model.IsChangedOnDisk(_configPath) &&
            ConfirmAction?.Invoke(Strings.Get("ConfigChangedMessage") + "\n\n" + Strings.Get("SaveAnyway"), Strings.Get("ConfigChangedTitle")) != true)
            return false;

        try
        {
            _model.Save(_configPath, _onSaved);
        }
        catch (Exception ex) when (ex is ConfigSaveException or ConfigValidationException)
        {
            ShowErrorAction?.Invoke(Strings.Format("SaveFailedMessage", ex.Message), Strings.Get("SaveFailedTitle"));
            return false;
        }

        Refresh();
        return true;
    }

    private void Add(LaunchItemType type, string nameKey, string path)
    {
        var item = _model.Add(type, Strings.Get(nameKey), path);
        _automaticNames.Add((item.Id, item.Name));
        Refresh();
        // A new item has nothing to launch yet.
        Arrange(itemOpen: true);
        SelectionMoved?.Invoke();
        ItemAdded?.Invoke();
    }

    private void AddPage()
    {
        _model.AddPage(Strings.Get("NewPage"));
        Refresh();
        SelectedPage!.BeginRename();
    }

    private void DuplicatePage()
    {
        _model.DuplicatePage(_model.CurrentPage.Id, Strings.Format("PageCopyName", _model.CurrentPage.Name));
        Refresh();
    }

    /// <summary>Asks first, unless the page is empty and isn't the one that opens first.</summary>
    private void DeletePage()
    {
        if (SelectedPage is not { } page || _model.GetReplacement(page.Id) is not { } replacement) return;
        if (!IsPageEmpty || page.IsDefault)
        {
            var message = Strings.Format("DeletePageMessage", page.Name, page.ItemCountText);
            if (page.IsDefault)
                message += "\n\n" + Strings.Format("DeletePageNewDefault", replacement.Name);
            if (ConfirmAction?.Invoke(message, Strings.Get("DeletePageTitle")) != true) return;
        }
        _model.RemovePage(page.Id);
        Refresh();
        PageDeleted?.Invoke();
    }

    private void MovePage(int direction) => RefreshIf(_model.MovePage(_model.CurrentPage.Id, direction));

    private void MoveSelectedToPage(PageViewModel page)
    {
        if (_model.SelectedItemId != null)
            RefreshIf(_model.MoveToPage(_model.SelectedItemId, page.Id));
    }

    private void DeleteSelected()
    {
        if (_model.SelectedItemId != null && _model.Remove(_model.SelectedItemId))
            Refresh();
    }

    private bool CanMoveSelected(int direction) =>
        _model.SelectedItemId != null && _model.CanMove(_model.SelectedItemId, direction);

    private void MoveSelected(int direction)
    {
        if (_model.SelectedItemId == null || !_model.Move(_model.SelectedItemId, direction)) return;
        Refresh();
        SelectionMoved?.Invoke();
    }

    private void ResizeSelected(TileSize size)
    {
        if (_model.SelectedItemId != null)
            ResizeItem(_model.SelectedItemId, size);
    }

    private void ResizeItem(string itemId, TileSize size)
    {
        if (!_model.Resize(itemId, size.Columns, size.Rows)) return;
        Refresh();
        SelectionMoved?.Invoke();
    }

    private void EditItem(string itemId, Action<LaunchItemConfig> change, string field)
    {
        if (!_model.Update(itemId, change, field)) return;
        Refresh();
        // The user has chosen this name, even if it matches one that the editor gave earlier.
        if (field == nameof(TileViewModel.Name))
            _automaticNames.Remove((itemId, _model.Items.First(i => i.Id == itemId).Name));
    }

    private void ShowOtherState(bool changed)
    {
        if (!changed) return;
        Refresh();
        SelectionMoved?.Invoke();
    }

    private void RefreshIf(bool changed)
    {
        if (changed) Refresh();
    }

    /// <summary>Brings everything on screen in line with the model.</summary>
    private void Refresh()
    {
        // Whatever caused this may have changed what the drag or resize was based on.
        if (_gesture != null)
        {
            _gesture.Tile.IsDragged = false;
            foreach (var page in Pages)
                page.IsDropTarget = false;
            _gesture = null;
        }

        _refreshing = true;
        try
        {
            // A list box loses track of its selection if the selected item is removed while the
            // binding already points at another one, so move the selection first.
            OnPropertyChanged(nameof(SelectedPage));
            OnPropertyChanged(nameof(SelectedTile));

            Sync(Pages, _model.Pages, p => p.Id, p => p.Id,
                (page, _) => new PageViewModel(page.Id),
                (view, page, _) => view.Update(page, page.Id == _model.DefaultPageId));

            var otherPages = Pages.Where(p => p.Id != _model.CurrentPage.Id).ToList();
            if (!otherPages.SequenceEqual(OtherPages))
                OtherPages = otherPages;

            _layout = _model.Arrange(_windowWidth);
            var showLabels = _model.Layout.ShowLabels;
            var removed = Sync(Tiles, _model.Items, t => t.Id, i => i.Id,
                (item, index) => new TileViewModel(item, _layout.Placements[index], showLabels, EditItem, TypePath, ResizeItem),
                (tile, item, index) => tile.Update(item, _layout.Placements[index], showLabels));

            foreach (var tile in removed)
                _icons.Remove(tile);
            foreach (var tile in Tiles)
                _icons.Update(tile);
        }
        finally
        {
            _refreshing = false;
        }

        foreach (var property in ModelProperties)
            OnPropertyChanged(property);
        OnSelectionChanged();
    }

    /// <param name="Result">Identifies what would change, so that pointer moves with the same result are ignored.</param>
    private sealed record Gesture(TileViewModel Tile, string Result, PageLayout Layout, Func<bool> Commit);

    private void Arrange(bool settingsOpen = false, bool itemOpen = false)
    {
        _isSettingsOpen = settingsOpen;
        _openItemId = itemOpen ? _model.SelectedItemId : null;
        foreach (var property in ArrangementProperties)
            OnPropertyChanged(property);
    }

    private void OnSelectionChanged()
    {
        Arrange(_isSettingsOpen && !HasSelection, HasSelection && _model.SelectedItemId == _openItemId);
        OnPropertyChanged(nameof(SelectedTile));
        OnPropertyChanged(nameof(HasSelection));
        OnPropertyChanged(nameof(CanMoveToPage));
        CommandManager.InvalidateRequerySuggested();
    }

    /// <summary>
    /// Makes the view models match the source list, reusing the one with the same ID so that WPF keeps
    /// its container, focus and loaded icon. Returns the view models that are no longer needed.
    /// </summary>
    private static List<TView> Sync<TView, TSource>(
        ObservableCollection<TView> views, IReadOnlyList<TSource> sources,
        Func<TView, string> viewId, Func<TSource, string> sourceId,
        Func<TSource, int, TView> create, Action<TView, TSource, int> update)
    {
        var wanted = sources.Select(sourceId).ToHashSet();
        var removed = views.Where(v => !wanted.Contains(viewId(v))).ToList();
        foreach (var view in removed)
            views.Remove(view);

        for (var i = 0; i < sources.Count; i++)
        {
            var id = sourceId(sources[i]);
            if (i >= views.Count || viewId(views[i]) != id)
            {
                var existing = i;
                while (existing < views.Count && viewId(views[existing]) != id)
                    existing++;

                if (existing < views.Count)
                    views.Move(existing, i);
                else
                    views.Insert(i, create(sources[i], i));
            }
            update(views[i], sources[i], i);
        }
        return removed;
    }
}

/// <summary>A widget width that the editor can show the tiles at.</summary>
public sealed record WidthChoice(int Pixels, string Name)
{
    /// <summary>What the list shows and screen readers say.</summary>
    public override string ToString() => Name;
}
