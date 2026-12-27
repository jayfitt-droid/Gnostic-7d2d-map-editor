namespace MapEditor.Core.Generate;

public enum PresetNameRefusal { None, Empty, BuiltIn, AlreadySaved }

public static class PresetRules
{
    /// <summary>
    /// The preset that the World preset box shows for a newly shown world, or null for none. Settings that weren't saved
    /// are made with the game's numbers. For saved ones, the editor doesn't know which preset they came from.
    /// </summary>
    public static GeneratorPreset? ShownFor(GeneratorPreset? madeWith, bool hasSavedSettings) =>
        madeWith ?? (hasSavedSettings ? null : BuiltInPresets.All[0]);

    public static bool CanChange(GeneratorPreset? selected) => selected is { BuiltIn: false };

    public static bool CanChange(TownPreset? selected) => selected is not null;

    public static PresetNameRefusal WorldNameRefusal(string name, IEnumerable<GeneratorPreset> saved)
    {
        name = name.Trim();
        if (BuiltInPresets.IsBuiltIn(name)) return PresetNameRefusal.BuiltIn;
        return SavedNameRefusal(name, saved.Select(p => p.Name));
    }

    public static PresetNameRefusal TownNameRefusal(string name, IEnumerable<TownPreset> saved) =>
        SavedNameRefusal(name.Trim(), saved.Select(p => p.Name));

    private static PresetNameRefusal SavedNameRefusal(string name, IEnumerable<string> savedNames)
    {
        if (name.Length == 0) return PresetNameRefusal.Empty;
        return savedNames.Contains(name, StringComparer.OrdinalIgnoreCase)
            ? PresetNameRefusal.AlreadySaved : PresetNameRefusal.None;
    }
}
