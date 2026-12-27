using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using LaunchDeck.Companion.Localization;
using LaunchDeck.Shared;

namespace LaunchDeck.Companion.Editor;

public partial class EditorWindow : Window
{
    private EditorViewModel ViewModel => (EditorViewModel)DataContext;

    /// <summary>A name still being typed on a tile or page counts as a change.</summary>
    internal bool HasUnsavedChanges => ViewModel.IsDirty || ViewModel.Renaming != null;

    public EditorWindow(string configPath, Action? onSaved)
    {
        InitializeComponent();
        NativeMethods.UseDarkTitleBar(this);
        var vm = new EditorViewModel(configPath, onSaved);
        vm.ConfirmAction = (message, title) =>
            MessageDialog.Show(this, message, title, MessageBoxButton.YesNo) == MessageBoxResult.Yes;
        vm.ShowErrorAction = (message, title) =>
            MessageDialog.Show(this, message, title, MessageBoxButton.OK);
        // Waits for layout, so the tile is already in its new place.
        vm.SelectionMoved += () => Dispatcher.BeginInvoke(DispatcherPriority.Loaded, ScrollToSelectedTile);
        vm.ItemAdded += FocusSelectedTile;
        vm.PageDeleted += FocusSelectedPage;
        vm.PropertyChanged += (_, e) =>
        {
            // Hides the pane or button that may have the focus.
            if (e.PropertyName is nameof(vm.ShowsPreview) or nameof(vm.CanClosePanel))
                Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, FocusIfLost);
        };
        DataContext = vm;
        _autoScroll.Tick += OnAutoScroll;
        _holdTimer.Tick += OnHeld;
        // Posted so that showing this window returns to the companion before the dialog blocks.
        ContentRendered += (_, _) => Dispatcher.BeginInvoke(() =>
        {
            if (!vm.ShowLoadError()) Close();
        });
    }

    /// <summary>
    /// Limits the size to the screen it opens on. Must be called before it is shown, so that it is centered with
    /// the new size. At a high display scaling, it would otherwise open with its title bar outside the screen.
    /// </summary>
    internal void FitToScreen()
    {
        // CenterScreen centers on the screen with the mouse pointer.
        var pixels = System.Windows.Forms.Screen.FromPoint(System.Windows.Forms.Cursor.Position).WorkingArea;
        var dpi = VisualTreeHelper.GetDpi(this);
        FitTo(new Size(pixels.Width / dpi.DpiScaleX, pixels.Height / dpi.DpiScaleY));
    }

    internal void FitTo(Size area)
    {
        // The minimum size wins over the size, so it must fit too.
        MinWidth = Math.Min(MinWidth, area.Width);
        MinHeight = Math.Min(MinHeight, area.Height);
        Width = Math.Min(Width, area.Width);
        Height = Math.Min(Height, area.Height);
    }

    private void OnWindowSizeChanged(object sender, SizeChangedEventArgs e)
    {
        ViewModel.IsNarrow = e.NewSize.Width < EditorViewModel.SideBySideWidth;
        FitAboveKeyboard();
    }

    private void ScrollToSelectedTile()
    {
        if (TileList.ItemContainerGenerator.ContainerFromItem(ViewModel.SelectedTile) is ListBoxItem tile)
            tile.BringIntoView();
    }

    /// <summary>Ctrl+click deselects a list item, but there is always a current page.</summary>
    private void OnPageSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (PageList.SelectedIndex < 0 && ViewModel.SelectedPage is { } page)
            Dispatcher.BeginInvoke(() => PageList.SelectedIndex = PageList.Items.IndexOf(page));
    }

    private void OnPreviewBackgroundClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source &&
            GetTile(source) == null && FindAncestor<ScrollBar>(source) == null &&
            // Not the open list of "Add item". It is not in this window, but its events arrive here too.
            TileArea.IsAncestorOf(source) &&
            !ItemBar.IsAncestorOf(source) && !AddItemMenu.IsAncestorOf(source))
            ViewModel.SelectedTile = null;
    }

    private void OnMoveToPageClick(object sender, RoutedEventArgs e) =>
        ViewModel.MoveToPageCommand.Execute(((MenuItem)sender).DataContext);

    /// <summary>
    /// Starts a new undo step for a drag or click on a slider, even after using its keys. Also focuses it,
    /// which a click on the track doesn't do. The slider marks the click as handled, so this is on the panel around it.
    /// </summary>
    private void OnSettingsPressed(object sender, MouseButtonEventArgs e)
    {
        ViewModel.EndTyping();
        FindAncestor<Slider>(e.OriginalSource as DependencyObject)?.Focus();
    }

    /// <summary>The next drag or click is a new undo step.</summary>
    private void OnSliderReleased(object sender, MouseButtonEventArgs e) => ViewModel.EndTyping();

    private void OnFieldLostFocus(object sender, KeyboardFocusChangedEventArgs e) => ViewModel.EndTyping();

    private void OnBrowsePathClick(object sender, RoutedEventArgs e)
    {
        // Kept from before the dialog opens, so the result can only go to this item.
        if (ViewModel.SelectedTile is not { } tile) return;

        if (tile.Type == LaunchItemType.Store)
        {
            var picker = new StoreAppPickerWindow { Owner = this };
            picker.Height = Math.Min(picker.Height, Math.Max(ActualHeight, picker.MinHeight));
            if (picker.ShowDialog() == true && picker.SelectedApp != null)
                ViewModel.SetStoreApp(tile, picker.SelectedApp.Name, picker.SelectedApp.Aumid);
        }
        else if (BrowseForFile("SelectApplicationTitle", "ExecutableFilter") is { } path)
        {
            ViewModel.SetExePath(tile, path);
        }
    }

    private void OnBrowseIconClick(object sender, RoutedEventArgs e)
    {
        if (ViewModel.SelectedTile is { } tile && BrowseForFile("SelectIconTitle", "ImageFilter") is { } path)
            ViewModel.SetCustomIcon(tile, path);
    }

    private string? BrowseForFile(string titleKey, string filterKey)
    {
        using var dialog = new System.Windows.Forms.OpenFileDialog
        {
            Title = Strings.Get(titleKey),
            Filter = Strings.Get(filterKey),
            CheckFileExists = true
        };
        // Without an owner, Windows picks one, and the dialog can open behind the editor.
        var result = dialog.ShowDialog(new DialogOwner(new WindowInteropHelper(this).Handle));
        Log.Write($"Editor: file dialog closed, result={result}");
        return result == System.Windows.Forms.DialogResult.OK ? dialog.FileName : null;
    }

    private sealed class DialogOwner(nint handle) : System.Windows.Forms.IWin32Window
    {
        public nint Handle { get; } = handle;
    }

    private void OnWindowClosing(object? sender, CancelEventArgs e)
    {
        // A name still being typed on a tile or page counts as a change.
        ViewModel.CommitRename();
        if (!ViewModel.IsDirty) return;

        var result = MessageDialog.Show(
            this,
            Strings.Get("UnsavedChangesMessage"),
            Strings.Get("UnsavedChangesTitle"),
            MessageBoxButton.YesNoCancel);

        if (result == MessageBoxResult.Yes)
            e.Cancel = !ViewModel.TrySave();
        else if (result != MessageBoxResult.No)
            e.Cancel = true;
    }

    private static T? FindDescendant<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if ((child as T ?? FindDescendant<T>(child)) is { } found) return found;
        }
        return null;
    }

    private static T? FindAncestor<T>(DependencyObject? element) where T : DependencyObject
    {
        while (element != null && element is not T)
            element = element is Visual ? VisualTreeHelper.GetParent(element) : LogicalTreeHelper.GetParent(element);
        return element as T;
    }
}
