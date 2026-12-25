using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Automation;
using LaunchDeck.Companion;
using LaunchDeck.Companion.Localization;

namespace LaunchDeck.Tests;

/// <summary>
/// Starts the real companion executable as the editor. The processes and kernel objects are named
/// after the config path, so an editor that is open on the same PC isn't touched.
/// </summary>
public sealed class EditorProcessTests : IDisposable
{
    private static readonly string Companion = Path.Combine(TestFolder.Path, "LaunchDeck.Companion.exe");
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);

    private readonly string _dir = Directory.CreateTempSubdirectory("launchdeck-process-").FullName;
    private string ConfigPath => Path.Combine(_dir, "config.json");

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    // Prevents: the editor's memory staying in use after it is closed, the companion waiting forever for an
    // editor that is gone, saves that don't reach the widget, a click on the gear that does nothing, and a
    // second editor that overwrites the first one's changes.
    [Fact]
    public void Editor_OpensOnceReportsSavesAndEndsWhenItIsClosed()
    {
        File.WriteAllText(ConfigPath, """
            {"schemaVersion":2,"defaultPageId":"home","pages":[{"id":"home","name":"Home","items":[
              {"id":"a","name":"First tile","type":"Url","path":"https://a.invalid"},
              {"id":"b","name":"Second tile","type":"Url","path":"https://b.invalid"}]}]}
            """);
        using var saved = new AutoResetEvent(false);
        Assert.True(EditorProcess.Closed.WaitOne(0));

        EditorProcess.Open(ConfigPath, () => saved.Set(), Companion);
        using var editor = Process.GetProcessById(EditorProcess.ProcessId!.Value);
        try
        {
            Assert.False(EditorProcess.Closed.WaitOne(0));
            WaitUntil(() =>
            {
                Assert.False(editor.HasExited, "The editor's process ended before it showed a window.");
                editor.Refresh();
                return editor.MainWindowHandle != IntPtr.Zero;
            }, "The editor did not show a window.");
            var window = editor.MainWindowHandle;
            // So that a new companion doesn't end it along with one that hangs.
            Assert.True(EditorProcess.IsEditor(editor.Id));
            Assert.False(EditorProcess.IsEditor(Environment.ProcessId));

            ShowWindow(window, SW_MINIMIZE);
            WaitUntil(() => IsIconic(window), "The editor was not minimized.");
            EditorProcess.Open(ConfigPath, () => saved.Set(), Companion);
            WaitUntil(() => !IsIconic(window), "The open editor was not restored.");

            // From a companion that doesn't know about the open editor.
            ShowWindow(window, SW_MINIMIZE);
            WaitUntil(() => IsIconic(window), "The editor was not minimized again.");
            using var second = Process.Start(Companion, EditorProcess.GetArguments(ConfigPath));
            Assert.True(second.WaitForExit((int)Timeout.TotalMilliseconds));
            Assert.Equal(0, second.ExitCode);
            WaitUntil(() => !IsIconic(window), "The open editor was not restored by the second one.");
            Assert.False(editor.HasExited);

            Assert.False(saved.WaitOne(0));
            DeleteFirstTileAndSave(window);
            Assert.True(saved.WaitOne(Timeout), "The save was not reported.");
            Assert.DoesNotContain("First tile", File.ReadAllText(ConfigPath));

            Assert.True(editor.CloseMainWindow());
            Assert.True(editor.WaitForExit((int)Timeout.TotalMilliseconds), "The editor's process is still running.");
            Assert.True(EditorProcess.Closed.WaitOne(Timeout));
            // Prevents: closing the editor crashing its process, as an error while closing the window did.
            Assert.Equal(0, EditorProcess.LastExitCode);
        }
        finally
        {
            if (!editor.HasExited) editor.Kill();
        }
    }

    // Prevents: a companion that can't start the editor staying alive forever, waiting for it to be closed.
    [Fact]
    public void Open_WhenTheProcessCannotStart_ThrowsAndIsNotOpen()
    {
        Assert.ThrowsAny<Exception>(() =>
            EditorProcess.Open(ConfigPath, () => { }, Path.Combine(_dir, "missing.exe")));
        Assert.True(EditorProcess.Closed.WaitOne(0));
    }

    private static void DeleteFirstTileAndSave(nint window)
    {
        var editor = AutomationElement.FromHandle(window);
        AutomationElement? tile = null;
        // The name also says the tile's size and place.
        WaitUntil(() => (tile = editor
            .FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ListItem))
            .Cast<AutomationElement>()
            .FirstOrDefault(item => item.Current.Name.StartsWith("First tile"))) != null, "The tile was not found.");
        ((SelectionItemPattern)tile!.GetCurrentPattern(SelectionItemPattern.Pattern)).Select();
        Click(editor, "Delete");
        Click(editor, "Save");
    }

    private static void Click(AutomationElement window, string stringKey)
    {
        AutomationElement? button = null;
        WaitUntil(() => (button = window.FindFirst(TreeScope.Descendants, new AndCondition(
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button),
            new PropertyCondition(AutomationElement.NameProperty, Strings.Get(stringKey)),
            new PropertyCondition(AutomationElement.IsEnabledProperty, true)))) != null, $"{stringKey} was not found.");
        ((InvokePattern)button!.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
    }

    private static void WaitUntil(Func<bool> condition, string message)
    {
        var stopwatch = Stopwatch.StartNew();
        while (!condition())
        {
            Assert.True(stopwatch.Elapsed < Timeout, message);
            Thread.Sleep(50);
        }
    }

    private const int SW_MINIMIZE = 6;

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(nint window, int command);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(nint window);
}
