namespace LaunchDeck.Tests;

/// <summary>Members of newer .NET versions that only the tests use. The companion has its own list.</summary>
internal static class MissingTestMembers
{
    extension(Directory)
    {
        public static DirectoryInfo CreateTempSubdirectory(string prefix) =>
            Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), prefix + Guid.NewGuid().ToString("N")));
    }
}
