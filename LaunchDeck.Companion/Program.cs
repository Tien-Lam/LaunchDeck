using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using LaunchDeck.Shared;
using Windows.ApplicationModel;
using Windows.ApplicationModel.AppService;
using Windows.Foundation.Collections;

namespace LaunchDeck.Companion;

class Program
{
    private const string MutexName = "Local\\LaunchDeckCompanion";
    private const string ReconnectRequestEventNamePrefix = "Local\\LaunchDeckCompanionReconnectRequest_";
    private const string ReconnectAcknowledgedEventNamePrefix = "Local\\LaunchDeckCompanionReconnectAcknowledged_";
    private const string TakeoverRequestEventName = "Local\\LaunchDeckCompanionTakeoverRequest";
    private const string TakeoverAcknowledgedEventName = "Local\\LaunchDeckCompanionTakeoverAcknowledged";

    private static AppServiceConnection? _connection;
    private static readonly ManualResetEvent ExitEvent = new(false);
    private static readonly AutoResetEvent ReconnectEvent = new(false);
    private static readonly ManualResetEvent ServiceClosedEvent = new(false);
    private static EventWaitHandle? _reconnectAcknowledgedEvent;
    private static EventWaitHandle? _takeoverAcknowledgedEvent;
    private static int _reconnectRequested;
    private static readonly object ExitLock = new();
    private static bool _exiting;

    /// <summary>Without it, a firewall that drops packets would hold up an icon for over a minute.</summary>
    private static readonly TimeSpan FaviconTimeout = TimeSpan.FromSeconds(10);

    static async Task<int> Main(string[] args)
    {
        if (args.Length > 0 && string.Equals(args[0], "--diagnose-launch", StringComparison.OrdinalIgnoreCase))
            return await LaunchDiagnostics.RunLaunchDiagnosticAsync(args);

        if (args.Length > 1 && args[0] == EditorProcess.Argument)
            return EditorManager.Run(args[1]);

        Log.Write($"Companion starting. PFN={Package.Current.Id.FamilyName} ConfigPath={ConfigLoader.GetDefaultConfigPath()}");

        var packageScope = GetPackageScope();
        using var reconnectRequestEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ReconnectRequestEventNamePrefix + packageScope);
        using var reconnectAcknowledgedEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ReconnectAcknowledgedEventNamePrefix + packageScope);
        using var takeoverRequestEvent = new EventWaitHandle(false, EventResetMode.AutoReset, TakeoverRequestEventName);
        using var takeoverAcknowledgedEvent = new EventWaitHandle(false, EventResetMode.AutoReset, TakeoverAcknowledgedEventName);
        _reconnectAcknowledgedEvent = reconnectAcknowledgedEvent;
        _takeoverAcknowledgedEvent = takeoverAcknowledgedEvent;

        // Only one current companion should own the App Service connection.
        // Same-version duplicate launches can ask the owner to reopen the App
        // Service. Different-version owners will not see the version-scoped
        // request; they get a takeover request so updates replace stale binaries
        // instead of reconnecting to them.
        using var mutex = new Mutex(false, MutexName);
        var ownsMutex = TryAcquireMutex(mutex, TimeSpan.Zero);
        if (!ownsMutex)
        {
            // One that is exiting doesn't answer, but releases the mutex.
            var answer = RequestExistingCompanionReconnect(reconnectRequestEvent, reconnectAcknowledgedEvent, mutex);
            if (answer == ReconnectAnswer.Acknowledged)
                return 0;
            ownsMutex = answer == ReconnectAnswer.Exited;
        }

        if (!ownsMutex)
        {
            Log.Write("Existing companion did not acknowledge same-version reconnect; requesting takeover");
            if (RequestExistingCompanionTakeover(takeoverRequestEvent, takeoverAcknowledgedEvent))
                ownsMutex = TryAcquireMutex(mutex, TimeSpan.FromSeconds(5));

            if (!ownsMutex)
            {
                Log.Write("Existing companion did not release mutex after takeover request; terminating stale companion instances");
                TerminateOtherCompanionProcesses();
                ownsMutex = TryAcquireMutex(mutex, TimeSpan.FromSeconds(5));
            }
        }

        if (!ownsMutex)
        {
            Log.Write("Unable to acquire companion mutex after recovery attempt; exiting");
            return 1;
        }

        RegisteredWaitHandle? reconnectRegistration = null;
        RegisteredWaitHandle? takeoverRegistration = null;
        try
        {
            reconnectRegistration = ThreadPool.RegisterWaitForSingleObject(
                reconnectRequestEvent,
                OnReconnectRequested,
                null,
                Timeout.InfiniteTimeSpan,
                executeOnlyOnce: false);

            takeoverRegistration = ThreadPool.RegisterWaitForSingleObject(
                takeoverRequestEvent,
                OnTakeoverRequested,
                null,
                Timeout.InfiniteTimeSpan,
                executeOnlyOnce: false);

            // The editor's process answers for itself if it has unsaved changes.
            ShutdownListener.Start(() => true, OnShutdownRequested);

            return await RunAppServiceLoopAsync();
        }
        finally
        {
            reconnectRegistration?.Unregister(null);
            takeoverRegistration?.Unregister(null);
            _reconnectAcknowledgedEvent = null;
            _takeoverAcknowledgedEvent = null;
            _connection = null;

            try
            {
                if (ownsMutex)
                    mutex.ReleaseMutex();
            }
            catch
            {
            }
        }
    }

    private static string GetPackageScope()
    {
        var id = Package.Current.Id;
        var version = id.Version;
        var versionText = $"{version.Major}.{version.Minor}.{version.Build}.{version.Revision}";
        return $"{SanitizeKernelObjectName(id.FamilyName)}_{versionText}";
    }

    private static string SanitizeKernelObjectName(string value)
    {
        foreach (var invalidChar in new[] { '\\', '/' })
            value = value.Replace(invalidChar, '_');

        return value;
    }

    private static bool TryAcquireMutex(Mutex mutex, TimeSpan timeout)
    {
        try
        {
            return mutex.WaitOne(timeout);
        }
        catch (AbandonedMutexException)
        {
            return true;
        }
    }

    private enum ReconnectAnswer
    {
        None,
        Acknowledged,
        /// <summary>The other companion ended, and this one now owns the mutex.</summary>
        Exited
    }

    private static ReconnectAnswer RequestExistingCompanionReconnect(
        EventWaitHandle requestEvent, EventWaitHandle acknowledgedEvent, Mutex mutex)
    {
        try { acknowledgedEvent.Reset(); }
        catch { }

        Log.Write("Another companion instance is already running; requesting AppService reconnect");
        try
        {
            requestEvent.Set();
            switch (WaitHandle.WaitAny(new WaitHandle[] { acknowledgedEvent, mutex }, TimeSpan.FromSeconds(3)))
            {
                case 0:
                    Log.Write("Existing companion acknowledged reconnect; exiting duplicate launch");
                    return ReconnectAnswer.Acknowledged;
                case 1:
                    // Not left for the next companion, which would reconnect for no reason.
                    requestEvent.Reset();
                    Log.Write("Existing companion exited; replacing it");
                    return ReconnectAnswer.Exited;
            }
        }
        catch (AbandonedMutexException)
        {
            requestEvent.Reset();
            Log.Write("Existing companion ended; replacing it");
            return ReconnectAnswer.Exited;
        }
        catch (Exception ex)
        {
            Log.Write($"Reconnect request failed {ex.GetType().Name}: {ex.Message}");
        }

        // Otherwise this companion would answer its own request later.
        requestEvent.Reset();
        return ReconnectAnswer.None;
    }

    private static bool RequestExistingCompanionTakeover(EventWaitHandle requestEvent, EventWaitHandle acknowledgedEvent)
    {
        try { acknowledgedEvent.Reset(); }
        catch { }

        try
        {
            requestEvent.Set();
            if (acknowledgedEvent.WaitOne(TimeSpan.FromSeconds(3)))
            {
                Log.Write("Existing companion acknowledged takeover request");
                return true;
            }
        }
        catch (Exception ex)
        {
            Log.Write($"Takeover request failed {ex.GetType().Name}: {ex.Message}");
        }

        return false;
    }

    private static async Task<int> RunAppServiceLoopAsync()
    {
        while (true)
        {
            ReconnectEvent.Reset();
            ServiceClosedEvent.Reset();
            Interlocked.Exchange(ref _reconnectRequested, 0);

            using var connection = new AppServiceConnection
            {
                AppServiceName = "com.launchdeck.service",
                PackageFamilyName = Package.Current.Id.FamilyName
            };

            _connection = connection;
            connection.RequestReceived += OnRequestReceived;
            connection.ServiceClosed += OnServiceClosed;

            var status = await connection.OpenAsync();
            Log.Write($"AppService.OpenAsync -> {status}");
            var connected = status == AppServiceConnectionStatus.Success;
            using var widget = connected ? WatchWidgetProcess() : null;

            var signaled = connected
                ? WaitHandle.WaitAny(new WaitHandle[] { ExitEvent, ReconnectEvent, ServiceClosedEvent })
                : 2;

            connection.RequestReceived -= OnRequestReceived;
            connection.ServiceClosed -= OnServiceClosed;
            _connection = null;

            // The user can still be editing after Game Bar has closed the widget.
            if (signaled == 2)
                signaled = WaitHandle.WaitAny(new WaitHandle[] { ExitEvent, ReconnectEvent, EditorProcess.Closed });

            lock (ExitLock)
            {
                // A request that was just acknowledged must be kept, because the one who asked has exited.
                if (signaled == 1 || signaled == 2 && ReconnectEvent.WaitOne(0))
                {
                    Log.Write("Reopening AppService connection after reconnect request");
                    continue;
                }
                _exiting = true;
            }

            return connected ? 0 : 1;
        }
    }

    /// <summary>Windows does not always report ServiceClosed when the widget ends, so also watch its process.</summary>
    private static Process? WatchWidgetProcess()
    {
        Process? widget = null;
        try
        {
            // One that is just closing can still be there.
            var processes = Process.GetProcessesByName("LaunchDeck.Widget");
            widget = processes.OrderByDescending(NativeMethods.GetProcessStartTime).FirstOrDefault();
            foreach (var other in processes)
                if (other != widget) other.Dispose();

            if (widget == null)
            {
                Log.Write("No widget process to watch");
                return null;
            }

            widget.Exited += (_, _) =>
            {
                Log.Write("Widget process ended - exiting once no editor is open");
                ServiceClosedEvent.Set();
            };
            widget.EnableRaisingEvents = true;
            return widget;
        }
        catch (Exception ex)
        {
            Log.Write($"Cannot watch the widget process: {ex.GetType().Name}: {ex.Message}");
            widget?.Dispose();
            return null;
        }
    }

    private static void OnServiceClosed(AppServiceConnection sender, AppServiceClosedEventArgs args)
    {
        if (Interlocked.CompareExchange(ref _reconnectRequested, 0, 0) == 1)
        {
            Log.Write("ServiceClosed during reconnect");
            ReconnectEvent.Set();
            return;
        }

        Log.Write("ServiceClosed - exiting once no editor is open");
        ServiceClosedEvent.Set();
    }

    private static void OnShutdownRequested()
    {
        Log.Write("Windows asked the companion to close; exiting");
        ExitEvent.Set();
    }

    private static void OnReconnectRequested(object? state, bool timedOut)
    {
        if (timedOut)
            return;

        lock (ExitLock)
        {
            // No answer. The other companion takes over as soon as this one has released the mutex.
            if (_exiting)
                return;

            Log.Write("AppService reconnect requested by duplicate companion launch");
            Interlocked.Exchange(ref _reconnectRequested, 1);
            ReconnectEvent.Set();

            try { _reconnectAcknowledgedEvent?.Set(); }
            catch { }
        }
    }

    private static void OnTakeoverRequested(object? state, bool timedOut)
    {
        if (timedOut)
            return;

        Log.Write("Companion takeover requested by another package version; exiting");

        try { _takeoverAcknowledgedEvent?.Set(); }
        catch { }

        ExitEvent.Set();
    }

    private static void TerminateOtherCompanionProcesses()
    {
        var currentProcessId = Environment.ProcessId;
        foreach (var process in Process.GetProcessesByName("LaunchDeck.Companion"))
        {
            using (process)
            {
                // An open editor works without its companion and can have unsaved changes.
                if (process.Id == currentProcessId || EditorProcess.IsEditor(process.Id))
                    continue;

                try
                {
                    Log.Write($"Terminating stale companion pid={process.Id}");
                    process.Kill();
                    process.WaitForExit(2000);
                }
                catch (Exception ex)
                {
                    Log.Write($"Failed to terminate companion pid={process.Id}: {ex.GetType().Name}: {ex.Message}");
                }
            }
        }
    }

    public static async void NotifyConfigUpdated()
    {
        var connection = _connection;
        if (connection == null) return;
        try
        {
            var message = new ValueSet { ["action"] = "config-updated" };
            await connection.SendMessageAsync(message);
        }
        catch { }
    }

    private static async void OnRequestReceived(AppServiceConnection sender, AppServiceRequestReceivedEventArgs args)
    {
        AppServiceDeferral? deferral = null;
        try
        {
            deferral = args.GetDeferral();
            var message = args.Request.Message;
            var action = message["action"] as string;

            ValueSet response;
            switch (action)
            {
                case "launch":
                    response = HandleLaunch(message);
                    break;
                case "extract-icon":
                    response = HandleExtractIcon(message);
                    break;
                case "fetch-favicon":
                    response = await HandleFetchFaviconAsync(message);
                    break;
                case "load-config":
                    response = HandleLoadConfig(message);
                    break;
                case "open-editor":
                    response = HandleOpenEditor(message);
                    break;
                case "load-custom-icon":
                    response = HandleLoadCustomIcon(message);
                    break;
                case "extract-store-icon":
                    response = HandleExtractStoreIcon(message);
                    break;
                case "log":
                    Log.Write(message.ContainsKey("message") ? message["message"] as string ?? "" : "");
                    response = new ValueSet { ["status"] = "ok" };
                    break;
                default:
                    response = new ValueSet { ["status"] = "error", ["error"] = $"Unknown action: {action}" };
                    break;
            }

            await args.Request.SendResponseAsync(response);
        }
        catch (Exception ex)
        {
            Log.Write($"Request failed: {Log.Describe(ex)}");
            try
            {
                await args.Request.SendResponseAsync(new ValueSet { ["status"] = "error", ["error"] = ex.Message });
            }
            catch (Exception sendError)
            {
                // The connection closed in the meantime. Nothing may escape, because that would end the process.
                Log.Write($"No answer sent: {Log.Describe(sendError)}");
            }
        }
        finally
        {
            try { deferral?.Complete(); }
            catch (Exception ex) { Log.Write($"Request not completed: {Log.Describe(ex)}"); }
        }
    }

    private static ValueSet HandleLaunch(ValueSet message)
    {
        var type = message["type"] as string ?? "";
        var path = message["path"] as string ?? "";
        var args = message.ContainsKey("args") ? message["args"] as string : null;
        var focusLaunchedApp = IsTruthy(message, "focusLaunchedApp");
        var launchId = GetString(message, "launchId") ?? Guid.NewGuid().ToString("N");
        var focusDelayMs = GetInt(message, "focusDelayMs", focusLaunchedApp ? 300 : 0);

        Log.Write($"launch[{launchId}]: request type={type} target={LogText.DescribeTarget(type, path)} argsPresent={!string.IsNullOrWhiteSpace(args)} focus={focusLaunchedApp} focusDelayMs={focusDelayMs}");

        var (success, error, process) = LaunchHandler.Launch(type, path, args);

        Log.Write($"launch[{launchId}]: result success={success} error={error ?? ""} pid={TryGetProcessId(process)?.ToString() ?? ""} process={TryGetProcessName(process) ?? ""}");

        if (success && focusLaunchedApp)
        {
            _ = Task.Run(async () =>
            {
                try
                {
                    if (focusDelayMs > 0)
                        await Task.Delay(focusDelayMs);

                    var focus = await NativeMethods.FocusLaunchTargetAsync(process, type, path);
                    Log.Write($"launch[{launchId}]: focus complete success={focus.Success} reason={focus.Reason} attempts={focus.Attempts} elapsedMs={focus.ElapsedMs} foreground={focus.ForegroundProcessName ?? ""}/{focus.ForegroundProcessId?.ToString() ?? ""} window={focus.ForegroundWindow ?? ""}");
                }
                catch (Exception ex)
                {
                    Log.Write($"launch[{launchId}]: focus failed with exception {ex.GetType().Name}: {ex.Message}");
                }
            });
        }

        var response = new ValueSet
        {
            ["status"] = success ? "ok" : "error",
            ["launchId"] = launchId
        };
        if (error != null) response["error"] = error;
        return response;
    }

    private static string? GetString(ValueSet message, string key)
    {
        return message.ContainsKey(key) ? message[key] as string : null;
    }

    private static int GetInt(ValueSet message, string key, int defaultValue)
    {
        if (!message.ContainsKey(key))
            return defaultValue;

        return message[key] switch
        {
            int value => value,
            string value when int.TryParse(value, out var parsed) => parsed,
            _ => defaultValue
        };
    }

    private static int? TryGetProcessId(System.Diagnostics.Process? process)
    {
        if (process == null)
            return null;

        try { return process.Id; }
        catch { return null; }
    }

    private static string? TryGetProcessName(System.Diagnostics.Process? process)
    {
        if (process == null)
            return null;

        try { return process.ProcessName; }
        catch { return null; }
    }

    private static bool IsTruthy(ValueSet message, string key)
    {
        if (!message.ContainsKey(key))
            return false;

        return message[key] switch
        {
            bool value => value,
            string value => bool.TryParse(value, out var parsed) && parsed,
            _ => false
        };
    }

    private static ValueSet HandleExtractIcon(ValueSet message)
    {
        var path = message["path"] as string ?? "";
        var cacheDir = IconExtractor.GetIconCacheDir();
        var (success, iconPath) = IconExtractor.ExtractFromExe(path, cacheDir);

        var response = new ValueSet { ["status"] = success ? "ok" : "error" };
        if (success && iconPath != null && System.IO.File.Exists(iconPath))
            response["iconData"] = Convert.ToBase64String(System.IO.File.ReadAllBytes(iconPath));
        return response;
    }

    private static async Task<ValueSet> HandleFetchFaviconAsync(ValueSet message)
    {
        var url = message["url"] as string ?? "";
        var cacheDir = IconExtractor.GetIconCacheDir();
        using var timeout = new CancellationTokenSource(FaviconTimeout);
        var (success, iconPath) = await IconExtractor.FetchFaviconAsync(url, cacheDir, timeout.Token);

        var response = new ValueSet { ["status"] = success ? "ok" : "error" };
        if (success && iconPath != null && System.IO.File.Exists(iconPath))
            response["iconData"] = Convert.ToBase64String(System.IO.File.ReadAllBytes(iconPath));
        return response;
    }

    private static ValueSet HandleLoadConfig(ValueSet message)
    {
        var requestedPath = message.ContainsKey("configPath") ? message["configPath"] as string : null;
        var configPath = requestedPath ?? ConfigLoader.GetDefaultConfigPath();
        EditorProcess.ListenForSaves(configPath, NotifyConfigUpdated);

        var result = ConfigLoader.Load(configPath);
        Log.Write($"load-config: path={configPath} status={result.Status} items={result.Config?.DefaultPage.Items.Count ?? 0}");

        var response = new ValueSet
        {
            ["status"] = result.Status.ToString().ToLowerInvariant(),
            ["configPath"] = configPath
        };

        if (result.Status == ConfigLoadStatus.Success && result.Config != null)
        {
            var json = System.Text.Json.JsonSerializer.Serialize(result.Config,
                new System.Text.Json.JsonSerializerOptions { WriteIndented = false });
            response["json"] = json;
        }

        if (result.ErrorMessage != null)
            response["error"] = result.ErrorMessage;

        return response;
    }

    private static ValueSet HandleLoadCustomIcon(ValueSet message)
    {
        var path = message["path"] as string ?? "";
        var (success, data) = IconExtractor.LoadCustomIcon(path);

        var response = new ValueSet { ["status"] = success ? "ok" : "error" };
        if (success && data != null)
            response["iconData"] = Convert.ToBase64String(data);
        return response;
    }

    private static ValueSet HandleExtractStoreIcon(ValueSet message)
    {
        var aumid = message["aumid"] as string ?? "";
        var (success, data) = IconExtractor.ExtractStoreAppIcon(aumid);

        var response = new ValueSet { ["status"] = success ? "ok" : "error" };
        if (success && data != null)
            response["iconData"] = Convert.ToBase64String(data);
        return response;
    }

    private static ValueSet HandleOpenEditor(ValueSet message)
    {
        var configPath = message.ContainsKey("configPath")
            ? message["configPath"] as string ?? ConfigLoader.GetDefaultConfigPath()
            : ConfigLoader.GetDefaultConfigPath();

        Log.Write("open-editor");
        EditorProcess.Open(configPath, NotifyConfigUpdated);
        return new ValueSet { ["status"] = "ok" };
    }
}
