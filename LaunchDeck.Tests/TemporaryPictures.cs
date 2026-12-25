using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using LaunchDeck.Companion.Editor;

namespace LaunchDeck.Tests;

/// <summary>TEMPORARY, not for main: draws the editor into the CI evidence, to compare both runtimes by eye.</summary>
[CollectionDefinition("Pictures", DisableParallelization = true)]
[Collection("Pictures")]
public sealed class TemporaryPictures
{
    [Fact]
    public void Draw() => WpfThread.Run(() =>
    {
        var root = Environment.GetEnvironmentVariable("GITHUB_WORKSPACE");
        if (root == null) return;
        var target = Path.Combine(root, "artifacts", "ci-evidence", "pictures");
        Directory.CreateDirectory(target);
        ListFiles(root, Path.Combine(target, "companion-files.txt"));
#if NET9_0_OR_GREATER
#pragma warning disable WPF0001
        Application.Current.ThemeMode = ThemeMode.Dark;
#endif
        var config = Path.Combine(target, "config.json");
        File.WriteAllText(config, """
            {"schemaVersion":2,"defaultPageId":"home","pages":[
              {"id":"home","name":"Home","items":[
                {"id":"a","name":"Notepad","path":"C:\\Windows\\notepad.exe","columnSpan":2,"rowSpan":2},
                {"id":"b","name":"GitHub","type":"url","path":"https://github.com"},
                {"id":"c","name":"Explorer","path":"C:\\Windows\\explorer.exe"},
                {"id":"d","name":"Spotify","type":"store","path":"shell:AppsFolder\\Spotify!App","columnSpan":2},
                {"id":"e","name":"Missing","path":"C:\\missing.exe"}]},
              {"id":"games","name":"Games","items":[]},{"id":"work","name":"Work","items":[]}]}
            """);
        var window = new EditorWindow(config, null)
        {
            WindowStartupLocation = WindowStartupLocation.Manual, Left = 0, Top = 0, ShowInTaskbar = false
        };
        try
        {
            window.Show();
            var vm = (EditorViewModel)window.DataContext;
            Wait(1500);
            vm.SelectedTile = vm.Tiles[0];
            Save(window, target, "1-item");
            foreach (var expander in FindAll<Expander>(window)) expander.IsExpanded = true;
            Save(window, target, "2-more-options");
            foreach (var menu in FindAll<MenuItem>(window).Take(1))
            {
                menu.IsSubmenuOpen = true;
                Wait(400);
                SavePopup(menu.Template.FindName("PART_Popup", menu) as Popup, target, "3-add-menu");
                menu.IsSubmenuOpen = false;
            }
            var context = ((ListBox)window.FindName("TileList")).ContextMenu!;
            context.PlacementTarget = (UIElement)window.FindName("TileList");
            context.IsOpen = true;
            Wait(400);
            Save(context, target, "4-tile-menu");
            context.IsOpen = false;
            vm.IsSettingsOpen = true;
            Save(window, target, "5-settings");
            foreach (var combo in FindAll<ComboBox>(window).Where(c => c.IsVisible).Take(1))
            {
                combo.IsDropDownOpen = true;
                Wait(400);
                SavePopup(combo.Template.FindName("PART_Popup", combo) as Popup, target, "6-combo-list");
                combo.IsDropDownOpen = false;
            }
            window.Width = 560;
            window.Height = 460;
            vm.IsSettingsOpen = false;
            vm.SelectedTile = vm.Tiles[0];
            Save(window, target, "7-narrow");
            window.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
            {
                var dialog = window.OwnedWindows.Cast<Window>().First();
                Save(dialog, target, "8-dialog");
                dialog.Close();
            }));
            MessageDialog.Show(window, "You have unsaved changes. Save them?", "Unsaved changes", MessageBoxButton.YesNoCancel);
            var picker = new StoreAppPickerWindow { Left = 0, Top = 0, WindowStartupLocation = WindowStartupLocation.Manual };
            picker.Show();
            Wait(1500);
            var list = (ListView)picker.FindName("AppList");
            list.Items.Add(new PickerEntry("Calculator", "a", null));
            list.Items.Add(new PickerEntry("Photos", "b", null));
            list.SelectedIndex = 0;
            Save(picker, target, "9-app-picker");
            picker.Close();
        }
        finally
        {
            ((EditorViewModel)window.DataContext).ConfirmAction = (_, _) => true;
            ((EditorViewModel)window.DataContext).TrySave();
            window.Close();
#if NET9_0_OR_GREATER
            Application.Current.ThemeMode = ThemeMode.None;
#endif
        }
    });

    private static void ListFiles(string root, string file)
    {
        var bin = Path.Combine(root, "LaunchDeck.Companion", "bin");
        File.WriteAllLines(file, Directory.GetFiles(bin, "*", SearchOption.AllDirectories)
            .Select(f => $"{new FileInfo(f).Length}\t{f.Substring(bin.Length)}"));
    }

    private static void SavePopup(Popup? popup, string target, string name)
    {
        if (popup?.Child is FrameworkElement child) Save(child, target, name);
    }

    private static void Save(FrameworkElement element, string target, string name)
    {
        Wait(400);
        const double scale = 2;
        var drawing = new DrawingVisual();
        using (var context = drawing.RenderOpen())
        {
            var area = new Rect(0, 0, element.ActualWidth, element.ActualHeight);
            context.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x20, 0x20, 0x20)), null, area);
            context.DrawRectangle(new VisualBrush(element) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = area }, null, area);
        }
        var bitmap = new RenderTargetBitmap((int)(element.ActualWidth * scale), (int)(element.ActualHeight * scale),
            96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bitmap.Render(drawing);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(Path.Combine(target, name + ".png"));
        encoder.Save(stream);
    }

    private static void Wait(int milliseconds)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(milliseconds) };
        timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }

    private static IEnumerable<T> FindAll<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) yield return match;
            foreach (var nested in FindAll<T>(child)) yield return nested;
        }
    }
}
