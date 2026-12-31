using MapEditor.Core.Messages;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Generate;

public sealed record WildernessRequestRow(string Biome, int Count, double Fraction);

/// <summary>Summaries of the requested settings shown in the Generate panel.</summary>
public static class GenerateSettingsText
{
    public static string SeaLevelAndErosion(int seaLevel, bool erosionEnabled, double erosionStrength) =>
        erosionEnabled ? $"{seaLevel} m · Erosion {erosionStrength * 100:0}%"
            : $"{seaLevel} m · Erosion off";

    public static string BiomeOverrides(int customCount) => customCount switch
    {
        0 => "Defaults",
        1 => "1 custom biome",
        _ => $"{customCount} custom biomes",
    };

    public static string LakesAndRivers(bool mountainLakes, bool longRivers, int riverStamps)
    {
        string lakes = mountainLakes ? "Mountain lakes" : "Mountain lakes off";
        string rivers = longRivers ? $"Long rivers, up to {riverStamps} stamps" : "Long rivers off";
        return $"{lakes} · {rivers}";
    }

    public static string RouteSettings(int wigglePercent, int causewayMax, bool secondRoad) =>
        $"Wiggle {wigglePercent}% · Causeway {causewayMax} m · {(secondRoad ? "Second road allowed" : "One road per pair")}";

    public static string? SharedFeatureGameCounts(IEnumerable<(int Few, int Default, int Many)> counts)
    {
        var pairs = counts.Where(count => count != default).Select(count => (count.Few, count.Many)).Distinct().Take(2).ToArray();
        return pairs.Length == 1 ? $"Game counts for this world size: few {pairs[0].Few}, many {pairs[0].Many}." : null;
    }

    public static (string Total, IReadOnlyList<WildernessRequestRow> Rows) WildernessRequest(
        IEnumerable<(string Biome, int Count)> counts)
    {
        var requested = counts.Select(row => (row.Biome, Count: Math.Max(0, row.Count))).ToArray();
        int max = requested.Select(row => row.Count).DefaultIfEmpty().Max();
        long total = requested.Sum(row => (long)row.Count);
        string text = total == 1 ? "1 POI requested" : $"{total:N0} POIs requested";
        var rows = requested.Select(row => new WildernessRequestRow(
            row.Biome, row.Count, max == 0 ? 0 : (double)row.Count / max)).ToArray();
        return (text, rows);
    }

    public static (string? Title, string? Detail) RoadPlanWarning(
        int unconnectedTowns, int openRoads, int openEnds, HighwayKind? singleRoadKind)
    {
        string? townTitle = unconnectedTowns switch
        {
            0 => null,
            1 => "1 town has no road",
            _ => $"{unconnectedTowns} towns have no road",
        };
        string? roadTitle = openRoads switch
        {
            0 => null,
            1 => singleRoadKind switch
            {
                HighwayKind.Country => "A planned country road ends in the open",
                HighwayKind.Ring => "A planned ring road ends in the open",
                HighwayKind.JoinUp => "A planned join-up road ends in the open",
                _ => "1 road ends in the open",
            },
            _ => $"{openRoads} roads end in the open",
        };
        if (roadTitle is null && townTitle is null) return (null, null);

        var details = new List<string>();
        if (roadTitle is not null)
        {
            details.Add(openEnds == 1
                ? "Build will leave a dead end. The open end is marked on the map."
                : "Build will leave dead ends. The open ends are marked on the map.");
            details.Add("Connect the road on the map, or select it and press Del to remove it from the plan.");
        }
        if (townTitle is not null)
            details.Add(unconnectedTowns == 1 ? "Build will leave the town without a highway." : "Build will leave these towns without highways.");
        details.Add("To connect a town, drag from the town to a planned road.");

        string title = roadTitle is null ? townTitle! : townTitle is null ? roadTitle : $"{roadTitle} · {townTitle}";
        return (title, string.Join(" ", details));
    }

    /// <summary>The number of POI groups with the right word, for the summaries and status lines.</summary>
    public static string PoiGroups(int count) => count == 1 ? "1 POI group" : $"{count:N0} POI groups";

    /// <summary>The closed header of the POI groups list.</summary>
    public static string PoiGroupList(IEnumerable<PoiGroupRequest> groups) => groups.Sum(g => g.Count) switch
    {
        0 => "Off",
        1 => "1 group",
        var count => $"{count:N0} groups",
    };

    /// <summary>Towns and POI groups in a sentence: only what there is, and towns when there is neither.</summary>
    public static string TownsAndGroups(int towns, int groups, string kind = "")
    {
        string words = kind.Length == 0 ? "" : kind + " ";
        string townText = $"{towns} {words}town{(towns == 1 ? "" : "s")}";
        string groupText = $"{groups} {words}POI group{(groups == 1 ? "" : "s")}";
        return groups == 0 ? townText : towns == 0 ? groupText : $"{townText} and {groupText}";
    }

    /// <summary>The town plan's line in the panel. The totals are those of the towns.</summary>
    /// <param name="repeats">How many POIs repeat in their town, or null when that isn't shown.</param>
    public static string TownPlan(int towns, int tiles, int pois, int traders, IReadOnlyCollection<GroupSite> groups, int? repeats = null)
    {
        if (towns == 0 && groups.Count == 0) return "No towns planned.";
        if (towns == 0) return $"{PoiGroups(groups.Count)} planned: "
            + string.Join(", ", groups.GroupBy(g => g.Name).Select(g => g.Count() == 1 ? g.Key : $"{g.Count()} {g.Key}")) + ".";
        return $"{TownsAndGroups(towns, groups.Count)} planned: {tiles} street tiles, {pois} POIs, {traders} traders"
            + Repeats(repeats)
            + (groups.Count > 0 ? " in the towns." : ".");
    }

    /// <summary>The warning under <see cref="TownPlan"/> about the POIs too close to the planned towns, as a sentence. Null for none.</summary>
    public static string? PoisBesideTowns(IReadOnlyList<PoiBesideTown> pois, int towns) =>
        ToolCardText.SteepBanks(pois, towns) is { } text ? text + "." : null;

    /// <summary>", 12 POIs repeat" for a list of what a town plan has. Empty for null.</summary>
    public static string Repeats(int? repeats) => repeats is { } count ? ", " + ToolCardText.Repeats(count) : "";

    /// <summary>The question before a new town plan takes down the built towns and groups, and the later stages.</summary>
    public static MessageBoxContent ReplanTownsQuestion(int towns, int groups, bool reroll, bool tunnels = false, bool keepAreas = false) =>
        new(reroll ? "Re-roll the towns?" : "Plan the towns again?", "Undo (Ctrl+Z) puts everything back.")
        {
            BoxTitle = "The editor will remove:",
            Box = (towns + groups == 0 ? "" : $"• {TownsAndGroups(towns, groups, "built")}\n")
                + $"• Generated lakes, rivers, canyons and craters{(keepAreas ? " outside the Keep areas" : "")}\n"
                + $"• Any highways, wilderness POIs and spawns placed by Generate{(keepAreas ? " outside the Keep areas" : "")}"
                + (tunnels ? "\n\u2022 The tunnels on those roads" : ""),
            Body = $"Features{(groups > 0 ? " and POI groups" : "")} you placed by hand stay." + (keepAreas ? " " + KeepAreasStay : ""),
        };

    /// <summary>What a new town took off the map, or off the list of features to draw again. Starts with a space; empty for none.</summary>
    public static string FeaturesInTheWay(int stamps) => stamps == 0 ? ""
        : $" {stamps} feature stamp{(stamps == 1 ? " was" : "s were")} in the way and {(stamps == 1 ? "was" : "were")} removed.";

    /// <summary>"2 towns and 1 POI group were taken down", or empty for none.</summary>
    public static string TownsDown(int towns, int groups, string did, string kind = "") => towns + groups == 0 ? ""
        : $"{TownsAndGroups(towns, groups, kind)} {(towns + groups == 1 ? "was" : "were")} {did}";

    public static string BiomeName(string tag) => tag == "burntforest" ? "burnt forest" : tag;

    /// <summary>Why a group has no place on the map, to end a sentence.</summary>
    public static string NoLandInBiomes(IReadOnlyList<string> biomes, bool canCross) =>
        $"no land in its biome{(biomes.Count == 1 ? "" : "s")} ({string.Join(", ", biomes.Select(BiomeName))}) is big enough, without water, mountains and radiation."
        + (canCross ? CrossHint : "");

    /// <summary>Why a group has no place left beside what is on the map, to end a sentence.</summary>
    public static string NoFreeSite(GroupBiomes home, bool canCross) =>
        home.IsHome ? $"no free site is left in its biome ({BiomeName(home.Tags![0])})." + (canCross ? CrossHint : "") : "no free site is left.";

    private const string CrossHint = " \"Let towns cross biome borders\" lets part of it stand in another biome.";

    /// <summary>The biomes in a row of the POI groups list.</summary>
    public static string GroupBiomeList(GroupBiomes biomes) =>
        biomes.Tags is null || TownSiteStage.BiomeTags.All(biomes.Allows) ? "any biome" : string.Join(", ", biomes.Tags.Select(BiomeName));

    public static string GroupNotInstalled(string name) => $"{name} is not installed, so it was skipped.";

    public static string GroupPiecesMissing(string name) => $"{name} was skipped: none of its prefabs are available.";

    /// <summary>What became of the planned towns that a Keep area drawn later is too close to.</summary>
    public static IEnumerable<string> TownsNearKeepAreas(int skipped, int smaller)
    {
        if (skipped > 0) yield return $"{(skipped == 1 ? "1 planned town was" : $"{skipped:N0} planned towns were")} skipped: a Keep area is now too close.";
        if (smaller > 0) yield return $"{(smaller == 1 ? "1 planned town was" : $"{smaller:N0} planned towns were")} made smaller: a Keep area is now too close.";
    }

    /// <summary>The same for those on a feature that stays for a tunnel.</summary>
    public static IEnumerable<string> TownsOnFeaturesThatStay(int skipped, int smaller)
    {
        if (skipped > 0) yield return $"{(skipped == 1 ? "1 planned town was" : $"{skipped:N0} planned towns were")} skipped: {SiteOnFeatureThatStays}";
        if (smaller > 0) yield return $"{(smaller == 1 ? "1 planned town was" : $"{smaller:N0} planned towns were")} made smaller: {SiteOnFeatureThatStays}";
    }

    /// <summary>Why nothing is built on a feature, to end a sentence.</summary>
    internal const string SiteOnFeatureThatStays = "a feature there stays, as the approach of a tunnel is on its ground.";

    /// <summary>What the short line on the stage card says about the notes of a town build, after a comma-separated list. Empty for none.</summary>
    public static string BuildNotesShort(TownBuildResult result) =>
        (result.GroupNotes.Count > 0 ? "; some groups were skipped" : "") + (result.TownNotes.Count > 0 ? "; a Keep area was too close to some towns" : "")
        + (result.FeatureNotes.Count > 0 ? "; a feature that stays was in the way of some towns" : "");

    /// <summary>
    /// The features that a stage left, and those that still wait to be drawn, because of the tunnels. Starts with a space; empty for none.
    /// </summary>
    public static string FeaturesAtTunnels(StageChanges changes)
    {
        int stayed = changes.FeaturesStayed, waiting = changes.FeaturesWaiting;
        return (stayed == 0 ? "" : stayed == 1 ? " 1 feature stayed, as the approach of a tunnel is on its ground."
                : $" {stayed:N0} features stayed, as the approach of a tunnel is on their ground.")
            + (waiting == 0 ? "" : waiting == 1 ? " 1 feature you placed by hand still waits, as a tunnel is in its place."
                : $" {waiting:N0} features you placed by hand still wait, as a tunnel is in their place.");
    }

    /// <summary>Why Drop feature is refused. <paramref name="held"/> has one stamp of each long river.</summary>
    internal static string CannotDrop(IReadOnlyList<Feature> held) =>
        (held.Count > 1 ? $"{held.Count:N0} features stay: the approach of a tunnel is on their ground."
            : $"The {FeatureStage.StampPrefix(held[0].Chain != 0 ? FeatureKind.River : held[0].Kind)} stays: the approach of a tunnel is on its ground.")
        + " Delete the tunnel first.";

    public const string KeepAreasStay = "The Keep areas and what stands in them will stay.";

    /// <summary>For the stages and tools that don't count what is in the Keep areas. Starts with a space; empty for none.</summary>
    public static string KeepAreasLeft(int areas) => areas == 0 ? "" : areas == 1 ? " The Keep area stayed as it was." : " The Keep areas stayed as they were.";

    /// <summary>What a run left standing: " Keep areas: 2 towns and 5 roads stayed." Starts with a space; empty for none.</summary>
    public static string Kept(KeptItems kept)
    {
        (int Count, string One, string Many)[] kinds =
        [
            (kept.Towns, "town", "towns"), (kept.Groups, "POI group", "POI groups"), (kept.Features, "feature stamp", "feature stamps"),
            (kept.Highways, "road", "roads"), (kept.Bridges, "bridge", "bridges"), (kept.Tunnels, "tunnel", "tunnels"),
            (kept.Wilderness, "wilderness POI", "wilderness POIs"), (kept.Prefabs, "other prefab", "other prefabs"),
            (kept.Spawns, "spawn point", "spawn points"),
        ];
        var parts = kinds.Where(k => k.Count > 0).Select(k => $"{k.Count:N0} {(k.Count == 1 ? k.One : k.Many)}").ToList();
        if (parts.Count == 0) return "";
        return $" Keep areas: {(parts.Count == 1 ? parts[0] : string.Join(", ", parts.Take(parts.Count - 1)) + " and " + parts[^1])} stayed.";
    }

    /// <summary>What a stage's Remove button did, with what stayed because of the Keep areas.</summary>
    public static string Removed(GeneratorStage stage, KeptItems kept)
    {
        bool all = kept.Total == 0;
        return stage switch
        {
            GeneratorStage.Features => all ? "Every feature taken out." : "The features outside the Keep areas were taken out.",
            GeneratorStage.Highways => all ? "Every road this stage laid was taken out." : "The roads this stage laid outside the Keep areas were taken out.",
            GeneratorStage.Wilderness => all ? "Every POI and gravel road this stage placed was taken out."
                : "The POIs and gravel roads this stage placed outside the Keep areas were taken out.",
            _ => throw new ArgumentOutOfRangeException(nameof(stage), stage, null),
        } + Kept(kept);
    }

    /// <summary>The same for the features, with those that stayed for a tunnel.</summary>
    public static string FeaturesRemoved(StageChanges changes)
    {
        if (changes.FeaturesStayed == 0) return Removed(GeneratorStage.Features, changes.Kept);
        string others = changes.Features == 0 ? ""
            : changes.Kept.Total == 0 ? " The others were taken out." : " The others outside the Keep areas were taken out.";
        return FeaturesAtTunnels(changes).TrimStart() + others + Kept(changes.Kept);
    }

    /// <summary>The question before Import Heightmap in a project with Keep areas, which it doesn't leave alone.</summary>
    public static MessageBoxContent ImportOverKeepAreasQuestion(string world) =>
        new("Import the heightmap?", "This replaces the ground in ", world, ", also inside the Keep areas.")
        {
            BoxTitle = "The Keep areas don't protect anything from an import.",
            Box = "Generated towns, POI groups, lakes, rivers, canyons, craters, tunnels and spawn points in them are taken down, as on the rest of the map.",
            Body = "The areas themselves stay. Undo (Ctrl+Z) puts everything back.",
        };

    /// <summary>The number beside the Keep areas heading, or nothing for none.</summary>
    public static string KeepAreaCount(int areas) => areas switch { 0 => "", 1 => "1 area", _ => $"{areas:N0} areas" };

    /// <summary>The ends of kept roads at the edge of a Keep area that got no new road.</summary>
    internal static string KeptRoadsNotJoined(int ends) =>
        $"{(ends == 1 ? "1 road that ends" : $"{ends:N0} roads that end")} at a Keep area could not be joined to a new road.";

    /// <summary>A planned group that Build left out. <paramref name="reason"/> ends the sentence.</summary>
    public static string GroupSkipped(string name, string reason) => $"{name} was skipped: {reason}";

    /// <summary>A group that got no site. <paramref name="reason"/> ends the sentence.</summary>
    public static string GroupShortfall(string name, int missing, int wanted, string reason) =>
        missing == wanted ? $"No room for {name}: {reason}" : $"No room for {missing} of {wanted} {name}: {reason}";

    public static (string Count, string Area) TownEstimate(IEnumerable<TownRow> rows, IEnumerable<PoiGroupRequest>? groups = null)
    {
        int groupCount = groups?.Sum(g => g.Count) ?? 0;
        long count = 0;
        decimal tiles = 0;
        foreach (var row in rows)
        {
            count += row.Count;
            tiles += row.Count * (row.MinTiles + (decimal)row.MaxTiles) / 2;
        }

        if (count == 0) return (groupCount == 0 ? "No towns requested." : $"{PoiGroups(groupCount)} requested", "");
        string towns = (count == 1 ? "1 town" : $"{count:N0} towns") + (groupCount == 0 ? "" : $" and {PoiGroups(groupCount)}") + " requested";
        return (towns, $"≈ {tiles:N0} tiles · {tiles * 0.0225m:N1} km²");
    }
}
