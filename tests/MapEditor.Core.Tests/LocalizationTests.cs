using System.Globalization;
using System.Resources;
using MapEditor.Core.Localization;
using MapEditor.Core.Model;

namespace MapEditor.Core.Tests;

public sealed class LocalizationTests
{
    private static LocalizedText TestText(string? name = null)
    {
        var text = new LocalizedText(new ResourceManager(
            "MapEditor.Core.Tests.Localization.TestStrings", typeof(LocalizationTests).Assembly));
        if (name is not null) text.SetLanguage(Language(name));
        return text;
    }

    private static EditorLanguage Language(string name) => new(CultureInfo.GetCultureInfo(name), name);

    [Theory]
    [InlineData("Greeting", "Regional")]
    [InlineData("ParentOnly", "Parent only")]
    [InlineData("EnglishOnly", "English only")]
    [InlineData("Empty", "Parent empty")]
    [InlineData("Unknown", "Unknown")]
    public void LooksUpEachTextInTheLanguageThenParentThenEnglish(string key, string expected) =>
        Assert.Equal(expected, TestText("fr-CA").Get(key));

    [Fact]
    public void AFormatExceptionInARegionalTranslationGoesDirectlyToEnglish()
    {
        var text = TestText("fr-CA");
        Assert.Equal("English seed", text.Format("Broken", "seed"));
        Assert.Equal("Unknown", text.Format("Unknown", "seed"));
    }

    [Fact]
    public void LineEndsDoNotDependOnTheFile() => Assert.Equal("One\nTwo", TestText().Get("WindowsLineEnd"));

    [Fact]
    public void DefaultLanguageIsEnglishAndFormattingUsesTheWindowsRegion()
    {
        var uiCulture = CultureInfo.CurrentUICulture;
        var region = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("de-DE");
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("it-IT");

            Assert.Equal("English", TestText().Get("Greeting"));
            Assert.Equal("Strength", LocalizedText.Shared.Get("Erode_Strength"));
            var text = TestText("fr-CA");
            Assert.Equal("French 1,5", text.Format("Format", 1.5));
            Assert.Equal("de-DE", CultureInfo.CurrentUICulture.Name);
            Assert.Equal("it-IT", CultureInfo.CurrentCulture.Name);
        }
        finally
        {
            CultureInfo.CurrentUICulture = uiCulture;
            CultureInfo.CurrentCulture = region;
        }
    }

    [Theory]
    [InlineData("en", "other one other other other other other other other other other other")]
    [InlineData("de", "other one other other other other other other other other other other")]
    [InlineData("es", "other one other other other other other other other other other many")]
    [InlineData("fr", "one one other other other other other other other other other many")]
    [InlineData("it", "other one other other other other other other other other other many")]
    [InlineData("pt-BR", "one one other other other other other other other other other many")]
    [InlineData("pl", "many one few many many many many few many many many many")]
    [InlineData("ru", "many one few many many many one few many one many many")]
    [InlineData("tr", "other one other other other other other other other other other other")]
    [InlineData("ja", "other other other other other other other other other other other other")]
    [InlineData("ko", "other other other other other other other other other other other other")]
    [InlineData("zh-Hans", "other other other other other other other other other other other other")]
    [InlineData("zh-Hant", "other other other other other other other other other other other other")]
    [InlineData("qps-Ploc", "other one other other other other other other other other other other")]
    public void WholeNumberPluralCategories(string name, string forms)
    {
        int[] counts = [0, 1, 2, 5, 11, 12, 21, 22, 25, 101, 111, 1_000_000];
        var culture = CultureInfo.GetCultureInfo(name);
        Assert.Equal(forms.Split(' '), counts.Select(count => PluralRules.Form(culture, count)));
    }

    [Theory]
    [InlineData("Results", 1_000_000, "Regional many 1000000")]
    [InlineData("Results", 1, "French other 1")]
    [InlineData("Missing", 0, "English other 0")]
    [InlineData("Missing", 1, "English one 1")]
    [InlineData("BrokenPlural", 0, "English other 0")]
    [InlineData("Unknown", 2, "Unknown")]
    public void MissingPluralUsesTranslatedOtherThenTheEnglishCategory(string key, int count, string expected) =>
        Assert.Equal(expected, TestText("fr-CA").Plural(key, count));

    [Theory]
    [InlineData("System", "de-AT", "de")]
    [InlineData("System", "de-DE", "de-DE")]
    [InlineData("System", "zh-CN", "zh-Hans")]
    [InlineData("System", "zh-HK", "zh-Hant")]
    [InlineData("System", "fr-FR", "en")]
    [InlineData("System", "", "en")]
    [InlineData("System", "qps-Ploc", "qps-Ploc")]
    [InlineData("QPS-PLOC", "de-DE", "qps-Ploc")]
    [InlineData("en", "de-DE", "en")]
    [InlineData("fr-FR", "de-DE", "de-DE")]
    [InlineData("future-language", "zh-CN", "zh-Hans")]
    [InlineData(null, "de-AT", "de")]
    public void ResolvesTheSavedChoiceAgainstAvailableLanguages(string? setting, string windowsName, string expected)
    {
        EditorLanguage[] available = [LanguageOptions.English, Language("de"), Language("de-DE"),
            Language("zh-Hans"), Language("zh-Hant"), Language("qps-Ploc")];
        var result = LanguageOptions.Resolve(setting, CultureInfo.GetCultureInfo(windowsName), available);
        Assert.Equal(expected, result.Culture.Name, ignoreCase: true);
    }

    [Fact]
    public void AbsentKnownLanguageActsAsSystem()
    {
        EditorLanguage[] available = [LanguageOptions.English, Language("de")];
        Assert.Equal("de", LanguageOptions.Resolve("qps-Ploc", CultureInfo.GetCultureInfo("de-AT"), available).Culture.Name);
    }

    [Fact]
    public void FormatsBothSpawnTextsFromTheSamePoint()
    {
        var point = new SpawnPoint { X = 6.6f, Y = 43, Z = -10.7f, RotationY = 91.4f };
        Assert.Equal(("Spawn at 7 E, -11 N, y 43\nFacing 91\u00b0 (Q and E turn it)", "Spawn at 7 E, -11 N, y 43, facing 91\u00b0"),
            SpawnSelectionText.For(point));
        Assert.Equal(("", null), SpawnSelectionText.For(null));
    }
}
