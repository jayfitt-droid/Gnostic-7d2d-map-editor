using System.Globalization;

namespace MapEditor.Core.Localization;

internal static class PluralRules
{
    // CLDR cardinal rules for whole numbers. The sign does not affect the category.
    internal static string Form(CultureInfo culture, int count)
    {
        long n = Math.Abs((long)count);
        long last = n % 10;
        long lastTwo = n % 100;
        // The Portuguese rule here is for Brazil and the neutral Portuguese parent.
        string language = culture.Name.Equals("pt-BR", StringComparison.OrdinalIgnoreCase) ? "pt" :
            culture.IsNeutralCulture || culture.TwoLetterISOLanguageName != "pt" ? culture.TwoLetterISOLanguageName : "";
        return language switch
        {
            "ja" or "ko" or "zh" => "other",
            "fr" or "pt" when n is 0 or 1 => "one",
            "es" or "fr" or "it" or "pt" when n != 0 && n % 1_000_000 == 0 => "many",
            "pl" when n == 1 => "one",
            "pl" when last is >= 2 and <= 4 && lastTwo is not (>= 12 and <= 14) => "few",
            "pl" => "many",
            "ru" when last == 1 && lastTwo != 11 => "one",
            "ru" when last is >= 2 and <= 4 && lastTwo is not (>= 12 and <= 14) => "few",
            "ru" => "many",
            _ => n == 1 ? "one" : "other",
        };
    }
}
