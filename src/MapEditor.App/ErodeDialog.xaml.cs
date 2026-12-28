using System.Windows;
using MapEditor.Core.Localization;
using MapEditor.Core.Ops;

namespace MapEditor.App;

public partial class ErodeDialog : Window
{
    public ErodeDialog(ErosionSettings settings, bool isModernTheme)
    {
        DialogAppearance.SetIsModernTheme(this, isModernTheme);
        InitializeComponent();
        Settings = settings;
        StrengthSlider.Value = settings.Strength;
        SeedBox.Text = settings.Seed.ToString();
        WaterBox.IsChecked = settings.Water;
        WeatherBox.IsChecked = settings.Weather;
    }

    internal ErosionSettings Settings { get; private set; }

    private void Erode_Click(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(SeedBox.Text, out int seed))
        {
            ShowError(LocalizedText.Shared.Get("Erode_InvalidSeed"));
            SeedBox.Focus();
            return;
        }
        bool water = WaterBox.IsChecked == true, weather = WeatherBox.IsChecked == true;
        if (!(water || weather))
        {
            ShowError(LocalizedText.Shared.Get("Erode_NoPass"));
            WaterBox.Focus();
            return;
        }
        Settings = new((float)StrengthSlider.Value, seed, water, weather);
        DialogResult = true;
    }

    private void ShowError(string message)
    {
        ValidationText.Text = message;
        ValidationText.Visibility = Visibility.Visible;
    }
}
