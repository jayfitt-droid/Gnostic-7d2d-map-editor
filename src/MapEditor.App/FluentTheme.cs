using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using MapEditor.Core.Theming;
using Microsoft.Win32;

namespace MapEditor.App;

internal static class FluentTheme
{
    private const string AssemblyName = "PresentationFramework.Fluent";

    /// <summary>Finds the editor's Fluent resources under any Modern overrides.</summary>
    public static ResourceDictionary? Current => Application.Current.Resources.MergedDictionaries
        .FirstOrDefault(d => d.Source?.OriginalString.Contains(AssemblyName, StringComparison.Ordinal) == true);

    /// <summary>Fluent's file name can stay the same in System mode, but its text colour changes.</summary>
    public static bool IsDark(ResourceDictionary resources) =>
        resources["TextFillColorPrimaryBrush"] is SolidColorBrush { Color.R: > 128 };

    /// <summary>Loads Fluent for a fixed mode, or its Windows high contrast resources for null.</summary>
    public static ResourceDictionary Load(ColourMode? mode)
    {
        string theme = mode switch
        {
            ColourMode.Light => "Light",
            ColourMode.Dark => "Dark",
            null => "HC",
            _ => throw new ArgumentOutOfRangeException(nameof(mode)),
        };
        return new ResourceDictionary
        {
            Source = new Uri($"pack://application:,,,/{AssemblyName};component/Themes/Fluent.{theme}.xaml"),
        };
    }

    /// <summary>Refreshes the editor's colours after WPF has applied a Windows theme change.</summary>
    public static void WatchSystemChanges(Window window, Action refresh)
    {
        // Windows tells WPF about the change at about the same time, so let Fluent swap its colours first.
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            refresh();
        };
        bool closed = false;
        void OnPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
        {
            if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.Color
                or UserPreferenceCategory.VisualStyle or UserPreferenceCategory.Accessibility)
                window.Dispatcher.BeginInvoke(() =>
                {
                    if (closed) return;
                    timer.Stop();
                    timer.Start();
                });
        }

        SystemEvents.UserPreferenceChanged += OnPreferenceChanged;
        window.Closed += (_, _) =>
        {
            closed = true;
            SystemEvents.UserPreferenceChanged -= OnPreferenceChanged;
            timer.Stop();
        };
    }
}
