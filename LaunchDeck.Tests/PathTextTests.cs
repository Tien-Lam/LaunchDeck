using LaunchDeck.Companion;
using LaunchDeck.Companion.Editor;
using LaunchDeck.Shared;

namespace LaunchDeck.Tests;

public class PathTextTests
{
    [Theory]
    [InlineData(@"C:\Games\Doom.exe", "Doom", ".exe")]
    [InlineData("C:/Games/a.b.exe", "a.b", ".exe")]
    [InlineData("notepad", "notepad", "")]
    [InlineData(@"C:\Games\", "", "")]
    [InlineData("\"C:\\Games\\Doom.exe\"", "Doom", ".exe\"")]
    public void Parts_AreFoundAlsoInPathsThatAreNotValid(string path, string name, string extension)
    {
        Assert.Equal(name, PathText.GetFileNameWithoutExtension(path));
        Assert.Equal(extension, PathText.GetExtension(path));
    }

    // Prevents: .NET Framework's Path throws on quotes, which would end the editor while a path is typed or pasted.
    [Fact]
    public void APastedPathInQuotes_StillGetsAName() =>
        Assert.Equal("Doom", NameSuggestion.ForTypedPath(LaunchItemType.Exe, "\"C:\\Games\\Doom.exe\""));

    // Prevents: a path from "Copy as path" in File Explorer that can't be launched.
    [Theory]
    [InlineData("\"C:\\Games\\Doom.exe\"", "C:\\Games\\Doom.exe")]
    [InlineData(" \"a.exe\" ", "a.exe")]
    [InlineData("\"a.exe", "\"a.exe")]
    [InlineData("\"", "\"")]
    [InlineData("\"a.exe\" -x \"b\"", "\"a.exe\" -x \"b\"")]
    [InlineData("C:\\a b.exe ", "C:\\a b.exe ")]
    public void QuotesAroundAPath_AreRemoved(string path, string expected) =>
        Assert.Equal(expected, PathText.TrimQuotes(path));
}
