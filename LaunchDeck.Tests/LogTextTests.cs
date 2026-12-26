using LaunchDeck.Shared;

namespace LaunchDeck.Tests;

public class LogTextTests
{
    // Prevents: passwords, tokens and user names ending up in a log that is attached to a public bug report.
    [Theory]
    [InlineData("url", "https://user:secret@example.com/reset?token=abc", "https://example.com")]
    [InlineData("url", "steam://run/12345", "steam://run")]
    [InlineData("url", "not a url", "(not a URL)")]
    [InlineData("exe", @"C:\Users\Someone\Apps\tool.exe", "tool.exe")]
    [InlineData("exe", "calc.exe", "calc.exe")]
    [InlineData("store", @"shell:AppsFolder\Some.App_abc!App", "Some.App_abc!App")]
    public void DescribeTarget_LeavesOutWhatIsPrivate(string type, string path, string expected) =>
        Assert.Equal(expected, LogText.DescribeTarget(type, path));
}
