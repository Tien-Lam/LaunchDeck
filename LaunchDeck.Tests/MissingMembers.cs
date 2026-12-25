using System.Diagnostics;

namespace LaunchDeck.Tests;

/// <summary>Members of newer .NET versions that only the tests use. The companion has its own list.</summary>
internal static class MissingTestMembers
{
    extension(Directory)
    {
        public static DirectoryInfo CreateTempSubdirectory(string prefix) =>
            Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), prefix + Guid.NewGuid().ToString("N")));
    }

    extension(File)
    {
        public static void Move(string source, string destination, bool overwrite)
        {
            if (overwrite) File.Delete(destination);
            File.Move(source, destination);
        }
    }

    extension(Stopwatch)
    {
        public static TimeSpan GetElapsedTime(long started) =>
            TimeSpan.FromSeconds((Stopwatch.GetTimestamp() - started) / (double)Stopwatch.Frequency);
    }
}
