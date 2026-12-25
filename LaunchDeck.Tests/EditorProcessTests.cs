using System.Diagnostics;
using LaunchDeck.Companion;

namespace LaunchDeck.Tests;

/// <summary>
/// Starts the real companion executable as the editor. The processes and kernel objects are named
/// after the config path, so an editor that is open on the same PC isn't touched.
/// </summary>
public sealed class EditorProcessTests : IDisposable
{
    private static readonly string Companion = Path.Combine(AppContext.BaseDirectory, "LaunchDeck.Companion.exe");
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);

    private readonly string _dir = Directory.CreateTempSubdirectory("launchdeck-process-").FullName;
    private string ConfigPath => Path.Combine(_dir, "config.json");

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    // Prevents: the editor's memory staying in use after it is closed, the companion waiting forever
    // for an editor that is gone, and a second click opening a second editor that overwrites the first one's changes.
    [Fact]
    public void Editor_OpensOnceAndItsProcessEndsWhenItIsClosed()
    {
        using var saved = new AutoResetEvent(false);
        Assert.True(EditorProcess.Closed.WaitOne(0));

        EditorProcess.Open(ConfigPath, () => saved.Set(), Companion);
        using var editor = FindEditor();
        try
        {
            Assert.False(EditorProcess.Closed.WaitOne(0));
            WaitForWindow(editor);

            // From this companion, and from one that doesn't know about the open editor.
            EditorProcess.Open(ConfigPath, () => saved.Set(), Companion);
            using var second = Process.Start(Companion, [EditorProcess.Argument, ConfigPath]);
            Assert.True(second.WaitForExit(Timeout));
            Assert.Equal(0, second.ExitCode);
            Assert.False(editor.HasExited);

            Assert.False(saved.WaitOne(0));
            using (var savedByEditor = EditorProcess.CreateEvent("Saved", ConfigPath))
                savedByEditor.Set();
            Assert.True(saved.WaitOne(Timeout));

            Assert.True(editor.CloseMainWindow());
            Assert.True(editor.WaitForExit(Timeout), "The editor's process is still running.");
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

    private static Process FindEditor()
    {
        var id = EditorProcess.ProcessId;
        Assert.NotNull(id);
        return Process.GetProcessById(id.Value);
    }

    private static void WaitForWindow(Process process)
    {
        var stopwatch = Stopwatch.StartNew();
        while (process.MainWindowHandle == 0)
        {
            Assert.False(process.HasExited, "The editor's process ended before it showed a window.");
            Assert.True(stopwatch.Elapsed < Timeout, "The editor did not show a window.");
            Thread.Sleep(50);
            process.Refresh();
        }
    }
}
