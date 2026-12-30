using MapEditor.Core.GameData;
using MapEditor.Core.Messages;

namespace MapEditor.Core.Generate;

/// <summary>
/// What new terrain would clear. AreaSites is null for a whole-map run. HasGroups is for placed groups that stay.
/// </summary>
public sealed record TerrainRunQuestionInput(string World, int BuiltTowns, bool PlannedToClear,
    IReadOnlyList<TownSite>? AreaSites, bool HasFeatures, bool HasRoads, bool HasWild, bool SpawnsLater, bool HasOther, bool HasGroups = false)
{
    /// <summary>True for Build World in Land mode, false for the Terrain stage.</summary>
    public bool BuildsWorld { get; init; }

    /// <summary>POI groups of the town sites stage the run takes down.</summary>
    public int BuiltGroups { get; init; }

    /// <summary>Planned POI groups the run clears.</summary>
    public int PlannedGroups { get; init; }

    /// <summary>A tunnel of the project is in the region.</summary>
    public bool HasTunnels { get; init; }

    /// <summary>The project has Keep areas. What stays because of them isn't in the other values.</summary>
    public bool HasKeepAreas { get; init; }
}

/// <summary>Wording for the confirmation before replacing terrain.</summary>
public static class TerrainRunQuestion
{
    /// <summary>Returns the confirmation, or null if there is nothing to clear.</summary>
    public static MessageBoxContent? Build(TerrainRunQuestionInput input)
    {
        bool wholeMap = input.AreaSites is null;
        List<string> cleared = input.AreaSites is { } sites
            ? AreaTownsLater(sites, input.BuiltGroups, input.PlannedGroups)
            : input.BuiltTowns + input.BuiltGroups > 0
                ? [$"{GenerateSettingsText.TownsAndGroups(input.BuiltTowns, input.BuiltGroups, "built")} will be taken down and the town plan cleared"]
            : input.PlannedToClear ? [input.PlannedGroups > 0 ? "All planned towns and POI groups will be cleared" : "All planned towns will be cleared"]
            : input.PlannedGroups > 0 ? ["All planned POI groups will be cleared"] : [];
        string outside = input.HasKeepAreas ? " outside the Keep areas" : "";
        if (input.HasFeatures) cleared.Add($"Lakes, rivers, canyons and craters{outside} will be taken out (ones placed by hand come back on the next Features run)");
        if (input.HasRoads) cleared.Add($"Every highway{outside} will be taken out");
        if (input.HasWild) cleared.Add($"Every wilderness POI and gravel road{outside} will be taken out (ones placed by hand come back on the next Wilderness run)");
        if (!wholeMap && input.SpawnsLater) cleared.Add($"Every spawn point from the Spawn points stage, on the whole map{outside}, will be taken down");
        if (input.HasOther || input.HasTunnels)
            cleared.Add(input.HasGroups
                ? $"Loose POIs, street tiles, bridges, {(input.HasTunnels ? "tunnels, " : "")}roads and spawn points{outside} will be taken down"
                : $"Every {(cleared.Count > 0 ? "other " : "")}POI, street tile, bridge, {(input.HasTunnels ? "tunnel, " : "")}road and spawn point{outside} will be taken down");
        if (cleared.Count == 0) return null;

        return new(input.BuildsWorld ? "Build the world?" : "Generate terrain?",
            wholeMap ? "This replaces the ground in " : "This replaces the ground in a part of ", input.World, ".")
        {
            BoxTitle = input.HasGroups ? "New ground clears other work." : input.HasKeepAreas ? "New ground clears everything built outside the Keep areas." : "New ground clears everything built on it.",
            Box = (wholeMap ? "" : "In or near the area:\n") + string.Join("\n", cleared.Select(line => $"• {line}.")),
            Body = string.Join(" ", new[]
            {
                input.HasGroups ? $"{(input.BuiltGroups > 0 ? "Other placed" : "Placed")} groups and prefabs on them will stay." : "",
                input.HasKeepAreas ? GenerateSettingsText.KeepAreasStay : "",
            }.Where(text => text.Length > 0)),
        };
    }

    /// <summary>
    /// What an area terrain run does to the town sites in the area and its blend band
    /// (<see cref="TownSiteStage.UnderNewGround"/>), for the question before it (#321).
    /// </summary>
    private static List<string> AreaTownsLater(IReadOnlyList<TownSite> sites, int builtGroups, int plannedGroups)
    {
        var built = sites.Where(s => s.Built).ToList();
        var planned = sites.Where(s => !s.Built).ToList();
        var parts = new List<string>();
        if (built.Count > 0)
            parts.Add($"{built.Count} built town{(built.Count == 1 ? "" : "s")} ({Townships(built)}) will be taken down for good");
        if (planned.Count > 0)
            parts.Add($"{planned.Count} planned town{(planned.Count == 1 ? "" : "s")} ({Townships(planned)}) will be dropped");
        if (builtGroups > 0) parts.Add($"{builtGroups} built POI group{(builtGroups == 1 ? "" : "s")} will be taken down for good");
        if (plannedGroups > 0) parts.Add($"{plannedGroups} planned POI group{(plannedGroups == 1 ? "" : "s")} will be dropped");
        return parts;

        static string Townships(List<TownSite> list)
        {
            var names = list.Select(s => GameNames.Township(s.Township)).ToList();
            return names.Count == 1 ? names[0] : string.Join(", ", names.Take(names.Count - 1)) + " and " + names[^1];
        }
    }
}
