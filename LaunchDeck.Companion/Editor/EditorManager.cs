using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace LaunchDeck.Companion;

/// <summary>The editor's own process, which <see cref="EditorProcess"/> starts. It ends when the editor is closed.</summary>
internal static class EditorManager
{
    /// <summary>Shows the editor and returns the exit code once it is closed. If one is open for this config, activates that one instead.</summary>
    internal static int Run(string configPath)
    {
        using var mutex = new Mutex(false, EditorProcess.GetName("Open", configPath));
        using var activateEvent = EditorProcess.CreateEvent("Activate", configPath);
        bool isOnlyEditor;
        try { isOnlyEditor = mutex.WaitOne(0); }
        catch (AbandonedMutexException) { isOnlyEditor = true; }

        if (!isOnlyEditor)
        {
            Log.Write("EditorManager: another editor is open, activating it");
            activateEvent.Set();
            return 0;
        }

        try
        {
            using var savedEvent = EditorProcess.CreateEvent("Saved", configPath);
            using var marker = EditorProcess.MarkAsEditor();
            var exitCode = 0;
            var thread = new Thread(() =>
            {
                try
                {
                    ShowEditor(configPath, activateEvent, savedEvent);
                }
                catch (Exception ex)
                {
                    Log.Write($"EditorManager: editor failed — {Log.Describe(ex)}");
                    exitCode = 1;
                }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join();
            return exitCode;
        }
        finally
        {
            mutex.ReleaseMutex();
        }
    }

    private static void ShowEditor(string configPath, EventWaitHandle activateEvent, EventWaitHandle savedEvent)
    {
        _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var dispatcher = Dispatcher.CurrentDispatcher;

        Log.Write("EditorManager: creating new window");
        var window = new Editor.EditorWindow(configPath, () => savedEvent.Set());
        RegisteredWaitHandle? activation = null;
        window.Closed += (_, _) =>
        {
            // From now on, a request to activate stays unanswered, and the companion opens a new editor.
            activation?.Unregister(null);
            Log.Write("EditorManager: window closed");
            dispatcher.BeginInvokeShutdown(DispatcherPriority.Normal);
        };

        activation = ThreadPool.RegisterWaitForSingleObject(
            activateEvent, (_, _) => dispatcher.BeginInvoke(() => Activate(window)), null,
            Timeout.InfiniteTimeSpan, executeOnlyOnce: false);
        ShutdownListener.Start(() => !HasUnsavedChanges(window), () =>
        {
            Log.Write("EditorManager: Windows asked the editor to close");
            dispatcher.BeginInvoke(window.Close);
        });

        window.FitToScreen();
        window.Show();
        _ = BringToFrontAsync(window);
        // Not Application.Run: it would answer Windows' request to close by itself, without asking about unsaved changes.
        Dispatcher.Run();
    }

    /// <summary>Can be called from any thread. True also if the editor does not answer.</summary>
    private static bool HasUnsavedChanges(Editor.EditorWindow window)
    {
        try
        {
            return window.Dispatcher.Invoke(() => window.HasUnsavedChanges,
                DispatcherPriority.Send, CancellationToken.None, TimeSpan.FromSeconds(2));
        }
        catch (Exception ex)
        {
            Log.Write($"EditorManager: unsaved changes unknown — {Log.Describe(ex)}");
            return true;
        }
    }

    private static void Activate(Window window)
    {
        if (window.WindowState == WindowState.Minimized)
            window.WindowState = WindowState.Normal;
        window.Activate();
        _ = BringToFrontAsync(window);
    }

    private static async Task BringToFrontAsync(Window window)
    {
        try
        {
            var hWnd = new WindowInteropHelper(window).Handle;
            // Game Bar can take the focus back while it closes. Launched apps wait as long.
            await Task.Delay(350);
            // Not on the window's own thread, which must keep responding while this waits.
            var focus = await Task.Run(() => NativeMethods.FocusOwnWindowAsync(hWnd));
            Log.Write($"EditorManager: focus complete success={focus.Success} reason={focus.Reason} attempts={focus.Attempts} elapsedMs={focus.ElapsedMs} foreground={focus.ForegroundWindow}");
        }
        catch (Exception ex)
        {
            Log.Write($"EditorManager: focus failed — {Log.Describe(ex)}");
        }
    }
}
