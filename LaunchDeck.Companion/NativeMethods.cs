using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;

namespace LaunchDeck.Companion;

internal static class NativeMethods
{
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern nint ExtractAssociatedIcon(nint instance, StringBuilder path, ref ushort index);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(nint icon);

    [DllImport("kernel32.dll")]
    private static extern nint OpenProcess(uint access, bool inheritHandle, uint processId);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern bool QueryFullProcessImageName(nint process, uint flags, StringBuilder path, ref int length);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(nint handle);

    /// <summary>The icon of a program. .NET Framework's own method refuses network paths.</summary>
    public static Bitmap? ExtractIcon(string path)
    {
        // Windows can write another path into the buffer, and expects this size.
        const int maxPath = 260;
        path = Path.GetFullPath(path);
        if (path.Length >= maxPath) return null;
        ushort index = 0;
        var handle = ExtractAssociatedIcon(0, new StringBuilder(path, maxPath), ref index);
        if (handle == 0) return null;
        try
        {
            using var icon = Icon.FromHandle(handle);
            return icon.ToBitmap();
        }
        finally
        {
            DestroyIcon(handle);
        }
    }

    private delegate bool EnumWindowsProc(nint hWnd, nint lParam);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, nint lParam);

    [DllImport("user32.dll")]
    private static extern bool EnumChildWindows(nint hWndParent, EnumWindowsProc lpEnumFunc, nint lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetForegroundWindow(nint hWnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(nint hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern bool BringWindowToTop(nint hWnd);

    [DllImport("user32.dll")]
    private static extern nint SetFocus(nint hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(nint hWnd);

    [DllImport("user32.dll")]
    private static extern int GetWindowTextLength(nint hWnd);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint hWnd, out uint processId);

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("user32.dll")]
    private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);

    [DllImport("user32.dll")]
    private static extern nint GetLastActivePopup(nint hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(nint hWnd);

    [DllImport("user32.dll")]
    private static extern nint GetAncestor(nint hWnd, uint flags);

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(nint hWnd, int index);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(nint hWnd, int attribute, out int value, int size);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint hWnd, int attribute, in int value, int size);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(nint hWnd, char[] className, int maxCount);

    [DllImport("user32.dll")]
    private static extern uint SendInput(uint count, Input[] inputs, int size);

    [StructLayout(LayoutKind.Sequential)]
    private struct Input
    {
        public uint Type;
        public MouseInput Mouse;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInput
    {
        public int X;
        public int Y;
        public uint MouseData;
        public uint Flags;
        public uint Time;
        public nint ExtraInfo;
    }

    [DllImport("user32.dll", EntryPoint = "SendInput")]
    private static extern uint SendKeys(uint count, KeyInput[] inputs, int size);

    /// <summary>The same size as <see cref="Input"/>, which is a union in Windows.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct KeyInput
    {
        public uint Type;
        public KeyData Key;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KeyData
    {
        public ushort VirtualKey;
        public ushort ScanCode;
        public uint Flags;
        public uint Time;
        public nint ExtraInfo;
        private readonly uint _unused1;
        private readonly uint _unused2;
    }

    private const uint INPUT_KEYBOARD = 1;
    private const uint KEYEVENTF_EXTENDEDKEY = 1;
    private const uint KEYEVENTF_KEYUP = 2;
    private const int SW_RESTORE = 9;
    private const string CoreWindowClass = "Windows.UI.Core.CoreWindow";
    private const string AppFrameClass = "ApplicationFrameWindow";
    private const uint GA_ROOTOWNER = 3;
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TOPMOST = 0x8;
    private const int DWMWA_CLOAKED = 14;
    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    private const int DWMWA_CAPTION_COLOR = 35;
    // How long to wait for a Store app to get its own window frame.
    private const int StoreFrameTimeoutMs = 2000;
    // Other windows can still move while Game Bar closes, so look again after this time.
    private const int FrontRecheckMs = 300;

    /// <summary>Gives the title bar the editor's background color, or on Windows 10 the system's dark one.</summary>
    internal static void UseDarkTitleBar(System.Windows.Window window) => window.SourceInitialized += (_, _) =>
    {
        var hWnd = new System.Windows.Interop.WindowInteropHelper(window).Handle;
        DwmSetWindowAttribute(hWnd, DWMWA_USE_IMMERSIVE_DARK_MODE, 1, sizeof(int));
        DwmSetWindowAttribute(hWnd, DWMWA_CAPTION_COLOR, 0x202020, sizeof(int));
    };

    /// <summary>The window in front if it belongs to this process, or 0.</summary>
    internal static nint GetOwnForegroundWindow()
    {
        var window = GetForegroundWindow();
        GetWindowThreadProcessId(window, out var processId);
        return processId == Environment.ProcessId ? window : 0;
    }

    /// <summary>Presses and releases a key. It goes to the window in front.</summary>
    internal static void PressKey(ushort virtualKey)
    {
        if (virtualKey == 0) return;
        // The arrow and menu keys. Without the flag, they are the ones on the number pad.
        var flags = virtualKey is >= 0x25 and <= 0x28 or 0x5D ? KEYEVENTF_EXTENDEDKEY : 0;
        SendKeys(2,
        [
            new KeyInput { Type = INPUT_KEYBOARD, Key = new KeyData { VirtualKey = virtualKey, Flags = flags } },
            new KeyInput { Type = INPUT_KEYBOARD, Key = new KeyData { VirtualKey = virtualKey, Flags = flags | KEYEVENTF_KEYUP } }
        ], Marshal.SizeOf<KeyInput>());
    }

    internal static ForegroundObservation GetForegroundObservation()
    {
        var snapshot = GetForegroundSnapshot();
        return new ForegroundObservation
        {
            HWnd = FormatHwnd(snapshot.HWnd),
            ProcessId = snapshot.ProcessId,
            ProcessName = snapshot.ProcessName,
            Description = snapshot.Describe()
        };
    }

    internal static bool IsForegroundProcessExpected(string[] expectedProcessNames)
    {
        var foreground = GetForegroundSnapshot();
        return foreground.ProcessName != null &&
               expectedProcessNames.Contains(foreground.ProcessName, StringComparer.OrdinalIgnoreCase) ||
               WindowHasDescendantProcessName(foreground.HWnd, expectedProcessNames);
    }

    internal static async Task<FocusResult> FocusProcessAsync(
        Process process,
        string executablePath,
        int timeoutMs = 5000,
        int intervalMs = 100)
    {
        return await FocusLaunchTargetAsync(
            process,
            "exe",
            executablePath,
            timeoutMs,
            intervalMs);
    }

    internal static async Task<FocusResult> FocusLaunchTargetAsync(
        Process? process,
        string launchType,
        string launchPath,
        int timeoutMs = 5000,
        int intervalMs = 100)
    {
        var stopwatch = Stopwatch.StartNew();
        var processNames = FocusTargetResolver.GetCandidateProcessNames(process, launchType, launchPath);
        var events = new List<string>
        {
            $"candidates={string.Join(",", processNames)}"
        };
        var attempts = 0;
        WindowSnapshot? targetWindow = null;
        var launchedProcessId = TryGetProcessId(process);
        var launchedProcessName = TryGetProcessName(process);
        var isStoreApp = string.Equals(launchType, "store", StringComparison.OrdinalIgnoreCase);

        if (processNames.Length == 0)
        {
            return BuildFocusResult(
                success: false,
                reason: "no focus candidates",
                attempts,
                stopwatch,
                processNames,
                launchedProcessId,
                launchedProcessName,
                targetWindow,
                events);
        }

        while (stopwatch.ElapsedMilliseconds < timeoutMs)
        {
            attempts++;
            await Task.Delay(intervalMs);

            // Windows gives a Store app a bare window, and moves it into a frame once it has the focus.
            // The frame then still lies behind other windows, so focus the bare window and raise the frame.
            if (process != null && launchedProcessId is { } pid && isStoreApp)
            {
                var frame = FindAppFrame(pid);
                if (frame != 0)
                {
                    targetWindow = GetWindowSnapshot(frame);
                    if (await TryFocusWindowAsync(frame, [], events, "app-frame", isAppFrame: true) &&
                        await StaysInFrontAsync(frame, events))
                    {
                        return BuildFocusResult(
                            success: true,
                            reason: "focused launched app frame",
                            attempts,
                            stopwatch,
                            processNames,
                            launchedProcessId,
                            launchedProcessName,
                            targetWindow,
                            events);
                    }

                    continue;
                }

                if (stopwatch.ElapsedMilliseconds < StoreFrameTimeoutMs && !NeedsNoFrame(process))
                {
                    // No names: another window of the same app in the foreground doesn't count.
                    targetWindow = (await TryFocusProcessMainWindowAsync(process, [], events)).TargetWindow ?? targetWindow;
                    continue;
                }
            }

            if (process != null)
            {
                var mainWindowResult = await TryFocusProcessMainWindowAsync(process, processNames, events);
                targetWindow = mainWindowResult.TargetWindow ?? targetWindow;
                if (mainWindowResult.Success)
                {
                    return BuildFocusResult(
                        success: true,
                        reason: "focused launched process main window",
                        attempts,
                        stopwatch,
                        processNames,
                        launchedProcessId,
                        launchedProcessName,
                        targetWindow,
                        events);
                }
            }

            var matchingWindowResult = await TryFocusProcessWindowByNameAsync(processNames, events);
            targetWindow = matchingWindowResult.TargetWindow ?? targetWindow;
            if (matchingWindowResult.Success)
            {
                return BuildFocusResult(
                    success: true,
                    reason: "focused matching process window",
                    attempts,
                    stopwatch,
                    processNames,
                    launchedProcessId,
                    launchedProcessName,
                    targetWindow,
                    events);
            }
        }

        return BuildFocusResult(
            success: false,
            reason: $"timed out after {timeoutMs}ms",
            attempts,
            stopwatch,
            processNames,
            launchedProcessId,
            launchedProcessName,
            targetWindow,
            events);
    }

    /// <summary>
    /// Brings one of our own windows, or the dialog open on it, in front of other programs. Windows
    /// ignores a plain Activate while another program, such as Game Bar, is in the foreground.
    /// </summary>
    internal static async Task<FocusResult> FocusOwnWindowAsync(nint hWnd, int timeoutMs = 3000, int intervalMs = 100)
    {
        var stopwatch = Stopwatch.StartNew();
        using var process = Process.GetCurrentProcess();
        string[] processNames = [process.ProcessName];
        var events = new List<string>();
        var attempts = 0;
        var success = false;
        // The window can be closed in the meantime.
        while (!success && stopwatch.ElapsedMilliseconds < timeoutMs && IsWindowVisible(hWnd))
        {
            if (attempts++ > 0) await Task.Delay(intervalMs);
            success = await TryFocusWindowAsync(GetLastActivePopup(hWnd), processNames, events, "own-window", restore: false);
        }

        return BuildFocusResult(
            success,
            success ? "focused own window" : "window closed or timed out",
            attempts,
            stopwatch,
            processNames,
            process.Id,
            process.ProcessName,
            GetWindowSnapshot(hWnd),
            events);
    }

    private static FocusResult BuildFocusResult(
        bool success,
        string reason,
        int attempts,
        Stopwatch stopwatch,
        string[] processNames,
        int? launchedProcessId,
        string? launchedProcessName,
        WindowSnapshot? targetWindow,
        List<string> events)
    {
        var foreground = GetForegroundSnapshot();
        return new FocusResult
        {
            Success = success,
            Reason = reason,
            Attempts = attempts,
            ElapsedMs = (int)stopwatch.ElapsedMilliseconds,
            CandidateProcessNames = processNames,
            LaunchedProcessId = launchedProcessId,
            LaunchedProcessName = launchedProcessName,
            TargetWindow = targetWindow?.Describe(),
            ForegroundProcessId = foreground.ProcessId,
            ForegroundProcessName = foreground.ProcessName,
            ForegroundWindow = foreground.Describe(),
            Events = events.ToArray()
        };
    }

    /// <summary>The frame that holds this process's window, or zero if it has none (yet).</summary>
    private static nint FindAppFrame(int processId)
    {
        nint frame = 0;
        EnumWindows((hWnd, _) =>
        {
            if (!IsWindowVisible(hWnd) || GetClassName(hWnd) != AppFrameClass)
                return true;

            EnumChildWindows(hWnd, (child, _) =>
            {
                GetWindowThreadProcessId(child, out var childProcessId);
                if (childProcessId != processId)
                    return true;

                frame = hWnd;
                return false;
            }, 0);

            return frame == 0;
        }, 0);

        return frame;
    }

    /// <summary>
    /// True if the frame has the focus and no ordinary window lies above it. The focus alone proves nothing:
    /// the app's window inside the frame can have it while the frame is behind another program.
    /// </summary>
    private static bool IsAppFrameInFront(nint frame, nint foreground)
    {
        // Also true for a window inside the frame, and for a dialog that the app opened on it.
        bool BelongsToFrame(nint hWnd) => hWnd == frame || GetAncestor(hWnd, GA_ROOTOWNER) == frame;

        if (!BelongsToFrame(foreground))
            return false;

        var inFront = false;
        // Goes from the front window to the back one.
        EnumWindows((hWnd, _) =>
        {
            if (!IsWindowVisible(hWnd) || IsIconic(hWnd) || IsCloaked(hWnd))
                return true;

            inFront = BelongsToFrame(hWnd);
            // Windows that always stay on top, such as the taskbar, don't count, unless the app's own does.
            return !inFront && (GetWindowLong(hWnd, GWL_EXSTYLE) & WS_EX_TOPMOST) != 0;
        }, 0);

        return inFront;
    }

    private static bool IsCloaked(nint hWnd) =>
        DwmGetWindowAttribute(hWnd, DWMWA_CLOAKED, out var cloaked, sizeof(int)) == 0 && cloaked != 0;

    private static async Task<bool> StaysInFrontAsync(nint frame, List<string> events)
    {
        await Task.Delay(FrontRecheckMs);
        var stays = IsAppFrameInFront(frame, GetForegroundWindow());
        if (!stays) events.Add("app-frame: moved behind another window");
        return stays;
    }

    /// <summary>True if waiting for a frame is pointless, for example for Notepad, which has an ordinary window.</summary>
    private static bool NeedsNoFrame(Process process)
    {
        try
        {
            process.Refresh();
            // A process that handed over to a running one has exited, and never gets a window.
            return process.HasExited ||
                   (nint)process.MainWindowHandle != 0 && GetClassName(process.MainWindowHandle) != CoreWindowClass;
        }
        catch
        {
            return true;
        }
    }

    private static string GetClassName(nint hWnd)
    {
        var name = new char[256];
        return new string(name, 0, GetClassName(hWnd, name, name.Length));
    }

    private static async Task<(bool Success, WindowSnapshot? TargetWindow)> TryFocusProcessMainWindowAsync(
        Process process,
        string[] expectedProcessNames,
        List<string> events)
    {
        try
        {
            process.Refresh();
            nint hWnd = process.MainWindowHandle;
            if (hWnd == 0)
                return (false, null);

            var targetWindow = GetWindowSnapshot(hWnd);
            var success = await TryFocusWindowAsync(hWnd, expectedProcessNames, events, "main-window");
            return (success, targetWindow);
        }
        catch (InvalidOperationException)
        {
            events.Add("main-window: process exited");
            return (false, null);
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            events.Add($"main-window: access failed {ex.NativeErrorCode}");
            return (false, null);
        }
    }

    private static async Task<(bool Success, WindowSnapshot? TargetWindow)> TryFocusProcessWindowByNameAsync(
        string[] processNames,
        List<string> events)
    {
        WindowSnapshot? targetWindow = null;
        foreach (var processName in processNames)
        {
            Process[] processes;
            try
            {
                processes = Process.GetProcessesByName(processName);
            }
            catch (InvalidOperationException)
            {
                continue;
            }

            foreach (var process in processes.OrderByDescending(GetProcessStartTime))
            {
                using (process)
                {
                    try
                    {
                        process.Refresh();
                        nint hWnd = process.MainWindowHandle;
                        if (hWnd == 0)
                            continue;

                        targetWindow = GetWindowSnapshot(hWnd);
                        if (await TryFocusWindowAsync(hWnd, processNames, events, $"process-name:{processName}"))
                            return (true, targetWindow);
                    }
                    catch (InvalidOperationException) { }
                    catch (System.ComponentModel.Win32Exception ex)
                    {
                        events.Add($"process-name:{processName}: access failed {ex.NativeErrorCode}");
                    }
                }
            }
        }

        foreach (var hWnd in EnumerateCandidateWindows(processNames))
        {
            targetWindow = GetWindowSnapshot(hWnd);
            if (await TryFocusWindowAsync(hWnd, processNames, events, "enum-window"))
                return (true, targetWindow);
        }

        return (false, targetWindow);
    }

    internal static DateTime GetProcessStartTime(Process process)
    {
        try { return process.StartTime; }
        catch { return DateTime.MinValue; }
    }

    private static nint[] EnumerateCandidateWindows(string[] processNames)
    {
        var windows = new List<nint>();
        EnumWindows((hWnd, _) =>
        {
            if (!IsWindowVisible(hWnd) || GetWindowTextLength(hWnd) == 0)
                return true;

            GetWindowThreadProcessId(hWnd, out var pid);
            try
            {
                if (processNames.Contains(GetProcessName(pid), StringComparer.OrdinalIgnoreCase) ||
                    WindowHasDescendantProcessName(hWnd, processNames))
                {
                    windows.Add(hWnd);
                }
            }
            catch
            {
                // Window disappeared or process access was denied.
            }

            return true;
        }, 0);

        return windows.ToArray();
    }

    private static bool WindowHasDescendantProcessName(nint hWnd, string[] processNames)
    {
        if (hWnd == 0 || processNames.Length == 0)
            return false;

        var found = false;
        try
        {
            EnumChildWindows(hWnd, (childHwnd, _) =>
            {
                GetWindowThreadProcessId(childHwnd, out var childPid);
                if (childPid == 0)
                    return true;

                try
                {
                    if (processNames.Contains(GetProcessName(childPid), StringComparer.OrdinalIgnoreCase))
                    {
                        found = true;
                        return false;
                    }
                }
                catch
                {
                }

                return true;
            }, 0);
        }
        catch
        {
        }

        return found;
    }

    private static async Task<bool> TryFocusWindowAsync(
        nint hWnd,
        string[] expectedProcessNames,
        List<string> events,
        string source,
        bool restore = true,
        bool isAppFrame = false)
    {
        if (hWnd == 0)
            return false;

        var before = GetForegroundSnapshot();
        var target = GetWindowSnapshot(hWnd);
        bool HasFocus(WindowSnapshot foreground) => isAppFrame
            ? IsAppFrameInFront(hWnd, foreground.HWnd)
            : IsExpectedForeground(foreground, target, expectedProcessNames);

        if (HasFocus(before))
        {
            events.Add($"{source}: already foreground target={target.Describe()} foreground={before.Describe()}");
            return true;
        }

        // Showing a maximized window this way would shrink it.
        if (restore && IsIconic(hWnd)) ShowWindow(hWnd, SW_RESTORE);

        // Windows lets the process that sent the last input change the foreground window. This input does nothing.
        SendInput(1, new Input[1], Marshal.SizeOf<Input>());
        if (SetForegroundWindow(hWnd))
        {
            // The app's window in the frame can have the focus already, and then only this raises the frame.
            if (isAppFrame) BringWindowToTop(hWnd);
            await Task.Delay(75);
            var direct = GetForegroundSnapshot();
            if (HasFocus(direct))
            {
                events.Add($"{source}: target={target.Describe()} before={before.Describe()} after={direct.Describe()} success=True");
                return true;
            }
        }

        var foregroundWindow = before.HWnd;
        var currentThreadId = GetCurrentThreadId();
        var targetThreadId = GetWindowThreadProcessId(hWnd, out _);
        var foregroundThreadId = foregroundWindow == 0
            ? 0
            : GetWindowThreadProcessId(foregroundWindow, out _);

        var attachedToTarget = targetThreadId != 0 && AttachThreadInput(currentThreadId, targetThreadId, true);
        var attachedToForeground = foregroundThreadId != 0 && foregroundThreadId != targetThreadId &&
                                   AttachThreadInput(currentThreadId, foregroundThreadId, true);

        var setForeground = false;
        var lastError = 0;
        try
        {
            BringWindowToTop(hWnd);
            SetFocus(hWnd);
            setForeground = SetForegroundWindow(hWnd);
            lastError = Marshal.GetLastWin32Error();
        }
        finally
        {
            if (attachedToForeground)
                AttachThreadInput(currentThreadId, foregroundThreadId, false);
            if (attachedToTarget)
                AttachThreadInput(currentThreadId, targetThreadId, false);
        }

        await Task.Delay(75);
        var after = GetForegroundSnapshot();
        var success = HasFocus(after);
        events.Add($"{source}: target={target.Describe()} before={before.Describe()} setForeground={setForeground} lastError={lastError} after={after.Describe()} success={success}");
        return success;
    }

    private static bool IsExpectedForeground(
        WindowSnapshot foreground,
        WindowSnapshot target,
        string[] expectedProcessNames)
    {
        if (foreground.HWnd != 0 && foreground.HWnd == target.HWnd)
            return true;

        return foreground.ProcessName != null &&
               expectedProcessNames.Contains(foreground.ProcessName, StringComparer.OrdinalIgnoreCase);
    }

    private static WindowSnapshot GetForegroundSnapshot()
    {
        return GetWindowSnapshot(GetForegroundWindow());
    }

    /// <summary>
    /// The same as Process.ProcessName, which in .NET Framework lists all processes for each name.
    /// That is slow for the many windows looked at while waiting for one to focus.
    /// </summary>
    internal static string GetProcessName(uint processId)
    {
        const uint queryLimitedInformation = 0x1000;
        var process = OpenProcess(queryLimitedInformation, false, processId);
        if (process != 0)
        {
            try
            {
                var path = new StringBuilder(1024);
                var length = path.Capacity;
                if (QueryFullProcessImageName(process, 0, path, ref length))
                    return Path.GetFileNameWithoutExtension(path.ToString());
            }
            finally
            {
                CloseHandle(process);
            }
        }

        using var other = Process.GetProcessById((int)processId);
        return other.ProcessName;
    }

    private static WindowSnapshot GetWindowSnapshot(nint hWnd)
    {
        if (hWnd == 0)
            return new WindowSnapshot(hWnd, null, null);

        GetWindowThreadProcessId(hWnd, out var pid);
        if (pid == 0)
            return new WindowSnapshot(hWnd, null, null);

        try
        {
            return new WindowSnapshot(hWnd, (int)pid, GetProcessName(pid));
        }
        catch
        {
            return new WindowSnapshot(hWnd, (int)pid, null);
        }
    }

    private static int? TryGetProcessId(Process? process)
    {
        if (process == null)
            return null;

        try { return process.Id; }
        catch { return null; }
    }

    private static string? TryGetProcessName(Process? process)
    {
        if (process == null)
            return null;

        try { return process.ProcessName; }
        catch { return null; }
    }

    private sealed class WindowSnapshot
    {
        public WindowSnapshot(nint hWnd, int? processId, string? processName)
        {
            HWnd = hWnd;
            ProcessId = processId;
            ProcessName = processName;
        }

        public nint HWnd { get; }
        public int? ProcessId { get; }
        public string? ProcessName { get; }

        public string Describe()
        {
            return $"{FormatHwnd(HWnd)} {ProcessName ?? "unknown"}/{ProcessId?.ToString() ?? "unknown"}";
        }
    }

    private static string FormatHwnd(nint hWnd)
    {
        return $"0x{(long)hWnd:X}";
    }
}
