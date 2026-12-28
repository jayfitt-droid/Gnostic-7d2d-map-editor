using System.Globalization;
using System.Resources;

namespace MapEditor.Core.Localization;

public sealed class LocalizedText
{
    private readonly ResourceManager _resources;

    internal LocalizedText(ResourceManager resources) => _resources = resources;

    public static LocalizedText Shared { get; } = new(new ResourceManager(
        "MapEditor.Core.Localization.Strings", typeof(LocalizedText).Assembly));

    public CultureInfo Culture { get; private set; } = LanguageOptions.English.Culture;

    /// <summary>The editor sets this before loading XAML. Other callers use English.</summary>
    public void SetLanguage(EditorLanguage language) => Culture = language.Culture;

    internal bool HasTranslation(CultureInfo culture) =>
        _resources.GetResourceSet(culture, createIfNotExists: true, tryParents: false) is not null;

    public string Get(string key) => FindTranslation(key) ?? Read(key, LanguageOptions.English.Culture) ?? key;

    public string Format(string key, params object?[] arguments) =>
        Render(key, FindTranslation(key), arguments);

    public string Plural(string key, int count)
    {
        string englishKey = key + "_" + PluralRules.Form(LanguageOptions.English.Culture, count);
        foreach (var culture in TranslationCultures())
        {
            string form = PluralRules.Form(culture, count);
            string? translation = Read(key + "_" + form, culture);
            if (translation is null && form != "other") translation = Read(key + "_other", culture);
            if (translation is not null) return Render(englishKey, translation, [count], key);
        }
        return Render(englishKey, null, [count], key);
    }

    private string Render(string englishKey, string? translation, object?[] arguments, string? unknownKey = null)
    {
        if (translation is not null)
        {
            try
            {
                return string.Format(CultureInfo.CurrentCulture, translation, arguments);
            }
            catch (FormatException)
            {
                // A broken translation falls back to the English format for this text.
            }
        }

        string? english = Read(englishKey, LanguageOptions.English.Culture);
        return english is null ? unknownKey ?? englishKey : string.Format(CultureInfo.CurrentCulture, english, arguments);
    }

    private string? FindTranslation(string key)
    {
        foreach (var culture in TranslationCultures())
            if (Read(key, culture) is { } text) return text;
        return null;
    }

    private IEnumerable<CultureInfo> TranslationCultures()
    {
        for (var culture = Culture; culture.Name.Length != 0 && culture != LanguageOptions.English.Culture; culture = culture.Parent)
            yield return culture;
    }

    private string? Read(string key, CultureInfo culture)
    {
        // ResourceManager's automatic fallback would stop at an empty translation.
        string? text = _resources.GetResourceSet(culture, createIfNotExists: true, tryParents: false)?.GetString(key);
        // Git can check out a file with Windows line ends, and they would be part of a text with more than one line.
        return string.IsNullOrEmpty(text) ? null : text.Replace("\r\n", "\n");
    }
}
