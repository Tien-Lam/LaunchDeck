using System;
using System.Threading.Tasks;
using LaunchDeck.Shared;
using Windows.ApplicationModel.AppService;
using Windows.Foundation.Collections;

namespace LaunchDeck.Widget.Services;

public static class CompanionClient
{
    public static event Action? ConfigUpdated;
    public static event Action? CompanionConnected;

    public static void RaiseCompanionConnected() => CompanionConnected?.Invoke();

    public static async void RemoteLog(string message)
    {
        try
        {
            var connection = App.CompanionConnection;
            if (connection == null) return;
            await connection.SendMessageAsync(new ValueSet { ["action"] = "log", ["message"] = message });
        }
        catch { }
    }

    /// <summary>
    /// Sends a request and returns the answer, or null when there was none. Never throws, because the connection
    /// can close at any moment and most callers are event handlers, where an exception would end the widget.
    /// </summary>
    private static async Task<ValueSet?> SendAsync(ValueSet request)
    {
        try
        {
            var connection = App.CompanionConnection;
            if (connection == null) return null;

            var response = await connection.SendMessageAsync(request);
            if (response.Status == AppServiceResponseStatus.Success && response.Message != null)
                return response.Message;

            RemoteLog($"widget: {request["action"]} AppService error {response.Status}");
        }
        catch (Exception ex)
        {
            RemoteLog($"widget: {request["action"]} failed {ex.GetType().Name}");
        }
        return null;
    }

    private static string? GetString(ValueSet message, string key) =>
        message.TryGetValue(key, out var value) ? value as string : null;

    private static bool IsOk(ValueSet? response) => response != null && GetString(response, "status") == "ok";

    public static async Task<(ConfigLoadStatus Status, LaunchDeckConfig? Config, string? ConfigPath, string? Error)> LoadConfigAsync()
    {
        if (App.CompanionConnection == null)
            return (ConfigLoadStatus.LoadError, null, null, Localization.Get("ErrorCompanionNotConnected"));

        var response = await SendAsync(new ValueSet
        {
            ["action"] = "load-config",
            ["configPath"] = ConfigLoader.GetDefaultConfigPath()
        });
        if (response == null)
            return (ConfigLoadStatus.LoadError, null, null, Localization.Get("ErrorCompanionNoResponse"));

        var responsePath = GetString(response, "configPath");
        var error = GetString(response, "error");
        switch (GetString(response, "status"))
        {
            case "success":
                try
                {
                    var config = ConfigLoader.ParseJson(GetString(response, "json") ?? "");
                    return (ConfigLoadStatus.Success, config, responsePath, null);
                }
                catch (Exception ex)
                {
                    RemoteLog($"widget: PARSE FAILED — {ex.GetType().Name}");
                    return (ConfigLoadStatus.ParseError, null, responsePath, ex.Message);
                }
            case "filenotfound":
                return (ConfigLoadStatus.FileNotFound, null, responsePath, null);
            case "parseerror":
                return (ConfigLoadStatus.ParseError, null, responsePath, error);
            default:
                // The file could not be opened. That says nothing about what is in it.
                return (ConfigLoadStatus.LoadError, null, responsePath, error ?? Localization.Get("ErrorCompanionNoResponse"));
        }
    }

    /// <returns>Whether the item was launched, and otherwise the reason, if the companion gave one.</returns>
    public static async Task<(bool Success, string? Error)> LaunchAsync(
        string type,
        string path,
        string? args = null,
        bool focusLaunchedApp = false,
        string? launchId = null,
        int focusDelayMs = 0)
    {
        if (App.CompanionConnection == null)
            return (false, Localization.Get("ErrorCompanionNotConnected"));

        launchId ??= Guid.NewGuid().ToString("N");
        var request = new ValueSet
        {
            ["action"] = "launch",
            ["type"] = type,
            ["path"] = path,
            ["focusLaunchedApp"] = focusLaunchedApp ? "true" : "false",
            ["launchId"] = launchId,
            ["focusDelayMs"] = focusDelayMs.ToString()
        };
        if (args != null) request["args"] = args;

        var response = await SendAsync(request);
        if (response == null)
            return (false, Localization.Get("ErrorCompanionNoResponse"));

        return IsOk(response) ? (true, null) : (false, GetString(response, "error"));
    }

    public static Task<byte[]?> ExtractIconAsync(string exePath) => RequestIconAsync("extract-icon", "path", exePath);

    public static Task<byte[]?> FetchFaviconAsync(string url) => RequestIconAsync("fetch-favicon", "url", url);

    public static Task<byte[]?> LoadCustomIconAsync(string iconPath) => RequestIconAsync("load-custom-icon", "path", iconPath);

    public static Task<byte[]?> ExtractStoreIconAsync(string aumid) => RequestIconAsync("extract-store-icon", "aumid", aumid);

    private static async Task<byte[]?> RequestIconAsync(string action, string key, string value)
    {
        var response = await SendAsync(new ValueSet { ["action"] = action, [key] = value });
        return IsOk(response) && GetString(response!, "iconData") is { } data ? Convert.FromBase64String(data) : null;
    }

    public static async Task<bool> OpenEditorAsync() => IsOk(await SendAsync(new ValueSet
    {
        ["action"] = "open-editor",
        ["configPath"] = ConfigLoader.GetDefaultConfigPath()
    }));

    public static async void OnCompanionMessage(AppServiceConnection sender, AppServiceRequestReceivedEventArgs args)
    {
        try
        {
            var deferral = args.GetDeferral();
            try
            {
                if (GetString(args.Request.Message, "action") == "config-updated")
                    ConfigUpdated?.Invoke();
                await args.Request.SendResponseAsync(new ValueSet());
            }
            finally
            {
                deferral.Complete();
            }
        }
        catch (Exception ex)
        {
            // The connection closed before the answer was sent. The widget has already been told to reload.
            RemoteLog($"widget: message not answered {ex.GetType().Name}");
        }
    }
}
