using System;
using System.Diagnostics;
using System.IO;

namespace LaunchDeck.Companion;

public static class LaunchHandler
{
    private const string StoreAppsFolderPrefix = @"shell:AppsFolder\";

    public static ProcessStartInfo BuildProcessStartInfo(string type, string path, string? args)
    {
        return type.ToLowerInvariant() switch
        {
            "exe" => new ProcessStartInfo
            {
                FileName = path,
                Arguments = args ?? "",
                WorkingDirectory = GetFolder(path),
                UseShellExecute = true
            },
            "url" or "store" => new ProcessStartInfo
            {
                FileName = path,
                UseShellExecute = true
            },
            _ => throw new ArgumentException($"Unknown launch type: {type}", nameof(type))
        };
    }

    /// <summary>
    /// The program's own folder, as when it is started from File Explorer. Some programs only find their files there.
    /// Empty, which keeps this process's folder, for a command that Windows looks up, such as "calc.exe".
    /// </summary>
    private static string GetFolder(string path)
    {
        // Checked first, because .NET Framework's Path methods throw for some characters.
        if (!File.Exists(path) || !Path.IsPathRooted(path)) return "";
        return Path.GetDirectoryName(path) ?? "";
    }

    public static (bool Success, string? Error, Process? Process) Launch(string type, string path, string? args)
    {
        try
        {
            if (string.Equals(type, "store", StringComparison.OrdinalIgnoreCase) &&
                TryExtractStoreAumid(path, out var aumid))
            {
                return StoreAppActivator.Activate(aumid);
            }

            var startInfo = BuildProcessStartInfo(type, path, args);
            var process = Process.Start(startInfo);
            return (true, null, process);
        }
        catch (Exception ex)
        {
            return (false, ex.Message, null);
        }
    }

    internal static bool TryExtractStoreAumid(string path, out string aumid)
    {
        if (path.StartsWith(StoreAppsFolderPrefix, StringComparison.OrdinalIgnoreCase))
        {
            aumid = path.Substring(StoreAppsFolderPrefix.Length);
            return !string.IsNullOrWhiteSpace(aumid);
        }

        if (path.Contains('!') && !path.Contains('\\') && !path.Contains('/'))
        {
            aumid = path;
            return !string.IsNullOrWhiteSpace(aumid);
        }

        aumid = "";
        return false;
    }
}
