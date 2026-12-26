using System.Collections;
using System.Globalization;
using System.Resources;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using LaunchDeck.Companion.Localization;
using Xunit;

namespace LaunchDeck.Tests;

public class LocalizationTests
{
    [Fact]
    public void Strings_Get_ReturnsNeutralString()
    {
        using var culture = new CultureScope("en-US");

        Assert.Equal("Save and Refresh", Strings.Get("SaveAndRefresh"));
    }

    [Fact]
    public void Strings_Get_ReturnsLocalizedString()
    {
        using var culture = new CultureScope("es-ES");

        Assert.Equal("Guardar y actualizar", Strings.Get("SaveAndRefresh"));
    }

    [Fact]
    public void Strings_Get_ReturnsTraditionalChineseForRegionCulture()
    {
        using var culture = new CultureScope("zh-TW");

        Assert.Equal("儲存並重新整理", Strings.Get("SaveAndRefresh"));
    }

    [Theory]
    [InlineData("pt-BR", "Salvar e atualizar")]
    [InlineData("ru-RU", "Сохранить и обновить")]
    [InlineData("uk-UA", "Зберегти й оновити")]
    public void Strings_Get_ReturnsAudienceCountryLocalizations(string cultureName, string expected)
    {
        using var culture = new CultureScope(cultureName);

        Assert.Equal(expected, Strings.Get("SaveAndRefresh"));
    }

    [Fact]
    public void Strings_Format_UsesLocalizedTemplate()
    {
        using var culture = new CultureScope("de-DE");

        Assert.Equal("3 Elemente", Strings.Format("ItemCountMany", 3));
    }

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
    public void EveryLanguage_TranslatesEveryStringWithTheSamePlaceholders(string cultureName)
    {
        var neutral = Read(CultureInfo.InvariantCulture);
        var translated = Read(CultureInfo.GetCultureInfo(cultureName));

        Assert.Equal(neutral.Keys.Order(), translated.Keys.Order());
        foreach (var (key, text) in neutral)
            Assert.True(Placeholders(text).SequenceEqual(Placeholders(translated[key])), $"{cultureName}: {key}");

        static Dictionary<string, string> Read(CultureInfo culture) =>
            new ResourceManager("LaunchDeck.Companion.Resources.Strings", typeof(Strings).Assembly)
                .GetResourceSet(culture, createIfNotExists: true, tryParents: false)!
                .Cast<DictionaryEntry>()
                .ToDictionary(e => (string)e.Key, e => (string)e.Value!);

        static IEnumerable<string> Placeholders(string text) =>
            Regex.Matches(text, @"\{\d\}").Cast<Match>().Select(m => m.Value).Distinct().Order();
    }

    [Fact]
    public void EveryStringTheXamlNames_Exists()
    {
        var keys = Directory.GetFiles(EditorFolder(), "*.xaml")
            .SelectMany(file => Regex.Matches(File.ReadAllText(file), @"\{localization:Loc (\w+)").Cast<Match>().Select(m => m.Groups[1].Value))
            .Distinct().ToList();

        Assert.True(keys.Count > 40, $"Only {keys.Count} keys found.");
        // A missing string is shown as its key.
        var manager = new ResourceManager("LaunchDeck.Companion.Resources.Strings", typeof(Strings).Assembly);
        Assert.All(keys, key => Assert.NotNull(manager.GetString(key, CultureInfo.InvariantCulture)));

        static string EditorFolder([CallerFilePath] string thisFile = "") =>
            Path.Combine(Path.GetDirectoryName(thisFile)!, "..", "LaunchDeck.Companion", "Editor");
    }

    [Theory]
    [InlineData("en-US", "Ctrl+Left", "Ctrl+←")]
    [InlineData("de-DE", "Ctrl+Z", "Strg+Z")]
    [InlineData("fr-FR", "Delete", "Suppr")]
    [InlineData("fr-FR", "Escape", "Échap")]
    [InlineData("ja-JP", "F2", "F2")]
    public void Shortcuts_AreNamedAsOnTheKeyboard(string cultureName, string keys, string expected)
    {
        using var culture = new CultureScope(cultureName);

        Assert.Equal(expected, new ShortcutExtension(keys).ProvideValue(null!));
        Assert.Equal($"{Strings.Get("Undo")} ({expected})", new LocExtension("Undo") { Shortcut = keys }.ProvideValue(null!));
    }

    private sealed class CultureScope : IDisposable
    {
        private readonly CultureInfo _originalCulture = CultureInfo.CurrentCulture;
        private readonly CultureInfo _originalUiCulture = CultureInfo.CurrentUICulture;

        public CultureScope(string name)
        {
            var culture = CultureInfo.GetCultureInfo(name);
            CultureInfo.CurrentCulture = culture;
            CultureInfo.CurrentUICulture = culture;
        }

        public void Dispose()
        {
            CultureInfo.CurrentCulture = _originalCulture;
            CultureInfo.CurrentUICulture = _originalUiCulture;
        }
    }
}
