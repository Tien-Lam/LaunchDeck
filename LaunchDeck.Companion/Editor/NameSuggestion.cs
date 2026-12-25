using System;
using System.Diagnostics;
using System.IO;
using LaunchDeck.Shared;

namespace LaunchDeck.Companion.Editor;

/// <summary>Suggests a display name for a launch target.</summary>
internal static class NameSuggestion
{
    /// <summary>
    /// A name for a path that may still be incomplete, or null. Never reads the file, because it is
    /// called on every key press and the path may be on a slow network drive.
    /// </summary>
    public static string? ForTypedPath(LaunchItemType type, string path) => type switch
    {
        LaunchItemType.Exe => FileName(path),
        LaunchItemType.Url => Host(path),
        // Only the Store picker knows an app's display name.
        _ => null
    };

    /// <summary>The description inside an EXE, or its file name.</summary>
    public static string? ForExe(string path)
    {
        try
        {
            if (File.Exists(path) && FileVersionInfo.GetVersionInfo(path).FileDescription?.Trim() is { Length: > 0 } description)
                return description;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }

        return FileName(path);
    }

    private static string? FileName(string path)
    {
        var name = PathText.GetFileNameWithoutExtension(path).Trim();
        return name.Length == 0 ? null : name;
    }

    private static string? Host(string path)
    {
        if (!Uri.TryCreate(path, UriKind.Absolute, out var uri) || uri.Host.Length == 0) return null;
        var host = uri.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? uri.Host[4..] : uri.Host;
        return host.Length == 0 ? null : host;
    }
}
