using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using LaunchDeck.Companion.Localization;

namespace LaunchDeck.Companion.Editor;

public partial class StoreAppPickerWindow : Window
{
    private List<StoreAppInfo> _allApps = new();
    private bool _loaded;
    public StoreAppInfo? SelectedApp { get; private set; }

    public StoreAppPickerWindow()
    {
        InitializeComponent();
        NativeMethods.UseDarkTitleBar(this);
        Loaded += OnLoaded;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        SearchBox.Focus();
        try
        {
            _allApps = await Task.Run(StoreAppEnumerator.GetInstalledApps);
        }
        catch (Exception ex)
        {
            // Windows reports package problems with many exception types. None may end the editor,
            // which could have unsaved changes.
            Log.Write($"StoreAppPicker: could not list apps — {Log.Describe(ex)}");
            LiveRegion.SetText(StatusText, Strings.Get("AppsUnavailable"));
            return;
        }

        _loaded = true;
        ApplyFilter();
    }

    private void ApplyFilter()
    {
        if (!_loaded) return;
        var filter = SearchBox.Text.Trim();
        var filtered = string.IsNullOrEmpty(filter)
            ? _allApps
            : _allApps.Where(a => a.Name.Contains(filter, StringComparison.OrdinalIgnoreCase)).ToList();

        AppList.Items.Clear();
        foreach (var app in filtered)
        {
            AppList.Items.Add(new PickerEntry(app.Name, app.Aumid, app.IconPath));
        }

        StatusText.Visibility = filtered.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        LiveRegion.SetText(StatusText, filtered.Count == 0 ? Strings.Get("NoAppsFound") : "");
    }

    private void OnSearchTextChanged(object sender, TextChangedEventArgs e)
    {
        ApplyFilter();
    }

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        OkButton.IsEnabled = AppList.SelectedItem != null;
    }

    private void OnOkClick(object sender, RoutedEventArgs e)
    {
        ConfirmSelection();
    }

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private void OnListDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (AppList.SelectedItem != null)
            ConfirmSelection();
    }

    private void ConfirmSelection()
    {
        if (AppList.SelectedItem is PickerEntry entry)
        {
            SelectedApp = new StoreAppInfo(entry.Name, entry.Aumid, entry.IconPath);
            DialogResult = true;
            Close();
        }
    }
}

internal record PickerEntry(string Name, string Aumid, string? IconPath)
{
    public Visibility FallbackVisibility =>
        string.IsNullOrEmpty(IconPath) ? Visibility.Visible : Visibility.Collapsed;
    public override string ToString() => Name;
}
