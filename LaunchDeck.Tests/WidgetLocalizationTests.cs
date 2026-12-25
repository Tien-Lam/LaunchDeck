using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace LaunchDeck.Tests;

/// <summary>The widget's .resw files, which UWP reads at run time without any build-time check.</summary>
public class WidgetLocalizationTests
{
    private static Dictionary<string, string> Read(string language) =>
        XDocument.Load(Path.Combine(AppContext.BaseDirectory, "WidgetStrings", language, "Resources.resw"))
            .Root!.Elements("data")
            .ToDictionary(e => (string)e.Attribute("name")!, e => (string)e.Element("value")!);

    // Prevents: a language showing English, a blank or a raw key because a string was not added to it, or Format
    // throwing or dropping a value because a placeholder differs.
    [Theory]
    [InlineData("de")]
    [InlineData("es")]
    [InlineData("fr")]
    [InlineData("ja")]
    [InlineData("pt-BR")]
    [InlineData("ru")]
    [InlineData("uk")]
    [InlineData("zh-Hans")]
    [InlineData("zh-Hant")]
    public void EveryLanguage_HasEveryStringWithTheSamePlaceholders(string language)
    {
        var english = Read("en-US");
        var translated = Read(language);

        Assert.Equal(english.Keys.Order(), translated.Keys.Order());
        foreach (var (key, text) in english)
        {
            Assert.False(string.IsNullOrWhiteSpace(translated[key]), $"{language}: {key} is empty.");
            Assert.True(Placeholders(text).SequenceEqual(Placeholders(translated[key])), $"{language}: {key} has other placeholders.");
        }

        static IEnumerable<string> Placeholders(string text) =>
            Regex.Matches(text, @"\{\d\}").Cast<Match>().Select(m => m.Value).Distinct().Order();
    }

    // Prevents: a language folder that is added without being checked above.
    [Fact]
    public void EveryLanguageFolder_IsTested()
    {
        var folders = Directory.GetDirectories(Path.Combine(AppContext.BaseDirectory, "WidgetStrings")).Select(Path.GetFileName);

        Assert.Equal(new[] { "de", "en-US", "es", "fr", "ja", "pt-BR", "ru", "uk", "zh-Hans", "zh-Hant" }, folders.Order(StringComparer.Ordinal));
    }

    // Prevents: the widget showing a raw key such as "EmptyPageTitle" because the code and the resources disagree.
    [Fact]
    public void EveryKeyUsedByTheWidget_Exists()
    {
        var used = Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "WidgetSource"), "*.cs")
            .SelectMany(f => Regex.Matches(File.ReadAllText(f), @"Localization\.(?:Get|Format)\(""(\w+)""").Cast<Match>())
            .Select(m => m.Groups[1].Value).Distinct().ToList();

        Assert.NotEmpty(used);
        Assert.Empty(used.Except(Read("en-US").Keys));
    }
}
