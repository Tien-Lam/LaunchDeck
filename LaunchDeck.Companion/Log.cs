using System;
using System.IO;

namespace LaunchDeck.Companion;

internal static class Log
{
    private static readonly string LogPath;
    private static readonly object Lock = new();
    private const long MaxSize = 100 * 1024; // 100 KB

    static Log()
    {
        var dir = System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "LaunchDeck");
        Directory.CreateDirectory(dir);
        LogPath = System.IO.Path.Combine(dir, "companion.log");

        // Truncate if too large
        try
        {
            if (File.Exists(LogPath) && new FileInfo(LogPath).Length > MaxSize)
                File.WriteAllText(LogPath, "");
        }
        catch { }
    }

    internal static string Path => LogPath;

    /// <summary>
    /// The error's types and codes, from the outside in. Leaves out the messages, which often contain
    /// file paths and with them the user's name. The user sees the full message where it matters.
    /// </summary>
    internal static string Describe(Exception ex)
    {
        var text = $"{ex.GetType().Name} (0x{ex.HResult:X8})";
        return ex.InnerException == null ? text : $"{text} <- {Describe(ex.InnerException)}";
    }

    internal static void Write(string message)
    {
        lock (Lock)
        {
            var line = $"[{DateTime.Now:HH:mm:ss.fff}] {message}{Environment.NewLine}";
            for (var attempt = 0; attempt < 5; attempt++)
            {
                try
                {
                    File.AppendAllText(LogPath, line);
                    return;
                }
                catch (IOException)
                {
                    // The editor's process or the companion is writing at the same moment.
                    System.Threading.Thread.Sleep(5);
                }
                catch
                {
                    return;
                }
            }
        }
    }
}
