using MapEditor.Core.GameData;

namespace MapEditor.Core.Generate;

/// <summary>What new terrain would clear. AreaSites is null for a whole-map run.</summary>
public sealed record TerrainRunQuestionInput(string Action, int BuiltTowns, bool PlannedToClear,
    IReadOnlyList<TownSite>? AreaSites, bool HasFeatures, bool HasRoads, bool HasWild, bool SpawnsLater, bool HasOther, bool HasGroups = false);

/// <summary>Wording for the confirmation before replacing terrain.</summary>
public static class TerrainRunQuestion
{
    /// <summary>Returns the confirmation text, or null if there is nothing to clear.</summary>
    public static string? Build(TerrainRunQuestionInput input)
    {
        string? townsLater = input.AreaSites is { } sites
            ? AreaTownsLater(sites)
            : input.BuiltTowns > 0 || input.PlannedToClear
                ? (input.BuiltTowns > 0
                    ? $"{input.BuiltTowns} built town{(input.BuiltTowns == 1 ? "" : "s")} will be taken down and the town plan cleared"
                    : "all planned towns will be cleared")
                : null;
        string later = string.Join(" and ", new[]
        {
            townsLater,
            input.HasFeatures ? "lakes, rivers, canyons and craters will be taken out (ones placed by hand come back on the next Features run)" : null,
            input.HasRoads ? "every highway will be taken out" : null,
            input.HasWild ? "every wilderness POI and gravel road will be taken out (ones placed by hand come back on the next Wilderness run)" : null,
            input.AreaSites is not null && input.SpawnsLater ? "every spawn point from the Spawn points stage, on the whole map, will be taken down" : null,
            input.HasOther ? input.HasGroups
                ? "loose POIs, street tiles, bridges, roads and spawn points will be taken down"
                : "every other POI, street tile, bridge, road and spawn point will be taken down" : null,
        }.Where(t => t is not null));
        return later.Length == 0 ? null
            : $"{(input.HasGroups ? "Placed groups and prefabs on them will stay. New ground clears other work" : "New ground clears everything built on it")}: {(input.AreaSites is null ? "" : "in or near the area, ")}{later}.\n\n{input.Action}?";
    }

    /// <summary>
    /// What an area terrain run does to the town sites in the area and its blend band
    /// (<see cref="TownSiteStage.UnderNewGround"/>), for the question before it, or null for none (#321).
    /// </summary>
    private static string? AreaTownsLater(IReadOnlyList<TownSite> sites)
    {
        var built = sites.Where(s => s.Built).ToList();
        var planned = sites.Where(s => !s.Built).ToList();
        var parts = new List<string>();
        if (built.Count > 0)
            parts.Add($"{built.Count} built town{(built.Count == 1 ? "" : "s")} ({Townships(built)}) will be taken down for good");
        if (planned.Count > 0)
            parts.Add($"{planned.Count} planned town{(planned.Count == 1 ? "" : "s")} ({Townships(planned)}) will be dropped");
        return parts.Count == 0 ? null : string.Join(" and ", parts);

        static string Townships(List<TownSite> list)
        {
            var names = list.Select(s => GameNames.Township(s.Township)).ToList();
            return names.Count == 1 ? names[0] : string.Join(", ", names.Take(names.Count - 1)) + " and " + names[^1];
        }
    }
}
