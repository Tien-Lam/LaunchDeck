using System;

namespace LaunchDeck.Shared;

/// <summary>Describes what an item launches, for the log. Users attach the log to public bug reports.</summary>
public static class LogText
{
    /// <summary>
    /// The file name of an EXE, the scheme and host of a URL, or a Store app's ID. Leaves out folders, which can
    /// contain the user's name, and the rest of a URL, which can contain a password or token.
    /// </summary>
    public static string DescribeTarget(string type, string path)
    {
        if (string.Equals(type, "url", StringComparison.OrdinalIgnoreCase))
            return Uri.TryCreate(path, UriKind.Absolute, out var uri) ? $"{uri.Scheme}://{uri.Host}" : "(not a URL)";

        // Not Path.GetFileName, which rejects some characters on .NET Framework.
        return path.Substring(path.LastIndexOfAny(new[] { '\\', '/' }) + 1);
    }
}
