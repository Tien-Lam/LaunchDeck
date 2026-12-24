using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;

namespace LaunchDeck.Companion;

public static class EditorManager
{
    private static Thread? _staThread;
    private static System.Windows.Threading.Dispatcher? _dispatcher;
    private static Editor.EditorWindow? _editorWindow;
    private static readonly object Lock = new();
    private static readonly ManualResetEvent ClosedEvent = new(true);

    /// <summary>Set while no editor is open.</summary>
    internal static WaitHandle Closed => ClosedEvent;

    /// <summary>Can be called from any thread. True also if the editor does not answer.</summary>
    internal static bool HasUnsavedChanges
    {
        get
        {
            var window = _editorWindow;
            if (window == null) return false;
            try
            {
                return window.Dispatcher.Invoke(() => window.HasUnsavedChanges,
                    System.Windows.Threading.DispatcherPriority.Send, CancellationToken.None, TimeSpan.FromSeconds(2));
            }
            catch (Exception ex)
            {
                Log.Write($"EditorManager: unsaved changes unknown — {Log.Describe(ex)}");
                return true;
            }
        }
    }

    private static void EnsureStaThread()
    {
        if (_staThread != null && _staThread.IsAlive && _dispatcher != null)
            return;

        var ready = new ManualResetEventSlim();
        _staThread = new Thread(() =>
        {
            if (Application.Current == null)
            {
                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
#pragma warning disable WPF0001
                app.ThemeMode = ThemeMode.Dark;
#pragma warning restore WPF0001
            }
            _dispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
            ready.Set();
            System.Windows.Threading.Dispatcher.Run();
        });
        _staThread.SetApartmentState(ApartmentState.STA);
        _staThread.IsBackground = true;
        _staThread.Start();
        ready.Wait();
    }

    public static void OpenEditor(string configPath, Action? onSaved)
    {
        System.Windows.Threading.Dispatcher dispatcher;
        lock (Lock)
        {
            EnsureStaThread();
            dispatcher = _dispatcher!;
        }

        // Invoke outside the lock to avoid deadlock: Closed handler acquires Lock
        // on the STA thread, so holding Lock here while blocking on Invoke would deadlock.
        dispatcher.Invoke(() =>
        {
            if (_editorWindow != null)
            {
                Log.Write("EditorManager: editor already open, activating");
                if (_editorWindow.WindowState == WindowState.Minimized)
                    _editorWindow.WindowState = WindowState.Normal;
                _editorWindow.Activate();
                _ = BringToFrontAsync(_editorWindow);
                return;
            }

            Log.Write("EditorManager: creating new window");
            _editorWindow = new Editor.EditorWindow(configPath, onSaved);
            ClosedEvent.Reset();
            _editorWindow.Closed += (_, _) =>
            {
                Log.Write("EditorManager: window closed");
                lock (Lock)
                    _editorWindow = null;
                ClosedEvent.Set();
            };
            _editorWindow.FitToScreen();
            _editorWindow.Show();
            _ = BringToFrontAsync(_editorWindow);
        });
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
