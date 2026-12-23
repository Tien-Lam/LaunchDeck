using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows.Input;
using LaunchDeck.Companion.Localization;
using LaunchDeck.Shared;

namespace LaunchDeck.Companion.Editor;

/// <summary>
/// Shows an <see cref="EditorModel"/> as a page list, a live preview and an inspector.
/// Every change goes to the model first, and <see cref="Refresh"/> then updates what is on screen.
/// </summary>
public class EditorViewModel : ObservableObject
{
    /// <summary>The widget's default window width, from the package manifest.</summary>
    internal const double DefaultPreviewWidth = 400;

    private static readonly TimeSpan IconEditDelay = TimeSpan.FromMilliseconds(400);

    private readonly EditorModel _model = new();
    private readonly string _configPath;
    private readonly Action? _onSaved;
    private readonly TileIconLoader _icons;
    private PageLayout _layout;
    private bool _refreshing;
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
        _layout = _model.Arrange(DefaultPreviewWidth);
        Refresh();

        SaveCommand = new RelayCommand(() => TrySave());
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
    }

    public Func<string, string, bool>? ConfirmAction { get; set; }
    public Action<string, string>? ShowErrorAction { get; set; }

    /// <summary>Raised when the selected tile was added or moved and may be out of view.</summary>
    internal event Action? SelectionMoved;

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

    /// <summary>Pages in display order.</summary>
    public ObservableCollection<PageViewModel> Pages { get; } = new();

    /// <summary>Tiles on the current page, in item order. A tile keeps its instance while it stays on the page.</summary>
    public ObservableCollection<TileViewModel> Tiles { get; } = new();

    public bool IsDirty => _model.IsDirty;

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

    /// <summary>The tile shown in the inspector, or null to show the page's settings.</summary>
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
    public void ShowLoadError()
    {
        if (_model.LoadError != null)
            ShowErrorAction?.Invoke(Strings.Format("LoadFailedMessage", _model.LoadError), Strings.Get("LoadFailedTitle"));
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

    private void TypePath(TileViewModel tile, string path) =>
        ChangePath(tile, path, NameSuggestion.ForTypedPath(tile.Type, path), nameof(TileViewModel.Path));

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

    /// <summary>Applies the name typed on a tile. A blank name keeps the old one.</summary>
    internal void CommitRename(TileViewModel tile)
    {
        if (tile.EndRename() is { } name)
            Rename(tile, name);
    }

    /// <summary>Applies a name still being typed on a tile, before something that depends on it.</summary>
    internal void CommitRename()
    {
        if (SelectedTile is { IsRenaming: true } tile)
            CommitRename(tile);
    }

    private void Rename(TileViewModel tile, string name)
    {
        if (!_model.Rename(tile.Id, name)) return;
        Refresh();
        _automaticNames.Remove((tile.Id, tile.Name));
    }

    /// <summary>Makes the next edit in the inspector a separate undo step.</summary>
    internal void EndTyping() => _model.EndTyping();

    /// <summary>Previews dropping the tile at a point in the page, without changing anything.</summary>
    internal void DragTo(TileViewModel tile, double x, double y)
    {
        // Measured against the original places, not the previewed ones. Otherwise tiles that make
        // room under the pointer would change the result again and the preview would flicker.
        var index = _layout.GetInsertionIndex(x, y);
        ShowGesture(tile, $"move {index}", isDrag: true,
            () => _model.PreviewMove(tile.Id, index, DefaultPreviewWidth), () => _model.MoveTo(tile.Id, index));
    }

    /// <summary>The tile was dragged to where it can't be dropped. Shows the page unchanged.</summary>
    internal void DragOutside(TileViewModel tile) =>
        ShowGesture(tile, "outside", isDrag: true, () => _layout, () => false);

    /// <summary>Previews the size nearest to the dragged handle, without changing anything.</summary>
    internal void ResizeTo(TileViewModel tile, double width, double height)
    {
        var index = Tiles.IndexOf(tile);
        if (index < 0) return;
        var size = TileSize.Snap(_layout.Grid, _layout.Placements[index], tile.Size, width, height);
        ShowGesture(tile, $"size {size.Text}", isDrag: false,
            () => _model.PreviewResize(tile.Id, size.Columns, size.Rows, DefaultPreviewWidth),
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

    private void ShowGesture(TileViewModel tile, string result, bool isDrag, Func<PageLayout?> preview, Func<bool> commit)
    {
        if (_gesture?.Result == result && _gesture.Tile == tile) return;
        if (!Tiles.Contains(tile) || preview() is not { } layout) return;

        _gesture = new Gesture(tile, result, layout, commit);
        tile.IsDragged = isDrag;
        var items = _model.Items.ToDictionary(i => i.Id);
        var tiles = Tiles.ToDictionary(t => t.Id);
        foreach (var placement in layout.Placements)
            tiles[placement.ItemId].Update(items[placement.ItemId], placement, _model.Layout.ShowLabels);
        OnPropertyChanged(nameof(PreviewWidth));
        OnPropertyChanged(nameof(PreviewHeight));
    }

    /// <summary>What a keyboard shortcut does while a tile has focus, or null if it isn't one.</summary>
    internal Action? GetTileShortcut(Key key, ModifierKeys modifiers)
    {
        if (SelectedTile is not { } tile) return null;
        var size = tile.Size;
        return (modifiers, key) switch
        {
            (ModifierKeys.None, Key.F2) => tile.BeginRename,
            (ModifierKeys.None, Key.Delete) => DeleteSelected,
            (ModifierKeys.Control, Key.Left or Key.Up) => () => MoveSelected(-1),
            (ModifierKeys.Control, Key.Right or Key.Down) => () => MoveSelected(1),
            (ModifierKeys.Shift, Key.Left) => () => ResizeSelected(size with { Columns = size.Columns - 1 }),
            (ModifierKeys.Shift, Key.Right) => () => ResizeSelected(size with { Columns = size.Columns + 1 }),
            (ModifierKeys.Shift, Key.Up) => () => ResizeSelected(size with { Rows = size.Rows - 1 }),
            (ModifierKeys.Shift, Key.Down) => () => ResizeSelected(size with { Rows = size.Rows + 1 }),
            _ => null
        };
    }

    /// <summary>Saves the config. Returns false, still dirty, if the user declined or the save failed.</summary>
    public bool TrySave()
    {
        CommitRename();
        var warnings = _model.Validate();
        if (warnings.Count > 0)
        {
            var message = string.Join("\n", warnings) + "\n\n" + Strings.Get("SaveAnyway");
            if (ConfirmAction?.Invoke(message, Strings.Get("ValidationWarningsTitle")) != true)
                return false;
        }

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
        SelectionMoved?.Invoke();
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

    /// <summary>Brings everything on screen in line with the model.</summary>
    private void Refresh()
    {
        // Whatever caused this may have changed what the drag or resize was based on.
        if (_gesture != null)
        {
            _gesture.Tile.IsDragged = false;
            _gesture = null;
        }

        _refreshing = true;
        try
        {
            // A list box loses track of its selection if the selected item is removed while the
            // binding already points at another one, so move the selection first.
            OnPropertyChanged(nameof(SelectedTile));

            Sync(Pages, _model.Pages, p => p.Id, p => p.Id, (p, _) => new PageViewModel(p.Id), (vm, p, _) => vm.Update(p));

            _layout = _model.Arrange(DefaultPreviewWidth);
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

        OnPropertyChanged(nameof(IsDirty));
        OnPropertyChanged(nameof(SelectedPage));
        OnPropertyChanged(nameof(IsPageEmpty));
        OnPropertyChanged(nameof(PreviewWidth));
        OnPropertyChanged(nameof(PreviewHeight));
        OnPropertyChanged(nameof(FocusLaunchedApps));
        OnSelectionChanged();
    }

    /// <param name="Result">Identifies what would change, so that pointer moves with the same result are ignored.</param>
    private sealed record Gesture(TileViewModel Tile, string Result, PageLayout Layout, Func<bool> Commit);

    private void OnSelectionChanged()
    {
        OnPropertyChanged(nameof(SelectedTile));
        OnPropertyChanged(nameof(HasSelection));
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
