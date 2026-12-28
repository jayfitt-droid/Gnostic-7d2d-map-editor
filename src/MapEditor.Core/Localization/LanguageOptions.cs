using System.Globalization;

namespace MapEditor.Core.Localization;

public sealed record EditorLanguage(CultureInfo Culture, string Name);

public static class LanguageOptions
{
    public const string System = "System";
    public static EditorLanguage English { get; } = new(CultureInfo.GetCultureInfo("en"), "English");

    private static readonly EditorLanguage[] Known =
        [English, new(CultureInfo.GetCultureInfo("qps-Ploc"), "Test language")];

    public static IReadOnlyList<EditorLanguage> Available => Installed.Value;

    private static readonly Lazy<IReadOnlyList<EditorLanguage>> Installed = new(() => Known
        .Where(language => language == English || LocalizedText.Shared.HasTranslation(language.Culture)).ToArray());

    public static EditorLanguage? Find(string? name, IReadOnlyList<EditorLanguage> available) =>
        available.FirstOrDefault(language => string.Equals(language.Culture.Name, name, StringComparison.OrdinalIgnoreCase));

    public static EditorLanguage Resolve(string? setting, CultureInfo windowsCulture, IReadOnlyList<EditorLanguage> available)
    {
        if (Find(setting, available) is { } chosen) return chosen;

        for (var culture = windowsCulture; culture.Name.Length != 0; culture = culture.Parent)
            if (Find(culture.Name, available) is { } systemLanguage) return systemLanguage;

        return English;
    }
}
