using MapEditor.Core.Messages;

namespace MapEditor.Core.Generate;

/// <summary>The warning and optional bypass before running roads with unbuilt town sites.</summary>
public sealed record RoadTownQuestion(MessageBoxContent Content, string? AnywayLabel)
{
    public static RoadTownQuestion? Build(IReadOnlyList<TownSite> sites, bool hasBuiltTowns, bool buildPlan,
        bool takesDown = false, bool keepsPlanEdits = false, int plannedGroups = 0, bool keepAreas = false)
    {
        int unbuilt = sites.Count(site => !site.Built);
        if (unbuilt + plannedGroups == 0) return null;

        string takenDown = $"takes down the highways, wilderness POIs and spawns placed by Generate{(keepAreas ? " outside the Keep areas" : "")}.";
        bool clearsPlan = buildPlan || keepsPlanEdits;
        var details = new List<string>();
        if (buildPlan) details.Add("Then the editor plans the roads again.");
        else if (keepsPlanEdits) details.Add("Re-roll then plans all the roads again.");
        if (takesDown && clearsPlan) details.Add("Building the towns also " + takenDown);
        if (takesDown) details.Add("Undo (Ctrl+Z) puts everything back.");

        var content = new MessageBoxContent("Build the towns first?",
            $"{GenerateSettingsText.TownsAndGroups(unbuilt, plannedGroups, "planned")} {(unbuilt + plannedGroups == 1 ? "isn't" : "aren't")} built yet. "
            + (plannedGroups == 0 ? "Roads join only built towns." : "Roads join only built towns and POI groups."))
        {
            BoxTitle = buildPlan ? "Building the towns clears the road plan."
                : keepsPlanEdits ? "Building the towns clears the road plan, with the roads you added or changed."
                : takesDown ? "Building the towns " + takenDown : "",
            Box = string.Join(" ", details),
        };
        string? anywayLabel = hasBuiltTowns ? (buildPlan ? "Build roads anyway" : "Plan roads anyway") : null;
        return new(content, anywayLabel);
    }
}
