using System;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace LaunchDeck.Companion;

/// <summary>
/// Runs the editor in a second companion process. WPF never returns most of its memory, and the
/// companion runs for as long as the widget does, so the editor must not be opened in the companion itself.
/// </summary>
internal static class EditorProcess
{
    internal const string Argument = "--editor";

    private static readonly object Lock = new();
    private static readonly ManualResetEvent ClosedEvent = new(true);
    private static Process? _process;
    private static EventWaitHandle? _savedEvent;
    private static RegisteredWaitHandle? _savedRegistration;
    private static string? _savedEventName;
    private static EventWaitHandle? _activateEvent;

    /// <summary>Set while no editor started by this process is open.</summary>
    internal static WaitHandle Closed => ClosedEvent;

    /// <summary>How the last editor that this process started has ended. 0 unless it failed.</summary>
    internal static int? LastExitCode { get; private set; }

    /// <summary>The open editor that this process started, if any.</summary>
    internal static int? ProcessId
    {
        get { lock (Lock) return _process?.Id; }
    }

    /// <summary>
    /// Opens the editor, or brings it to the front if it is open. Calls <paramref name="onSaved"/> on
    /// another thread each time the editor has saved the config.
    /// </summary>
    internal static void Open(string configPath, Action onSaved, string? companionPath = null)
    {
        lock (Lock)
        {
            ListenForSaves(configPath, onSaved);

            if (_process != null)
            {
                Log.Write("EditorProcess: editor already open, activating");
                _activateEvent!.Set();
                return;
            }

            _activateEvent?.Dispose();
            _activateEvent = CreateEvent("Activate", configPath);
            var start = new ProcessStartInfo(companionPath ?? Environment.ProcessPath, GetArguments(configPath)) { UseShellExecute = false };
            var process = new Process { StartInfo = start, EnableRaisingEvents = true };
            process.Exited += (_, _) => OnExited(process, () => Open(configPath, onSaved, companionPath));

            // Before the start, because the editor can end before Start returns.
            _process = process;
            ClosedEvent.Reset();
            try
            {
                process.Start();
            }
            catch
            {
                _process = null;
                ClosedEvent.Set();
                process.Dispose();
                throw;
            }
            Log.Write($"EditorProcess: started pid={process.Id}");
        }
    }

    /// <summary>A path can't contain quotes, and a file's path doesn't end with a backslash.</summary>
    internal static string GetArguments(string configPath) => $"{Argument} \"{configPath}\"";

    private static void OnExited(Process process, Action openAgain)
    {
        lock (Lock)
        {
            LastExitCode = process.ExitCode;
            Log.Write($"EditorProcess: ended with code {LastExitCode}");
            _process = null;
            process.Dispose();

            // The user asked for the editor while it was closing.
            if (_activateEvent!.WaitOne(0))
            {
                try
                {
                    openAgain();
                    return;
                }
                catch (Exception ex)
                {
                    Log.Write($"EditorProcess: could not open again — {Log.Describe(ex)}");
                }
            }
            ClosedEvent.Set();
        }
    }

    /// <summary>
    /// Calls <paramref name="onSaved"/> on another thread each time an editor saves this config. Also called
    /// when the widget loads the config, because an editor that an earlier companion started can still be open.
    /// </summary>
    internal static void ListenForSaves(string configPath, Action onSaved)
    {
        lock (Lock)
        {
            var name = GetName("Saved", configPath);
            if (name == _savedEventName)
                return;

            _savedRegistration?.Unregister(null);
            _savedEvent?.Dispose();
            _savedEvent = CreateEvent("Saved", configPath);
            _savedEventName = name;
            _savedRegistration = ThreadPool.RegisterWaitForSingleObject(
                _savedEvent, (_, _) => onSaved(), null, Timeout.InfiniteTimeSpan, executeOnlyOnce: false);
        }
    }

    /// <summary>Marks this process as an editor until the result is disposed, see <see cref="IsEditor"/>.</summary>
    internal static IDisposable MarkAsEditor() =>
        new EventWaitHandle(false, EventResetMode.ManualReset, GetMarkerName(Environment.ProcessId));

    /// <summary>Whether a companion process is an open editor, which can have unsaved changes.</summary>
    internal static bool IsEditor(int processId)
    {
        if (!EventWaitHandle.TryOpenExisting(GetMarkerName(processId), out var marker))
            return false;
        marker.Dispose();
        return true;
    }

    private static string GetMarkerName(int processId) => $"Local\\LaunchDeckEditorProcess_{processId}";

    internal static EventWaitHandle CreateEvent(string purpose, string configPath) =>
        new(false, EventResetMode.AutoReset, GetName(purpose, configPath));

    /// <summary>The name of a kernel object that the companion and the editor of one config share.</summary>
    internal static string GetName(string purpose, string configPath)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(configPath.ToUpperInvariant()));
        return $"Local\\LaunchDeckEditor{purpose}_{Convert.ToHexString(hash)[..16]}";
    }
}
