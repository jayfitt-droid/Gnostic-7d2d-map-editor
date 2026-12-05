using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;

namespace MapEditor.App;

/// <summary>
/// Picks the start screen art's opacity from the window background brush: stronger on a dark background,
/// fainter on a light one, where the same opacity looks washed out.
/// </summary>
public sealed class BackdropOpacityConverter : IValueConverter
{
    public const double DarkOpacity = 0.14;
    public const double LightOpacity = 0.08;

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is not SolidColorBrush { Color: var c }) return DarkOpacity;
        double luminance = (0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B) / 255;
        return luminance < 0.5 ? DarkOpacity : LightOpacity;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
