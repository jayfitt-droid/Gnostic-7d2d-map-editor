namespace MapEditor.Core.Generate;

/// <summary>The warning and optional bypass before running roads with unbuilt town sites.</summary>
public sealed record RoadTownQuestion(string Text, string? AnywayLabel)
{
    public static RoadTownQuestion? Build(IReadOnlyList<TownSite> sites, bool hasBuiltTowns, bool buildPlan,
        bool takesDown = false, bool keepsPlanEdits = false)
    {
        int unbuilt = sites.Count(site => !site.Built);
        if (unbuilt == 0) return null;

        string text = unbuilt == 1 ? "1 planned town is not built yet." : $"{unbuilt} planned towns are not built yet.";
        text += " Roads join only built towns.";
        bool clearsPlan = buildPlan || keepsPlanEdits;
        if (buildPlan) text += "\n\nBuilding the towns clears the road plan. Then the editor plans the roads again.";
        else if (keepsPlanEdits)
            text += "\n\nBuilding the towns clears the road plan, with the roads you added or changed. Re-roll then plans all the roads again.";
        if (takesDown)
            text += $"\n\nBuilding the towns {(clearsPlan ? "also " : "")}takes down the highways, wilderness POIs and spawns placed by Generate. "
                + "Undo (Ctrl+Z) puts everything back.";

        string? anywayLabel = hasBuiltTowns ? (buildPlan ? "Build roads anyway" : "Plan roads anyway") : null;
        return new(text, anywayLabel);
    }
}
