using System;
using System.Diagnostics;
using System.IO;
using LaunchDeck.Shared;

namespace LaunchDeck.Companion.Editor;

/// <summary>Suggests a display name for a launch target.</summary>
internal static class NameSuggestion
{
    /// <summary>Null when there is nothing sensible to suggest. Reads the file for an EXE, so it may be slow.</summary>
    public static string? For(LaunchItemType type, string path) => type switch
    {
        LaunchItemType.Exe => ForExe(path),
        LaunchItemType.Url => ForUrl(path),
        // Only the Store picker knows an app's display name.
        _ => null
    };

    private static string? ForExe(string path)
    {
        try
        {
            if (File.Exists(path) && FileVersionInfo.GetVersionInfo(path).FileDescription?.Trim() is { Length: > 0 } description)
                return description;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }

        var name = Path.GetFileNameWithoutExtension(path).Trim();
        return name.Length == 0 ? null : name;
    }

    private static string? ForUrl(string path)
    {
        if (!Uri.TryCreate(path, UriKind.Absolute, out var uri) || uri.Host.Length == 0) return null;
        return uri.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? uri.Host[4..] : uri.Host;
    }
}
