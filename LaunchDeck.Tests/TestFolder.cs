namespace LaunchDeck.Tests;

internal static class TestFolder
{
    /// <summary>Where the tests were built. AppContext.BaseDirectory is the test host's own folder, because xunit.runner.json turns off the AppDomain.</summary>
    public static string Path { get; } = System.IO.Path.GetDirectoryName(typeof(TestFolder).Assembly.Location)!;
}
