using System.Text.Json.Serialization;
using MapEditor.Core.Edit;
using MapEditor.Core.Generate;
using MapEditor.Core.GameData;
using MapEditor.Core.IO;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Validate;

public enum IssueSeverity
{
    /// <summary>The game cannot load the world, or loads it broken.</summary>
    Error,
    /// <summary>The world loads, but something is probably not what the author wants.</summary>
    Warning,
    Info,
}

/// <summary>One finding. <see cref="X"/>/<see cref="Z"/> are grid cells to jump to, when the issue has a place.</summary>
/// <param name="Kind">Which check raised it, when a report counts them (see <see cref="BridgeIssue"/>); null for the rest.</param>
/// <param name="Fix">The fix the Issues tab offers for it (<see cref="IssueFixer"/>), when there is a safe one (#40).</param>
public sealed record ValidationIssue(IssueSeverity Severity, string Message, int? X = null, int? Z = null, string? Kind = null, IssueFix? Fix = null,
    [property: JsonIgnore] string? Check = null,
    [property: JsonIgnore] string? Subject = null,
    [property: JsonIgnore] string? Value = null,
    [property: JsonIgnore] string? ValueName = null)
{
    [JsonIgnore]
    public string Title => Subject ?? Message;

    /// <summary>What a screen reader says for the issue's row; the message only once when it is also the title.</summary>
    [JsonIgnore]
    public string AccessibleName => Title == Message ? $"{Severity}: {Message}" : $"{Severity}: {Title.TrimEnd('.')}. {Message}";

    [JsonIgnore]
    public string CheckHeading => Check ?? Kind switch
    {
        BridgeIssue.DeckEnd => "Bridge deck ends",
        BridgeIssue.RoadReach => "Road reach at bridges",
        BridgeIssue.Approach => "Bridge approaches",
        BridgeIssue.DeckGround => "Ground at bridge decks",
        BridgeIssue.Footing => "Bridge footings",
        BridgeIssue.Clearance => "Bridge clearance",
        BridgeIssue.Stray => "Loose bridge pieces",
        BridgeIssue.Crossing => "Bridge crossings",
        _ => "General",
    };

    public bool HasLocation => X is not null && Z is not null;

    /// <summary>
    /// The issues with each check's rows together, the checks in the order they first come and the rows of a check
    /// in their own order. The Issues tab shows them so: the teleport list, pictures and step-through use the same order (#686).
    /// </summary>
    public static List<ValidationIssue> InCheckOrder(IEnumerable<ValidationIssue> issues) =>
        issues.GroupBy(i => i.CheckHeading).SelectMany(g => g).ToList();
}

/// <summary>Checks a world for problems before it is exported: spawns, traders, prefab overlaps, water and bounds.</summary>
public static class WorldValidator
{
    /// <summary>The reason export stops when a world needs a spawn point but has no dry ground.</summary>
    public const string NoDrySpawnMessage = "There are no spawn points and no dry ground for one. Make dry ground before you export.";

    /// <summary>
    /// The opening quest sends every new player to one trader (<see cref="StarterTrader"/>): warns when it finds none,
    /// or when a spawn is <see cref="StarterTrader.FarSpawn"/> or more from it, naming a nearer pine-forest trader that
    /// lost. Only for worlds with traders and spawns.
    /// </summary>
    private static void CheckStarterTrader(World world, PrefabLibrary library, BiomeTable biomes, List<ValidationIssue> issues)
    {
        // Only worlds with a trader the game takes for quests (a trader area with the "trader" quest tag).
        if (world.Spawns.Count == 0 || !world.Prefabs.Any(p => library.Find(p.Name) is { TraderArea: true } t && t.HasQuestTag("trader"))) return;
        var candidates = StarterTrader.Candidates(world, library, biomes);
        if (candidates.Count == 0)
        {
            issues.Add(new(IssueSeverity.Warning, "The opening quest finds no trader: it only looks in pine forest, and no trader stands there.",
                Check: "Opening quest trader", Subject: "No pine-forest trader"));
            return;
        }
        string At(System.Numerics.Vector2 grid) => $"({world.GridToWorld((int)grid.X)}, {world.GridToWorld((int)grid.Y)})";
        if (StarterTrader.Pick(candidates) is not { } picked)
        {
            var first = candidates[0];
            issues.Add(new(IssueSeverity.Warning,
                $"The opening quest finds no trader: none of the {candidates.Count} pine-forest traders has a tier-{StarterTrader.Tier} POI within {StarterTrader.Reach:0} m.",
                (int)first.Centre.X, (int)first.Centre.Y, Check: "Opening quest trader",
                Subject: "No trader near tier-1 POIs"));
            return;
        }

        // The spawn farthest from the trader the quest picks.
        (System.Numerics.Vector2 At, float D) far = (default, -1);
        foreach (var s in world.Spawns)
        {
            var at = new System.Numerics.Vector2(world.WorldToGrid((int)MathF.Floor(s.X)), world.WorldToGrid((int)MathF.Floor(s.Z)));
            float d = System.Numerics.Vector2.Distance(at, picked.Centre);
            if (d > far.D) far = (at, d);
        }
        if (far.D < StarterTrader.FarSpawn) return;
        var nearest = candidates.MinBy(c => System.Numerics.Vector2.Distance(c.Centre, far.At))!;
        string text = $"The opening quest sends new players to {picked.Trader.Name} at {At(picked.Centre)}, the pine-forest trader with the most " +
                      $"tier-{StarterTrader.Tier} POIs within {StarterTrader.Reach:0} m ({picked.Tier1}). The spawn at {At(far.At)} is {far.D / 1000:0.0} km from it.";
        if (nearest != picked)
            text += $" {nearest.Trader.Name} at {At(nearest.Centre)} is {System.Numerics.Vector2.Distance(nearest.Centre, far.At) / 1000:0.0} km from that spawn " +
                    $"but has {nearest.Tier1}. Move the spawn, or add tier-{StarterTrader.Tier} POIs near the nearer trader.";
        issues.Add(new(IssueSeverity.Warning, text, (int)far.At.X, (int)far.At.Y, Check: "Opening quest trader",
            Subject: FormattableString.Invariant($"Spawn at ({world.GridToWorld((int)far.At.X)}, {world.GridToWorld((int)far.At.Y)})"),
            Value: FormattableString.Invariant($"{far.D / 1000:0.0} km"), ValueName: "Distance"));
    }

    /// <summary>Stop listing per-prefab issues after this many, so a broken import stays readable.</summary>
    public const int MaxIssues = 500;

    /// <summary>A POI this much under water is flagged.</summary>
    public const int WetPercent = 25;

    /// <param name="biomes">The game's biomes, to name the biome under a trader; the vanilla ones when null.</param>
    /// <param name="tunnels">The project's tunnels. A world folder has none, only their pieces.</param>
    public static List<ValidationIssue> Validate(World world, PrefabLibrary library, BiomeTable? biomes = null,
        IReadOnlyList<PlacedTunnel>? tunnels = null)
    {
        tunnels ??= [];
        var tunnelPieces = TunnelChecks.PiecesOf(world, tunnels);
        var issues = new List<ValidationIssue>();
        CheckStarterTrader(world, library, biomes ?? BiomeTable.Vanilla, issues);

        if (LevelFile.ShowsNoGround(world.ExtraFiles.GetValueOrDefault(WorldFiles.Level)))
            issues.Add(new(IssueSeverity.Warning, "With this world's main.ttw, the game shows no ground. Export the world to replace the file.",
                Check: "Level file", Subject: "Wrong main.ttw"));
        if (world.Size % 512 != 0)
            issues.Add(new(IssueSeverity.Warning, $"The world is {world.Size} m; the game expects a multiple of 512.",
                Check: "World size", Subject: "Not a multiple of 512", Value: FormattableString.Invariant($"{world.Size} m"), ValueName: "Size"));
        if (world.Biomes is null && !world.PassthroughImages.ContainsKey(WorldFiles.Biomes))
            issues.Add(new(IssueSeverity.Warning, "The world has no biomes, so the game will use one biome everywhere.",
                Check: "Biome map", Subject: "No biome map"));

        if (world.Spawns.Count == 0)
            issues.Add(SpawnHelper.FindDryGround(world) is null
                ? new(IssueSeverity.Error, NoDrySpawnMessage, Check: "Spawn points", Subject: "No spawn points")
                : new(IssueSeverity.Warning, "There are no spawn points. Export will add one on the dry ground nearest the world centre.",
                    Check: "Spawn points", Subject: "No spawn points"));
        foreach (var s in world.Spawns)
        {
            int gx = world.WorldToGrid((int)MathF.Floor(s.X)), gz = world.WorldToGrid((int)MathF.Floor(s.Z));
            if (!world.Height.Contains(gx, gz))
            {
                issues.Add(new(IssueSeverity.Error, $"Spawn point at {s.X:0}, {s.Z:0} is outside the world.", Fix: new IssueFix(FixKind.MoveSpawn, Spawn: s),
                    Check: "Spawn points", Subject: FormattableString.Invariant($"Spawn at {s.X:0}, {s.Z:0}"), Value: "Outside", ValueName: "Problem"));
                continue;
            }
            float ground = World.HeightToMetres(world.Height[gx, gz]);
            if (world.Water?[gx, gz] is > 0 and var w && ground <= w + 0.5f)
                issues.Add(new(IssueSeverity.Warning, $"Spawn point at {s.X:0}, {s.Z:0} is under water.", gx, gz, Fix: new IssueFix(FixKind.MoveSpawn, Spawn: s),
                    Check: "Spawn points", Subject: FormattableString.Invariant($"Spawn at {s.X:0}, {s.Z:0}"), Value: "Under water", ValueName: "Problem"));
        }

        bool missingPrefabSizes = library.Count == 0 && world.Prefabs.Count > 0;
        if (!missingPrefabSizes)
        {
            CheckRoadSteps(world, library, issues);
            CheckDistantWater(world, library, issues);
        }

        if (library.Count == 0)
        {
            var skipped = new List<string> { "prefabs" };
            if (missingPrefabSizes && world.Roads is not null) skipped.Add("road steps");
            if (missingPrefabSizes && world.Water is not null) skipped.Add("dry ground under distant water");
            string what = skipped.Count == 1 ? skipped[0] : string.Join(", ", skipped[..^1]) + " and " + skipped[^1];
            issues.Add(new(IssueSeverity.Info, $"The game folder is not set, so {what} were not checked.",
                Check: "Checks skipped", Subject: "Game folder not set"));
            issues.AddRange(TunnelChecks.Find(world, library, tunnels, tunnelPieces));
            return issues;
        }

        bool trader = false;
        var unknown = new List<PrefabInstance>();
        var pois = new List<(PrefabInstance Prefab, GridRect Cells)>();
        int listed = 0;
        void Add(ValidationIssue issue)
        {
            if (listed++ < MaxIssues) issues.Add(issue);
        }

        // Bridge decks, for the prefabs standing on them (deck wrecks): the game's own bridges and the modular ones.
        var bridgeCells = BridgeChecks.BridgeCells(world, library);
        var infos = new Dictionary<PrefabInstance, PrefabInfo>(ReferenceEqualityComparer.Instance);

        // The library can also know a tunnel piece from a record that is gone, and then no export writes its files.
        var written = new Lazy<HashSet<string>>(() => tunnels.SelectMany(TunnelShape.Pieces).Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase));
        foreach (var p in world.Prefabs)
        {
            // The project's tunnels have their own checks, and the export writes their files.
            if (tunnelPieces.ContainsKey(p)) continue;
            if (library.Find(p.Name) is not { } info
                || TunnelPrefabs.IsPiece(p.Name) && !TunnelPrefabs.HasFiles(info.Folder, p.Name) && !written.Value.Contains(p.Name))
            {
                unknown.Add(p);
                continue;
            }
            trader |= info.IsTrader;
            var cells = PrefabPlacer.Footprint(world, p, library);
            int mx = (cells.X0 + cells.X1) / 2, mz = (cells.Z0 + cells.Z1) / 2;
            if (cells.X0 < 0 || cells.Z0 < 0 || cells.X1 > world.Size || cells.Z1 > world.Size)
            {
                Add(new(IssueSeverity.Error, $"{p.Name} is outside the world.", Math.Clamp(mx, 0, world.Size - 1), Math.Clamp(mz, 0, world.Size - 1),
                    Check: "Prefab bounds", Subject: p.Name));
                continue;
            }
            if (info.IsPart) continue;
            // A deck wreck stands on the deck, not on the ground or the road under the bridge (#319).
            bool onDeck = BridgeChecks.OnDeck(info, cells, bridgeCells);
            if (!info.IsBridge && !onDeck && PrefabPlacer.RoadMismatch(world, cells, info.RoadLevelAbove(p.Position.Y)) is var step and > PrefabPlacer.RoadStep)
                Add(new(IssueSeverity.Warning, $"{p.Name} doesn't meet the road beside it level: the road is up to {step:0.0} m off its ground. Flatten the road and the ground on both sides, then place it again.", mx, mz,
                    Fix: new IssueFix(FixKind.LevelRoad, p), Check: "Road height mismatch",
                    Subject: p.Name, Value: FormattableString.Invariant($"{step:0.0} m"), ValueName: "Max. gap"));
            if (info.IsStreetTile) continue;
            pois.Add((p, cells));
            infos[p] = info;

            // Bridges stand over water by design, and so does anything the game only places on one (a deck wreck).
            if (!info.IsBridge && !onDeck && world.Water is { } water && WetShare(world, water, cells) is var wet and >= WetPercent)
                Add(new(IssueSeverity.Warning, $"{p.Name} is {wet}% under water.", mx, mz, Check: "Flooded prefabs",
                    Subject: p.Name, Value: FormattableString.Invariant($"{wet}%"), ValueName: "Under water"));
        }

        foreach (var (a, b) in Overlaps(pois))
        {
            // Bridge pieces lie end to end, Navezgane's bridges carry their own signs, and a deck wreck stands on the deck.
            PrefabInfo ia = infos[a.Prefab], ib = infos[b.Prefab];
            if (ia.IsBridge && (ib.IsBridge || BridgeChecks.OnDeck(ib, b.Cells, bridgeCells))) continue;
            if (ib.IsBridge && BridgeChecks.OnDeck(ia, a.Cells, bridgeCells)) continue;
            Add(new(IssueSeverity.Warning, $"{a.Prefab.Name} overlaps {b.Prefab.Name}.",
                (Math.Max(a.Cells.X0, b.Cells.X0) + Math.Min(a.Cells.X1, b.Cells.X1)) / 2,
                (Math.Max(a.Cells.Z0, b.Cells.Z0) + Math.Min(a.Cells.Z1, b.Cells.Z1)) / 2, Check: "Overlapping prefabs",
                Subject: $"{a.Prefab.Name} and {b.Prefab.Name}"));
        }

        // After the overlaps, so a town full of dead ends doesn't push them past the cap.
        foreach (var end in DeadEnds.Find(world, library))
        {
            string edge = end.Dir switch { 0 => "north", 1 => "east", 2 => "south", _ => "west" };
            string reason = end.Blocker is { } blocker
                ? $"It meets the closed side of {blocker.Name}, so it is a dead end."
                : "No road or street tile meets it there, so it is a dead end.";
            Add(new(IssueSeverity.Warning, $"{end.Tile.Name}: the street ends at its {edge} edge. {reason}", end.X, end.Z, Check: "Street dead ends",
                Subject: end.Tile.Name, Value: char.ToUpperInvariant(edge[0]) + edge[1..], ValueName: "Edge"));
        }

        if (listed > MaxIssues)
            issues.Add(new(IssueSeverity.Info, $"… and {listed - MaxIssues:N0} more prefab issues.", Check: "Prefab issue limit",
                Subject: FormattableString.Invariant($"{listed - MaxIssues:N0} more not listed")));
        var lostTunnels = unknown.Where(p => TunnelPrefabs.IsPiece(p.Name)).ToList();
        if (lostTunnels.Count > 0)
        {
            unknown.RemoveAll(p => TunnelPrefabs.IsPiece(p.Name));
            var at = lostTunnels[0].Position;
            issues.Add(new(IssueSeverity.Warning,
                $"{(lostTunnels.Count == 1 ? "1 tunnel piece has" : $"{lostTunnels.Count:N0} tunnel pieces have")} no files in LocalPrefabs. The game will skip them, so the tunnels are solid ground.",
                Math.Clamp(world.WorldToGrid(at.X), 0, world.Size - 1), Math.Clamp(world.WorldToGrid(at.Z), 0, world.Size - 1),
                Check: "Missing prefabs", Subject: "Tunnel pieces", Value: WorldPosition(at.X, at.Z), ValueName: "Position"));
        }
        foreach (var p in unknown.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).Take(MaxIssues))
        {
            string at = WorldPosition(p.Position.X, p.Position.Z);
            int mid = world.Size / 2 + WorldQuery.MissingPrefabSize / 2;
            int x = (int)Math.Clamp((long)p.Position.X + mid, 0, world.Size - 1);
            int z = (int)Math.Clamp((long)p.Position.Z + mid, 0, world.Size - 1);
            issues.Add(new(IssueSeverity.Warning, $"{p.Name} at {at}{(p.Group is { } group ? $" in the POI group {group.Name}" : "")} is not in the game folder; the game will skip it.",
                x, z, Check: "Missing prefabs", Subject: p.Name, Value: at, ValueName: "Position"));
        }
        if (unknown.Count > MaxIssues)
            issues.Add(new(IssueSeverity.Info, $"… and {unknown.Count - MaxIssues:N0} more missing prefabs.", Check: "Missing prefabs",
                Subject: FormattableString.Invariant($"{unknown.Count - MaxIssues:N0} more not listed"), ValueName: "Position"));
        issues.AddRange(BridgeChecks.Analyze(world, library).Issues);
        issues.AddRange(TunnelChecks.Find(world, library, tunnels, tunnelPieces));
        if (!trader)
            issues.Add(new(IssueSeverity.Warning, "There is no trader, so the game's trader quests will have nowhere to go.",
                Check: "Traders", Subject: "No trader"));
        return issues;
    }

    /// <summary>
    /// Warns once for each spot where two neighbouring road pixels are more than one block apart (#312): the game shows a
    /// wall across the road. Pixels under a prefab are left out, since the game shows the prefab's own ground there.
    /// </summary>
    private static void CheckRoadSteps(World world, PrefabLibrary library, List<ValidationIssue> issues)
    {
        if (world.Roads is null) return;
        int margin = library.All.Aggregate(PrefabPlacer.StreetTileSize,
            (side, p) => Math.Max(side, Math.Max(p.Size.X, p.Size.Z)));
        var underPrefab = RoadSteps.UnderPrefab(world, library, margin);
        var spots = RoadSteps.Spots(RoadSteps.Find(world, new GridRect(0, 0, world.Size, world.Size), underPrefab));
        foreach (var spot in spots.OrderByDescending(s => s.Max(t => t.Step)).Take(MaxIssues))
        {
            var (x, z, step) = spot.MaxBy(s => s.Step);
            issues.Add(new(IssueSeverity.Warning,
                $"There is a step of {step:0.0} m across the road. Vehicles can't drive over it. Use the Smooth tool on it.", x, z, Check: "Road steps",
                Subject: WorldPosition(world, x, z), Value: FormattableString.Invariant($"{step:0.0} m"), ValueName: "Step"));
        }
        if (spots.Count > MaxIssues)
            issues.Add(new(IssueSeverity.Info, $"… and {spots.Count - MaxIssues:N0} more road steps.", Check: "Road steps",
                Subject: FormattableString.Invariant($"{spots.Count - MaxIssues:N0} more not listed"), ValueName: "Step"));
    }

    /// <summary>Warns where a chunk's flat water surface hides dry ground from a distance (#525).</summary>
    private static void CheckDistantWater(World world, PrefabLibrary library, List<ValidationIssue> issues)
    {
        var spots = DistantWater.Find(world, library);
        foreach (var (x, z, depth) in spots.OrderByDescending(s => s.Depth).Take(MaxIssues))
            issues.Add(new(IssueSeverity.Warning,
                $"Dry ground is up to {depth:0.0} m below the water's surface seen from a distance. From about 30 m away, the game shows water over it.",
                x, z, Fix: new IssueFix(FixKind.RaiseGround, At: (x, z)), Check: "Dry ground under distant water",
                Subject: WorldPosition(world, x, z), Value: FormattableString.Invariant($"{depth:0.0} m"), ValueName: "Depth"));
        if (spots.Count > MaxIssues)
            issues.Add(new(IssueSeverity.Info, $"… and {spots.Count - MaxIssues:N0} more distant water issues.", Check: "Dry ground under distant water",
                Subject: FormattableString.Invariant($"{spots.Count - MaxIssues:N0} more not listed"), ValueName: "Depth"));
    }

    private static string WorldPosition(World world, int x, int z) =>
        WorldPosition(world.GridToWorld(x), world.GridToWorld(z));

    private static string WorldPosition(int x, int z) => FormattableString.Invariant($"({x}, {z})");

    /// <summary>The share of <paramref name="cells"/> under water, in percent.</summary>
    private static int WetShare(World world, Grid<byte> water, GridRect cells)
    {
        long wet = 0;
        for (int z = cells.Z0; z < cells.Z1; z++)
            for (int x = cells.X0; x < cells.X1; x++)
                if (water[x, z] is > 0 and var w && World.HeightToMetres(world.Height[x, z]) <= w + 0.5f) wet++;
        long area = (long)(cells.X1 - cells.X0) * (cells.Z1 - cells.Z0);
        return area == 0 ? 0 : (int)(wet * 100 / area);
    }

    /// <summary>Pairs of overlapping footprints, found through a coarse bucket grid so large worlds stay fast.</summary>
    private static IEnumerable<((PrefabInstance Prefab, GridRect Cells) A, (PrefabInstance Prefab, GridRect Cells) B)> Overlaps(
        List<(PrefabInstance Prefab, GridRect Cells)> items)
    {
        const int bucket = 64;
        var buckets = new Dictionary<(int, int), List<int>>();
        for (int i = 0; i < items.Count; i++)
        {
            var c = items[i].Cells;
            for (int bz = c.Z0 / bucket; bz <= (c.Z1 - 1) / bucket; bz++)
                for (int bx = c.X0 / bucket; bx <= (c.X1 - 1) / bucket; bx++)
                {
                    if (!buckets.TryGetValue((bx, bz), out var list)) buckets[(bx, bz)] = list = [];
                    list.Add(i);
                }
        }

        var seen = new HashSet<(int, int)>();
        foreach (var list in buckets.Values)
            for (int i = 0; i < list.Count; i++)
                for (int j = i + 1; j < list.Count; j++)
                {
                    var (a, b) = (items[list[i]].Cells, items[list[j]].Cells);
                    if (a.X0 < b.X1 && a.X1 > b.X0 && a.Z0 < b.Z1 && a.Z1 > b.Z0 && seen.Add((list[i], list[j])))
                        yield return (items[list[i]], items[list[j]]);
                }
    }
}
