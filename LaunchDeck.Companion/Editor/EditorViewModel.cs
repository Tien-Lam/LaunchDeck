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
        AddExeCommand = new RelayCommand(() => Add(LaunchItemType.Exe, "NewApp", ""));
        AddUrlCommand = new RelayCommand(() => Add(LaunchItemType.Url, "NewUrl", "https://"));
        AddStoreCommand = new RelayCommand(() => Add(LaunchItemType.Store, "NewStoreApp", ""));
        DeleteCommand = new RelayCommand(DeleteSelected, () => SelectedTile != null);
        MoveEarlierCommand = new RelayCommand(() => MoveSelected(-1), () => CanMoveSelected(-1));
        MoveLaterCommand = new RelayCommand(() => MoveSelected(1), () => CanMoveSelected(1));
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
    public double PreviewWidth => _layout.Grid.ContentWidth;

    public double PreviewHeight => _layout.ContentHeight;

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
        EditItem(tile.Id, item =>
        {
            item.Name = name;
            item.Path = $@"shell:AppsFolder\{aumid}";
        });

    /// <summary>Saves the config. Returns false, still dirty, if the user declined or the save failed.</summary>
    public bool TrySave()
    {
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
        _model.Add(type, Strings.Get(nameKey), path);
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

    private void EditItem(string itemId, Action<LaunchItemConfig> change)
    {
        if (_model.Update(itemId, change))
            Refresh();
    }

    /// <summary>Brings everything on screen in line with the model.</summary>
    private void Refresh()
    {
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
                (item, index) => new TileViewModel(item, _layout.Placements[index], showLabels, EditItem),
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
