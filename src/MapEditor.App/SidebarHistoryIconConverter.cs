using System.Globalization;
using System.Windows.Data;

namespace MapEditor.App;

public sealed class SidebarHistoryIconConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value switch
    {
        "Edit" => Icons.Brush,
        "Undo" => Icons.Undo,
        "Redo" => Icons.Redo,
        _ => Icons.ActivityHistory,
    };

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
