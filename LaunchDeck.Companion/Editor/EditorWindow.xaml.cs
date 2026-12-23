using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using LaunchDeck.Companion.Localization;

namespace LaunchDeck.Companion.Editor;

public partial class EditorWindow : Window
{
    private EditorViewModel ViewModel => (EditorViewModel)DataContext;

    public EditorWindow(string configPath, Action? onSaved)
    {
        InitializeComponent();
        var vm = new EditorViewModel(configPath, onSaved);
        vm.ConfirmAction = (message, title) =>
            MessageDialog.Show(this, message, title, MessageBoxButton.YesNo) == MessageBoxResult.Yes;
        vm.ShowErrorAction = (message, title) =>
            MessageDialog.Show(this, message, title, MessageBoxButton.OK);
        DataContext = vm;
        // Posted so that showing this window returns to the companion before the dialog blocks.
        ContentRendered += (_, _) => Dispatcher.BeginInvoke(vm.ShowLoadError);
    }

    private void OnEditClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.Tag is ItemViewModel item)
            ViewModel.Edit(item);
    }

    private void OnDeleteClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.Tag is ItemViewModel item)
            ViewModel.Delete(item);
    }

    private void OnMoveUpClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.Tag is ItemViewModel item)
            ViewModel.MoveUp(item);
    }

    private void OnMoveDownClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.Tag is ItemViewModel item)
            ViewModel.MoveDown(item);
    }

    private void OnAddExeClick(object sender, RoutedEventArgs e)
    {
        ViewModel.AddExeCommand.Execute(null);
    }

    private void OnAddUrlClick(object sender, RoutedEventArgs e)
    {
        ViewModel.AddUrlCommand.Execute(null);
    }

    private void OnAddStoreClick(object sender, RoutedEventArgs e)
    {
        ViewModel.AddStoreCommand.Execute(null);
    }

    private void OnBrowsePathClick(object sender, RoutedEventArgs e)
    {
        if (ViewModel.EditIsStore)
        {
            var picker = new StoreAppPickerWindow { Owner = this };
            if (picker.ShowDialog() == true && picker.SelectedApp != null)
            {
                var app = picker.SelectedApp;
                ViewModel.EditName = app.Name;
                ViewModel.EditPath = $@"shell:AppsFolder\{app.Aumid}";
            }
        }
        else
        {
            using var dialog = new System.Windows.Forms.OpenFileDialog
            {
                Title = Strings.Get("SelectApplicationTitle"),
                Filter = Strings.Get("ExecutableFilter"),
                CheckFileExists = true
            };
            if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK)
                ViewModel.EditPath = dialog.FileName;
        }
    }

    private void OnBrowseIconClick(object sender, RoutedEventArgs e)
    {
        using var dialog = new System.Windows.Forms.OpenFileDialog
        {
            Title = Strings.Get("SelectIconTitle"),
            Filter = Strings.Get("ImageFilter"),
            CheckFileExists = true
        };
        if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK)
            ViewModel.EditIcon = dialog.FileName;
    }

    private void OnBackdropClick(object sender, MouseButtonEventArgs e)
    {
        ViewModel.DialogCancelCommand.Execute(null);
    }

    private void OnWindowClosing(object? sender, CancelEventArgs e)
    {
        if (!ViewModel.IsDirty) return;

        var result = MessageDialog.Show(
            this,
            Strings.Get("UnsavedChangesMessage"),
            Strings.Get("UnsavedChangesTitle"),
            MessageBoxButton.YesNoCancel);

        if (result == MessageBoxResult.Yes)
            e.Cancel = !ViewModel.TrySave();
        else if (result == MessageBoxResult.Cancel)
            e.Cancel = true;
    }
}
