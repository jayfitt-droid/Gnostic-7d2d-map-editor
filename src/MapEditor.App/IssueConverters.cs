using System.Globalization;
using System.Windows.Data;
using MapEditor.Core.Validate;

namespace MapEditor.App;

/// <summary>The favourite star glyph for a prefab name and the set of favourites.</summary>
public sealed class FavouriteStarConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
        bool on = values is [string name, IReadOnlySet<string> set, ..] && set.Contains(name);
        return on ? "★" : "☆";
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>A one-character mark for an issue's severity.</summary>
public sealed class SeverityGlyphConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value switch
    {
        IssueSeverity.Error => "✖",
        IssueSeverity.Warning => "⚠",
        _ => "ℹ",
    };

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
