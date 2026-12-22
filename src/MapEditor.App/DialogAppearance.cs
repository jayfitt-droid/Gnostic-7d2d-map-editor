using System.Windows;

namespace MapEditor.App;

public static class DialogAppearance
{
    public static readonly DependencyProperty IsModernThemeProperty = DependencyProperty.RegisterAttached(
        "IsModernTheme", typeof(bool), typeof(DialogAppearance),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.Inherits));

    public static bool GetIsModernTheme(DependencyObject element) => (bool)element.GetValue(IsModernThemeProperty);

    public static void SetIsModernTheme(DependencyObject element, bool value) => element.SetValue(IsModernThemeProperty, value);
}
