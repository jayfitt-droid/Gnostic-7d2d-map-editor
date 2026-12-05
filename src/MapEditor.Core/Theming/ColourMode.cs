namespace MapEditor.Core.Theming;

/// <summary>The editor's light or dark colours (Settings > Theme). <see cref="System"/> follows Windows.</summary>
public enum ColourMode
{
    System,
    Light,
    Dark,
}

/// <summary>Reads and writes <see cref="ColourMode"/> as the text saved in the settings.</summary>
public static class ColourModeSetting
{
    /// <summary>Gives the mode for saved text. Empty or unknown text gives <see cref="ColourMode.System"/>.</summary>
    public static ColourMode Parse(string? value)
    {
        if (string.Equals(value, nameof(ColourMode.Light), StringComparison.OrdinalIgnoreCase)) return ColourMode.Light;
        if (string.Equals(value, nameof(ColourMode.Dark), StringComparison.OrdinalIgnoreCase)) return ColourMode.Dark;
        return ColourMode.System;
    }

    /// <summary>Gives the text to save for a mode.</summary>
    public static string ToText(ColourMode mode) => mode switch
    {
        ColourMode.Light => nameof(ColourMode.Light),
        ColourMode.Dark => nameof(ColourMode.Dark),
        _ => nameof(ColourMode.System),
    };
}
