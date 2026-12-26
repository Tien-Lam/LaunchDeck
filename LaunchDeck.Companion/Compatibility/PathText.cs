using System;
using System.IO;
using System.Linq;

namespace LaunchDeck.Companion;

/// <summary>
/// Parts of a path that the user may still be typing. .NET Framework's own <see cref="Path"/> methods throw
/// on characters such as quotes, which are common in a pasted path.
/// </summary>
internal static class PathText
{
    /// <summary>Removes the quotes that "Copy as path" in File Explorer puts around a path.</summary>
    public static string TrimQuotes(string path) =>
        path.Trim() is ['"', .., '"'] trimmed && trimmed.Count(c => c == '"') == 2 ? trimmed[1..^1] : path;

    public static string GetFileNameWithoutExtension(string path)
    {
        var name = GetFileName(path);
        var dot = name.LastIndexOf('.');
        return dot < 0 ? name : name.Substring(0, dot);
    }

    public static string GetExtension(string path)
    {
        var name = GetFileName(path);
        var dot = name.LastIndexOf('.');
        return dot < 0 || dot == name.Length - 1 ? "" : name.Substring(dot);
    }

    private static string GetFileName(string path) => path.Substring(path.LastIndexOfAny(['\\', '/', ':']) + 1);
}
