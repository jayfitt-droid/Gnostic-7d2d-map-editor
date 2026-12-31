using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;
using MapEditor.Core.Outskirts;

namespace MapEditor.Core.Generate;

/// <summary>How many generated items came out, and what happened to the Bridge tool's bridges.</summary>
public sealed record StageChanges(
    int Towns = 0, int Features = 0, int Highways = 0, int Wilderness = 0, int Spawns = 0,
    int BridgesRebuilt = 0, int BridgesDropped = 0)
{
    /// <summary>POI groups of the town sites stage taken down.</summary>
    public int Groups { get; init; }

    /// <summary>Tunnels taken down: those of roads that went, and those in the way of new ground.</summary>
    public int Tunnels { get; init; }

    /// <summary>What stayed because of the Keep areas. A road cut at the edge of one counts here and as taken down.</summary>
    public KeptItems Kept { get; init; } = KeptItems.None;

    /// <summary>The features that stayed because the approach of a tunnel is on their ground. A long river counts as one.</summary>
    public int FeaturesStayed { get; init; }

    /// <summary>The features placed by hand that still wait to be drawn because a tunnel is in their place, counted the same way.</summary>
    public int FeaturesWaiting { get; init; }
}

/// <summary>The stage-specific result and the changes made by the whole edit.</summary>
public sealed record StageRun<T>(T Result, StageChanges Changes, int Added, IReadOnlyList<string> Notes)
{
    public int? Seed { get; init; }
}

/// <summary>The site plan and the towns planned on it.</summary>
public sealed record TownPlanResult(TownSiteResult SitePlan, List<PlannedTown> Towns);

/// <summary>The towns built and the number of feature stamps directly in their way, with those that waited to be drawn again.</summary>
public sealed record TownBuildResult(List<PlannedTown> Towns, int FeaturesInTheWay)
{
    /// <summary>The POI groups placed.</summary>
    public int Groups { get; init; }

    /// <summary>How many POIs repeat in the towns built, each town by itself, or null when the option to avoid that is off.</summary>
    public int? Repeats { get; init; }

    /// <summary>Whole sentences on the POI groups that got no site or could not be placed.</summary>
    public IReadOnlyList<string> GroupNotes { get; init; } = [];

    /// <summary>Whole sentences on the planned towns that a Keep area dropped or made smaller.</summary>
    public IReadOnlyList<string> TownNotes { get; init; } = [];

    /// <summary>The same for those on a feature that stays for a tunnel.</summary>
    public IReadOnlyList<string> FeatureNotes { get; init; } = [];
}

/// <summary>
/// The new ground, its effect on planned town sites, and what else built was taken down for it (prefabs, spawn points
/// and roads the Generate stages did not place). <see cref="SitesCleared"/> counts all sites cleared in a whole-map run
/// or the unbuilt sites dropped in the area and its blend band in an area run. <see cref="StageChanges.Towns"/> counts
/// the built towns taken down. <see cref="SitesUnusable"/> counts the other sites dropped
/// because their ground is now water, mountains or radiation.
/// </summary>
public sealed record TerrainRunResult(TerrainResult Terrain, int SitesCleared, int SitesUnusable, BuiltTakenDown Built)
{
    public BiomeHeightResult? BiomeBands { get; init; }

    /// <summary>Planned POI group sites cleared, counted as <see cref="SitesCleared"/> counts towns.</summary>
    public int GroupSitesCleared { get; init; }
}

/// <summary>
/// Runs one Generate stage inside a caller's edit, including the take-downs it needs and the rebuilding of tool bridges.
/// The caller supplies the session and keeps other edits and saves off the world until it finishes.
/// </summary>
/// <param name="tunnels">The tunnels in the world: stages keep clear of them or take them down with their road or for new ground, and Keep areas need them for what stands on what.</param>
public sealed class GeneratorStages(World world, GeneratorSettings settings, GeneratorData data,
    List<PlacedBridge>? bridges = null, bool bridgeWrecks = true, List<PlacedTunnel>? tunnels = null)
{
    private readonly bool _addOnly;

    // The CLI refuses completed stages before running. Keep its existing treatment of saved plans and placements.
    internal GeneratorStages(World world, GeneratorSettings settings, GeneratorData data, bool addOnly)
        : this(world, settings, data) => _addOnly = addOnly;

    /// <summary>
    /// The Keep areas with what stands in them, for the edit that runs now. Every edit finds it before its first take-down
    /// (<see cref="Begin"/>), and every take-down leaves it alone. Null without Keep areas.
    /// </summary>
    private KeptRegion? _kept;

    /// <summary>The features that stay for a tunnel, for the edit that runs now. New terrain takes them all the same.</summary>
    private TunnelHold? _hold;

    /// <summary>The ground that a terrain run replaces. No tunnel stays there.</summary>
    private GridRect? _newGround;

    // session: null if the edit changes no ground. rebuilds: false if the tool bridges stay up all the time. newGround: the ground
    // that a terrain run replaces.
    // roads: the edit plans, builds or removes roads.
    private void Begin(EditSession? session, bool rebuilds = true, GridRect? newGround = null, bool roads = false)
    {
        _newGround = newGround;
        _hold = null;
        _kept = KeptRegion.Find(world, settings, bridges, data.Prefabs, data.Stamps, rebuilds, newGround, tunnels, forRoads: roads, storedPrefabs: data.StoredPrefabs);
        if (session is not null) StandingGround.EnsureOrder(world, settings, bridges, tunnels, session);
    }

    private void OpenWaysOut(CancellationToken cancel = default)
    {
        if (PlacesIn(_kept?.ForStrips()) is not { } places) return;
        HighwayStage.OpenWaysOut(world, data.Prefabs, ReadRoadTowns(), places, cancel);
        _kept = places.Region;
    }

    // Call it after Begin, and Check at the end of the edit.
    private KeptGuard? Guard(EditSession session) => KeptGuard.Start(world, _kept, session, data.Prefabs);

    // Read it again for every take-down: the one before it replaces entries.
    private StandingGround? Standing(EditSession session) => StandingGround.Find(world, settings, session, _kept);

    // Whether the run takes nothing down. What a Keep area left of a road or POI when it went is still taken down first.
    private bool OnlyAdds => _addOnly && (_kept is not null || !StandingGround.HasOrder(settings));

    private bool Goes(object item) => _kept?.Keeps(item) != true && _hold?.Holds(item) != true;

    private StageChanges WithKept(StageChanges changes) => changes with { Kept = _kept?.Stayed ?? KeptItems.None, FeaturesStayed = _hold?.Stayed ?? 0 };

    private GridRect WholeWorld => new(0, 0, world.Size, world.Size);

    /// <summary>
    /// Generates terrain, in tiles covering the whole map or a selected area. <paramref name="previousMask"/> overrides
    /// the saved <see cref="GeneratorSettings.BiomeMask"/> the run puts back first (#702).
    /// </summary>
    public StageRun<TerrainRunResult> Terrain(EditSession session, TerrainOptions? options = null,
        GridRect? area = null, BiomeMaskRecord? previousMask = null,
        bool buildingWorld = false, IProgress<double>? progress = null, CancellationToken cancel = default)
    {
        options ??= settings.Terrain.Clone();
        GeneratorEditState.Touch(session, settings);
        var region = TerrainStage.RunRegion(area, world.Size);
        Begin(session, newGround: _addOnly ? null : region);
        var guard = Guard(session);
        ClearRoadPlan(session);
        bool highwaysRanEmpty = settings.RanEmpty.Contains(GeneratorStage.Highways);
        int tiles = world.Size / TerrainStage.TileSize;
        GridRect? blendRegion = area is null ? null : region;
        // The stage's own groups come out first, while everything built after them still stands. Groups placed by hand stay.
        int groupsDown = _addOnly ? 0 : TakeDownGroups(blendRegion, session);
        var oldFeatures = _addOnly ? [] : TakingDown(FeatureStage.UnderArea(world, settings.PlacedFeatures, blendRegion));
        var heldFeatures = _addOnly ? [] : FeatureStage.HeldUnderArea(world, settings.PlacedFeatures, blendRegion, oldFeatures).FindAll(Goes);
        var groupGround = LiftForTakeDown(GeneratorStage.Highways, session, takeBridges: true,
            oldFeatures.Concat(heldFeatures).Select(f => f.Reach(world.Size)).Prepend(region));
        var sitesStillLevel = groupGround.StandingSites;
        // An area run takes down the towns in the area and its blend band and drops their sites with the planned ones
        // there: the editor plans no town on the new ground by itself (#348). The question before the run uses the same
        // list.
        List<TownSite> underArea = area is null || _addOnly ? [] : TownSiteStage.UnderNewGround(settings.Sites, region);
        if (_kept is not null)
            foreach (var site in underArea.Where(_kept.Keeps).ToList())
            {
                _kept.Stay(GeneratorStage.TownSites, site);
                underArea.Remove(site);
            }
        // What goes later in this run keeps no level ground when the wilderness and the towns go.
        HashSet<PrefabInstance>? leaving = null;
        if (!_addOnly)
        {
            leaving = TerrainStage.PrefabsOn(world, data.Prefabs, region, _kept).Prefabs;
            leaving.UnionWith(TownSiteStage.PrefabsOf(world, data.Prefabs, [.. (area is null ? settings.Sites : underArea).Where(s => s.Built && Goes(s))], _kept));
        }
        var fill = FillAfterTakeDown(session, sitesStillLevel);
        var (taken, changes) = TakeDownForRun(GeneratorStage.Highways, session, sitesStillLevel, leaving, fillLater: true);
        // A Bridge tool bridge fits the old shores, so new ground takes it down for good; bridges further away are built
        // again as for the other stages (#302). TakeDownAll recorded the list for undo.
        int bridgesDown = 0;
        if (!_addOnly && bridges is not null)
            foreach (var b in taken.Where(b => BridgeTool.Near(b, region, world.Size)).ToList())
            {
                bridges.Remove(b);
                taken.Remove(b);
                bridgesDown++;
            }
        int plannedUnder = underArea.Count(s => !s.Built);
        int towns = _addOnly ? 0 : TakeDownTowns(area is null ? settings.Sites : underArea, blendRegion, session, leaving);
        // Once for the roads and the towns, and before the features go, so that they take the water with them.
        fill();
        // Nothing else built stays on the new ground either: towns from the Town tool or from RWG, POIs and roads placed
        // by hand, spawn points (#302).
        var built = (_addOnly ? new BuiltTakenDown(0, 0, false) : TerrainStage.TakeDownBuilt(world, data.Prefabs, region, session, _kept))
            with { Bridges = bridgesDown };
        if (!_addOnly) OutskirtStage.ForgetGone(world, data.Prefabs, settings.DrawnOutskirts, session);
        // After the towns and prefabs: a loose prefab still in the world keeps its ground (#814). It gets it back on the new
        // terrain, and not before, as the slope around it can reach into the blend band (#820).
        int features = FeatureStage.TakeDown(world, settings.PlacedFeatures, oldFeatures, heldFeatures, data.Stamps, session, data.Prefabs,
            sitesStillLevel, out var holdPrefabs, settings);
        var mode = settings.BiomeMode;
        bool byHeight = mode == TerrainBiomeMode.ByHeight;
        BiomeLayoutSettings? replan = null;
        uint? oneBiome = null;
        if (area is null)
        {
            if (mode == TerrainBiomeMode.OneBiome) oneBiome = settings.OneBiomeColor;
            else if (mode is TerrainBiomeMode.AllBiomes or TerrainBiomeMode.PerIsland)
                replan = settings.EnsureBiomeLayout(data.Biomes);
            else if (mode == TerrainBiomeMode.CurrentLayout && buildingWorld && settings.Biomes is { } saved
                     && !options.Shape.SameLand(saved.PlannedFor) && saved.Shares.Any(share => share.Weight > 0))
                replan = saved;
        }
        int blendWidth = Math.Clamp(settings.BiomeBlendWidth, 0, 256);
        // One biome has no edges to blend, apart from those with the Keep areas.
        bool blendLayout = blendWidth > 0 && (replan is not null || mode is TerrainBiomeMode.AllBiomes or TerrainBiomeMode.PerIsland
            || oneBiome.HasValue && _kept is not null);
        bool blendCurrentStamps = blendWidth > 0 && mode == TerrainBiomeMode.CurrentLayout && replan is null;
        var terrainProgress = (byHeight || blendLayout || blendCurrentStamps) && progress is not null
            ? new TerrainProgress(progress, 0, 0.9) : progress;
        // The new ground meets the ground without the cut roads. Their tails go on top of it.
        var tails = _kept is null ? null : Standing(session)?.LiftTails(region, _kept);
        var result = TerrainStage.Run(world, options, data.Stamps, data.Mixer, area, previousMask ?? settings.BiomeMask, session, terrainProgress,
            cancel, replan, byHeight, oneBiome, mode, settings.SeaLevel, settings.GroundOffset, data.Prefabs, data.StoredPrefabs, groupGround,
            beforeGroups: holdPrefabs, kept: _kept, tails: tails);
        cancel.ThrowIfCancellationRequested();
        changes = RestoreBridges(taken, session, changes with { Features = features, Towns = towns, Groups = groupsDown });

        // An area run keeps the old plan on tiles it did not generate.
        if (area is { } selected && settings.TerrainPlan is { } last && last.Length == result.Plan.Length)
        {
            for (int i = 0; i < last.Length; i++)
                if (!selected.Contains(i % tiles, i / tiles)) result.Plan[i] = last[i];
        }
        if (_kept is not null && settings.TerrainPlan is { } old && old.Length == result.Plan.Length)
            for (int i = 0; i < old.Length; i++)
                if (_kept.HoldsMostOf(new GridRect(i % tiles, i / tiles, i % tiles + 1, i / tiles + 1).Scale(TerrainStage.TileSize))) result.Plan[i] = old[i];

        // Town planning reads the finished biome map, after the bands have been painted.
        GridRect? selectedMetres = area?.Clamp(tiles, tiles).Scale(TerrainStage.TileSize);
        var biomeProgress = progress is null ? null : new TerrainProgress(progress, 0.9, 0.1);
        int biomeSeed = settings.Biomes?.Seed ?? settings.WorldSeed;
        var bands = byHeight ? BiomeHeightStage.Run(world, settings.BiomeBands, data.Stamps, data.Prefabs, AllSites(),
            session, options.Seed, _kept, blendRegion, null, biomeProgress, cancel, settings.SeaLevel, blendWidth, protectTowns: true) : null;
        if (blendLayout || blendCurrentStamps)
        {
            var grid = world.Biomes!.Indices;
            int cell = Math.Max(1, world.Size / grid.Width);
            var cells = BiomeHeightStage.CellsIn(grid, cell, selectedMetres);
            // When the layout is kept, only fresh stamp paint can introduce a new edge.
            // Freeze the stamp cells so a blend patch never becomes a stamp source.
            bool stampsOnly = area is not null || blendCurrentStamps;
            var stampCells = result.Mask.Cells.Where(i => cells.Contains(i % grid.Width, i / grid.Width)).ToHashSet();
            bool AtStamp(int target, int source) => stampCells.Contains(target) || stampCells.Contains(source);
            if (!stampsOnly || stampCells.Count > 0)
            {
                var (protectedCells, _, _) = BiomeHeightStage.ProtectTowns(world, data.Prefabs, AllSites(), grid, cell, cells);
                if (_kept is not null) protectedCells = _kept.WithBiomeCells(protectedCells, grid);
                BiomeBlend.Apply(grid, (float)blendWidth / cell, 1, biomeSeed, session, cells, protectedCells, cell,
                    biomeProgress, cancel, (i, source, old, set) =>
                    {
                        if (AtStamp(i, source)) result.Mask.Note(i, old, set);
                    }, canMix: stampsOnly ? AtStamp : null);
            }
            biomeProgress?.Report(1);
        }
        int cleared = 0, unusable = 0;
        if (!_addOnly && settings.Sites.Count > 0)
        {
            cancel.ThrowIfCancellationRequested();
            var cells = KeepOffGroups(TownCells.Build(world, data.Biomes, data.Prefabs, result.Plan, settings.Towns.CrossBorders, tunnels), []);
            var kept = settings.Sites.Where(s => !underArea.Contains(s)).ToList();
            cancel.ThrowIfCancellationRequested();
            (cleared, unusable) = TownSiteStage.DropForNewGround(kept, cells, area is null);
            cleared += plannedUnder;
            if (kept.Count != settings.Sites.Count) ReplaceSites(kept, session);
        }
        int groupSites = 0;
        if (!_addOnly && settings.GroupSites.Count > 0)
        {
            var gone = area is null ? settings.GroupSites : GroupSitesUnder(region);
            groupSites = gone.Count;
            settings.GroupSites = [.. settings.GroupSites.Except(gone)];
        }
        cancel.ThrowIfCancellationRequested();
        settings.TerrainPlan = result.Plan;
        settings.BiomeMask = result.Mask.Count > 0 ? result.Mask : null;
        if (area is null) settings.GeneratedLand = options.Shape.Clone();
        SetCompletion(GeneratorStage.Terrain);
        if (buildingWorld)
            foreach (var stage in GeneratorRunner.Order.Skip(1)) ClearCompletion(stage);
        // New ground on the whole map makes a features run out of date, also one that placed nothing.
        if ((features > 0 || area is null) && !HasFeaturesOutside()) ClearCompletion(GeneratorStage.Features);
        // The same goes for the towns: those in the Keep areas are not the ones for the new ground.
        if (towns + cleared + unusable + groupsDown + groupSites > 0 && !HasTownsOutside()
            || area is null && _kept is not null && !_addOnly) ClearCompletion(GeneratorStage.TownSites);
        if (settings.RanEmpty.Contains(GeneratorStage.TownSites)) ClearCompletion(GeneratorStage.TownSites);
        if (result.BiomesPlanned && replan is not null) replan.PlannedFor = options.Shape.Clone();
        if (!buildingWorld) RestoreEmptyHighwaysWithoutTowns(highwaysRanEmpty);
        StandingGround.ForgetOrder(settings, session);
        guard?.Check();
        return new(new(result, cleared, unusable, built) { BiomeBands = bands, GroupSitesCleared = groupSites }, WithKept(changes), result.Stamps, []);
    }

    /// <summary>
    /// What a terrain run on <paramref name="area"/>, or on the whole map for null, takes down, for the question before it. What stays
    /// because of the Keep areas isn't in it.
    /// </summary>
    /// <param name="library">All the prefabs the editor knows, also those that Generate doesn't use.</param>
    public TerrainRunQuestionInput WhatTerrainClears(PrefabLibrary library, GridRect? area, bool buildsWorld = false)
    {
        // Nothing built stays on new ground: POIs and towns from other tools, roads and spawn points come down too (#302).
        var region = TerrainStage.RunRegion(area, world.Size);
        // As the run finds it.
        var kept = KeptRegion.Find(world, settings, bridges, data.Prefabs, data.Stamps, rebuilds: true, region, tunnels, storedPrefabs: data.StoredPrefabs);
        bool Goes(object item) => kept?.Keeps(item) != true;
        // The same sites as the run takes down or drops (#321).
        var areaSites = area is null ? null : TownSiteStage.UnderNewGround(settings.Sites, region).FindAll(Goes);
        // The stage's own groups come down with the towns; groups placed by hand stay.
        var groups = TownOutput.GroupsUnder(world, library, area is null ? null : region);
        var tunnelList = tunnels ?? [];
        var roads = RoadsOf(settings, highways: true);
        return new(world.Name, settings.Sites.Count(s => s.Built && Goes(s)), area is null && settings.Sites.Any(s => !s.Built), areaSites,
            HasFeatures: settings.PlacedFeatures.Any(f => f.Drawn && Goes(f)),
            HasRoads: settings.PlacedRoads.Any(r => RoadGoes(r, kept)),
            HasWild: settings.PlacedWilderness.Any(p => PoiGoes(p, kept)),
            // A run takes down all the Spawn points stage's spawn points, also outside the area (#321).
            SpawnsLater: area is not null && (kept is null ? settings.PlacedSpawns.Count > 0
                : SpawnsGo(kept)),
            HasOther: TerrainStage.HasBuilt(world, library, region, kept) || (bridges ?? []).Any(b => Goes(b) && BridgeTool.Near(b, region, world.Size)),
            HasGroups: world.Prefabs.Any(p => p.Group is { } placed && !groups.Contains(placed)))
        {
            BuildsWorld = buildsWorld, HasKeepAreas = kept is not null, BuiltGroups = groups.Count(Goes),
            PlannedGroups = area is null ? settings.GroupSites.Count : GroupSitesUnder(region).Count,
            HasTunnels = tunnelList.Any(t => Goes(t) && (TunnelTakeDown.RunsThrough(t, roads, world.Size) || TunnelTakeDown.Touches(t, region))),
        };
    }

    // Whether a run takes some of these down, and not only what the Keep areas leave.
    private static bool RoadGoes(HighwayRoad road, KeptRegion? kept) => kept is null || !kept.Keeps(road) && !kept.HoldsLine(road.Points);

    private static bool PoiGoes(WildernessPoi poi, KeptRegion? kept) =>
        poi.Drawn && (kept is null || poi.Prefabs.Count > 0 && !kept.Keeps(poi) || poi.Road is { } road && RoadGoes(road, kept));

    private bool SpawnsGo(KeptRegion? kept) =>
        settings.PlacedSpawns.Any(p => kept?.Contains(world, new SpawnPoint { X = p.X, Z = p.Z }) != true);

    /// <summary>
    /// The built towns and the stage's POI groups that a new town plan takes down, and whether it takes down generated features, roads,
    /// POIs or spawn points too. What stays in the Keep areas isn't in it.
    /// </summary>
    public (int Towns, int Groups, bool Others) TownsToTakeDown()
    {
        var kept = KeptNow();
        var hold = HoldNow(kept);
        return (settings.Sites.Count(s => s.Built && kept?.Keeps(s) != true), TownOutput.Groups(world).Count(g => kept?.Keeps(g) != true),
            settings.PlacedFeatures.Any(f => f.Drawn && !f.ByHand && kept?.Keeps(f) != true && hold?.Holds(f) != true)
            || settings.PlacedRoads.Any(r => RoadGoes(r, kept)) || settings.PlacedWilderness.Any(p => PoiGoes(p, kept)) || SpawnsGo(kept));
    }

    internal sealed class TerrainProgress(IProgress<double> progress, double start, double span) : IProgress<double>
    {
        public void Report(double value) => progress.Report(start + span * value);
    }

    /// <summary>
    /// Paints the selected biomes onto the current ground. The caller owns the working copy of the mountain mask.
    /// </summary>
    public BiomeHeightResult RepaintBiomes(EditSession session, BiomeMaskRecord? mask = null,
        IProgress<double>? progress = null, CancellationToken cancel = default)
    {
        var mode = settings.BiomeMode;
        int blendWidth = Math.Clamp(settings.BiomeBlendWidth, 0, 256);
        if (mode == TerrainBiomeMode.CurrentLayout) return new(0, 0, 0);
        Begin(null, rebuilds: false);
        var guard = Guard(session);
        if (mode == TerrainBiomeMode.ByHeight)
        {
            var bands = BiomeHeightStage.Run(world, settings.BiomeBands, data.Stamps, data.Prefabs, AllSites(),
                session, settings.Terrain.Seed, _kept, null, mask, progress, cancel, settings.SeaLevel,
                blendWidth, protectTowns: !settings.RepaintUnderTowns);
            guard?.Check();
            return bands;
        }

        cancel.ThrowIfCancellationRequested();
        GeneratorEditState.Touch(session, settings);
        var layout = mode == TerrainBiomeMode.OneBiome ? null : settings.EnsureBiomeLayout(data.Biomes);
        var layer = world.Biomes ?? throw new EditRefusedException("This world has no biome map. Paint biomes first.");
        var grid = layer.Indices;
        int cell = Math.Max(1, world.Size / grid.Width);
        var cells = BiomeHeightStage.CellsIn(grid, cell, null);
        var (protectedCells, towns, townArea) = settings.RepaintUnderTowns ? default
            : BiomeHeightStage.ProtectTowns(world, data.Prefabs, AllSites(), grid, cell, cells);
        var townBiomes = settings.RepaintUnderTowns
            ? BiomeHeightStage.CaptureTownBiomes(world, data.Prefabs, AllSites(), layer, cell, cancel) : [];
        if (_kept is not null) protectedCells = _kept.WithBiomeCells(protectedCells, grid);
        var shape = settings.GeneratedLand ?? settings.Terrain.Shape;
        var plan = layout is null ? null : TerrainBiomeStage.PlanFor(layout, mode, shape.Kind);
        var land = plan is null ? null : LandShapes.Build(world.Size, shape);
        // One biome has no edges to blend, apart from those with the Keep areas.
        bool blend = (layout is not null || _kept is not null) && blendWidth >= cell;
        var before = blend ? (byte[])grid.Data.Clone() : null;
        var paintProgress = blend && progress is not null ? new TerrainProgress(progress, 0, 0.8) : progress;
        int changed = TerrainBiomeStage.Paint(world, session, plan, settings.OneBiomeColor, layout?.Seed ?? 0,
            data.Stamps, land, protectedCells, mask, paintProgress, cancel);
        if (before is not null)
        {
            BiomeBlend.Apply(grid, (float)blendWidth / cell, 1, layout?.Seed ?? settings.WorldSeed, session, protectedCells: protectedCells,
                cellSize: cell, progress: progress is null ? null : new TerrainProgress(progress, 0.8, 0.2), cancel: cancel);
            changed = TerrainBiomeStage.CountChanged(grid, before, cells);
        }
        if (layout is not null) layout.PlannedFor = shape.Clone();
        guard?.Check();
        return new(changed, towns, townArea, BiomeHeightStage.CountChangedTowns(layer, townBiomes, cancel));
    }

    /// <summary>
    /// Picks new sites around the ones kept, first for the POI groups, and plans the towns, all without editing the world.
    /// </summary>
    public TownPlanResult PlanTownSites(TownCells cells, TownSiteOptions options, IReadOnlyList<TownSite> keep,
        CancellationToken cancel = default)
    {
        var kept = KeptNow();
        return PlanTownSites(cells, options, keep, kept, HoldNow(kept), cancel);
    }

    private TownPlanResult PlanTownSites(TownCells cells, TownSiteOptions options, IReadOnlyList<TownSite> keep, KeptRegion? kept,
        TunnelHold? hold, CancellationToken cancel)
    {
        cells = hold?.KeepClear(cells) ?? cells;
        var groups = PlanGroups(options, keep, kept, hold, cancel);
        var plan = TownSiteStage.Plan(KeepOffGroups(cells, groups.Sites).KeepClear(kept), data.Mixer, options, keep, cancel)
            with { GroupSites = groups.Sites, GroupNotes = groups.Notes };
        var towns = PlanTowns(cells, plan.Sites, options, groups.Sites, kept, cancel);
        // These sites are new, or copies.
        towns.ForEach(t => t.SaveReserve());
        return new(plan, towns);
    }

    /// <summary>The Keep areas for a plan that is made outside an edit. <see cref="_kept"/> is that of the last edit.</summary>
    private KeptRegion? KeptNow() => KeptRegion.Find(world, settings, bridges, data.Prefabs, data.Stamps, rebuilds: true, tunnels: tunnels, storedPrefabs: data.StoredPrefabs);

    /// <summary>
    /// The features that stay for a tunnel. A tunnel that goes with its generated road holds nothing, unless <paramref name="roadsStay"/>.
    /// </summary>
    private TunnelHold? HoldNow(KeptRegion? kept, bool roadsStay = false)
    {
        if (tunnels is not { Count: > 0 } || !settings.PlacedFeatures.Any(f => f.Drawn)) return null;
        var roads = roadsStay ? [] : RoadsOf(settings, highways: true);
        return TunnelHold.Find(world, settings.PlacedFeatures, data.Stamps,
            tunnels.FindAll(t => kept?.Keeps(t) == true || !TunnelTakeDown.RunsThrough(t, roads, world.Size)));
    }

    private KeptPlaces? PlacesIn(KeptRegion? kept, KeptRegion? forPois = null) =>
        kept is null ? null : new(kept, settings.PlacedRoads, settings.PlacedWilderness, forPois);

    /// <summary>The towns, and after them the kept roads that lead to them or end at a Keep area.</summary>
    private List<HighwayStage.Town> TownsAndKeptRoads(KeptRegion? kept) => HighwayStage.WithKeptRoads(world, data.Prefabs, ReadRoadTowns(), PlacesIn(kept));

    private GroupSiteStage.Result PlanGroups(TownSiteOptions options, IReadOnlyList<TownSite> keep, KeptRegion? kept, TunnelHold? hold, CancellationToken cancel) =>
        GroupSiteStage.Plan(world, data, options, settings.TerrainPlan, WithDrawnTowns(keep), bridges, settings.PlacedRoads,
            settings.PlacedFeatures.Where(f => f.Drawn && (f.ByHand || hold?.Holds(f) == true)), tunnels, kept, cancel);

    /// <summary>The planned POI groups whose site reaches into <paramref name="region"/>, which a terrain run there drops.</summary>
    public List<GroupSite> GroupSitesUnder(GridRect region) =>
        [.. settings.GroupSites.Where(s => GroupSiteStage.Areas(s, FindGroup(s)).Any(r => GroupGroundEdit.Overlaps(r, region)))];

    private PoiGroup? FindGroup(GroupSite site) => PoiGroupRequest.Find(site.Key, data.Groups);

    /// <summary>The cells with the gap round the planned group sites, and round the groups the stage has placed, unusable for towns.</summary>
    private TownCells KeepOffGroups(TownCells cells, IReadOnlyList<GroupSite> planned)
    {
        var sites = new List<(IEnumerable<GridRect>, int)>();
        foreach (var site in planned)
        {
            var group = FindGroup(site);
            sites.Add((GroupSiteStage.Areas(site, group), GroupSiteStage.GapCells(group?.File.Rules)));
        }
        foreach (var placed in world.Prefabs.Where(p => p.Group?.Stage is not null).GroupBy(p => p.Group!))
            sites.Add((PlacedGroupSites.For(world, data.Prefabs, placed).Areas,
                GroupSiteStage.GapCells(PoiGroupRequest.Find(placed.Key.Stage!.Key, data.Groups)?.File.Rules)));
        sites.AddRange(DrawnOutskirts().Select(o => ((IEnumerable<GridRect>)[o.Area], 1)));
        return cells.KeepClear(sites);
    }

    /// <summary>The outskirts drawn with the Town tool whose town still stands: it can be deleted by hand.</summary>
    private List<TownOutskirts> DrawnOutskirts() => OutskirtStage.Standing(world, data.Prefabs, settings.DrawnOutskirts);

    /// <summary>
    /// The towns for the stages that build round them: the sites, and the organic towns drawn with the Town tool, whose
    /// outskirts are theirs to keep clear just the same.
    /// </summary>
    public List<TownSite> AllSites() => WithDrawnTowns(settings.Sites);

    private List<TownSite> WithDrawnTowns(IEnumerable<TownSite> sites) =>
        [.. sites, .. DrawnOutskirts().Select(o => new TownSite { Built = true, Outskirts = o, Land = [.. TownCells.Touched([o.Area]).Select(c => new[] { c.Cx, c.Cz })] })];

    private int TakeDownGroups(GridRect? region, EditSession session)
    {
        var groups = TownOutput.GroupsUnder(world, data.Prefabs, region);
        if (_kept is not null)
            foreach (var group in groups.Where(_kept.Keeps)) _kept.Stay(group);
        return TownOutput.TakeDownGroups(world, data.Prefabs, groups.FindAll(Goes), session, bridges, settings, _kept, tunnels);
    }

    /// <summary>These features without the ones that stay.</summary>
    private List<Feature> TakingDown(List<Feature> features)
    {
        foreach (var f in features)
            if (_kept?.Keeps(f) == true) _kept.Stay(GeneratorStage.Features, f);
            else if (_hold?.Holds(f) == true) _hold.Stay(f);
        return features.FindAll(Goes);
    }

    /// <summary>Saves the planned sites and their seed as an edit without changing the ground.</summary>
    public void ApplyTownPlan(EditSession session, TownSiteResult plan, int seed)
    {
        GeneratorEditState.Touch(session, settings);
        settings.Towns.Seed = seed;
        ReplaceSites(plan.Sites, session);
        settings.GroupSites = [.. plan.GroupSites];
        TownSiteStage.MarkBuilt(world, data.Prefabs, settings.Sites);
        UpdateTownPlanCompletion();
    }

    /// <summary>Drops the planned sites that aren't built yet as an edit. Built towns and groups stay.</summary>
    public void ClearTownPlan(EditSession session)
    {
        GeneratorEditState.Touch(session, settings);
        ReplaceSites([.. settings.Sites.Where(s => s.Built)], session);
        settings.GroupSites = [];
    }

    /// <summary>Plans a preview on the given sites, beside the saved group sites, against the current world. The sites are not changed.</summary>
    public List<PlannedTown> PlanTowns(TownCells cells, IReadOnlyList<TownSite> sites, TownSiteOptions options,
        CancellationToken cancel = default)
    {
        var kept = KeptNow();
        return PlanTowns(HoldNow(kept)?.KeepClear(cells) ?? cells, sites, options, settings.GroupSites, kept, cancel);
    }

    private List<PlannedTown> PlanTowns(TownCells cells, IReadOnlyList<TownSite> sites, TownSiteOptions options,
        IReadOnlyList<GroupSite> groups, KeptRegion? kept, CancellationToken cancel) =>
        TownSiteStage.PlanTowns(world, data.Prefabs, data.Mixer, data.Biomes, KeepOffGroups(cells, groups).KeepClear(kept), sites, cancel, options.Traders,
            GroupMembers(groups), tunnels, options.AvoidRepeats);

    private List<PrefabInstance> GroupMembers(IReadOnlyList<GroupSite> groups) =>
        [.. groups.SelectMany(s => FindGroup(s) is { } group ? GroupSiteStage.Members(world, s, group) : [])];

    /// <summary>
    /// The POIs that get a steep bank when the planned <paramref name="towns"/> are built, for the world as it is now (#1082). Building
    /// takes the generated POIs down first, and leaves out a tile that a POI is on. Call it while nothing edits the world.
    /// </summary>
    public IReadOnlyList<PoiBesideTown> PoisTooClose(IReadOnlyList<PlannedTown> towns) => towns.Count == 0 ? []
        : PoisBesideTown.TooClose(world, data.Prefabs, towns.Select(t => t.Plan), GoingBeside(towns), tilesYield: true);

    /// <summary>The prefabs of the wilderness and the highways that a build of the towns takes down first.</summary>
    private HashSet<PrefabInstance> GoingBeforeTowns(KeptRegion? kept) =>
        [.. PlacedPrefab.FindMatches(world.Prefabs, PrefabsToGo(GeneratorStage.Highways, kept)).Select(m => m.Prefab)];

    /// <summary>The same, right only near the planned towns: the Keep areas take long to read, and most often nothing generated is there.</summary>
    private HashSet<PrefabInstance> GoingBeside(IReadOnlyList<PlannedTown> towns)
    {
        var generated = GoingBeforeTowns(kept: null);
        if (settings.KeepAreas.Count == 0) return generated;
        var reach = towns.Where(t => t.Plan.Tiles.Count > 0).Select(t => TunnelBuffer.Expand(t.Plan.Bounds, t.Plan.Blend)).ToList();
        return generated.Any(p => reach.Any(r => GroupGroundEdit.Overlaps(r, PrefabPlacer.Footprint(world, p, data.Prefabs))))
            ? GoingBeforeTowns(KeptNow()) : generated;
    }

    /// <summary>
    /// A draft of the outskirts of the organic towns among <paramref name="towns"/>, planned but not built yet, or null when
    /// there are none. Reads the world, so call it while nothing edits that.
    /// </summary>
    public TownsDraft? DraftOutskirts(IReadOnlyList<PlannedTown> towns)
    {
        if (!towns.Any(TownsDraft.HasOutskirts)) return null;
        var kept = KeptNow();
        var hold = HoldNow(kept);
        return new TownsDraft(world, data, towns, GroupMembers(settings.GroupSites), RoomFor(towns, kept),
            kept is null && hold is null ? null : (cx, cz) => (kept is null || TownCells.ClearOf(kept, cx, cz)) && hold?.IsOn(cx, cz) != true,
            GoingBeforeTowns(kept));
    }

    /// <summary>
    /// What the outskirts of these towns keep off: the tunnels, and the Keep areas with the tails of the cut roads. Their land is clear
    /// of those, but a main street can leave the land for the edge of the box round it.
    /// </summary>
    private TunnelRoom RoomFor(IEnumerable<PlannedTown> towns, KeptRegion? kept)
    {
        var room = TunnelRoom.Of(tunnels);
        if (kept is null) return room;
        const int near = StandingGround.TailLength + 2 * TownSiteStage.Cell;
        var areas = towns.Where(TownsDraft.HasOutskirts)
            .SelectMany(t => kept.Squares(TunnelBuffer.Expand(t.Site.Bounds.Union(t.Plan.Bounds), near))).Distinct().ToList();
        return areas.Count == 0 ? room
            : new([.. room.Buffer, .. areas.Select(r => TunnelBuffer.Expand(r, StandingGround.TailLength))], [.. room.Ground, .. areas]);
    }

    /// <summary>Whether a town re-roll would take generated output out of the world.</summary>
    public static bool TownRerollNeedsTakeDown(GeneratorSettings settings, World world) =>
        TownOutput.HasBuilt(settings, world)
        || settings.PlacedFeatures.Any(f => f.Drawn && !f.ByHand)
        || settings.PlacedRoads.Count > 0
        || settings.PlacedWilderness.Any(p => p.Drawn)
        || settings.PlacedSpawns.Count > 0;

    /// <summary>Takes down built towns and the stage's POI groups, generated features and later stages, then plans new towns.</summary>
    public StageRun<TownPlanResult> ReplanTowns(EditSession session, CancellationToken cancel = default)
    {
        GeneratorEditState.Touch(session, settings);
        ClearRoadPlan(session);
        Begin(session);
        var guard = Guard(session);
        var options = settings.Towns.Clone();
        bool highwaysRanEmpty = settings.RanEmpty.Contains(GeneratorStage.Highways);
        _hold = HoldNow(_kept);
        int groupsDown = TakeDownGroups(null, session);
        var gone = TakingDown(FeatureStage.WithChains(settings.PlacedFeatures, settings.PlacedFeatures.Where(f => !f.ByHand)));
        var groups = LiftForTakeDown(GeneratorStage.Highways, session, takeBridges: true, FeatureAreas(gone));
        var protection = groups.StandingSites;
        var fill = FillAfterTakeDown(session, protection);
        var (taken, changes) = TakeDownForRun(GeneratorStage.Highways, session, protection,
            TownSiteStage.PrefabsOf(world, data.Prefabs, [.. settings.Sites.Where(s => s.Built && Goes(s))], _kept), fillLater: true);
        // The towns go before the features, or their prefabs would keep the ground under them (#814).
        int towns = TakeDownTowns(settings.Sites, null, session);
        // Once for the roads and the towns (#952). A feature that goes takes its water with it.
        fill();
        // Features placed by hand stay.
        int features = RemoveFeatures(session, gone, protection);
        // New towns make a features run out of date, also one that placed nothing.
        if (!HasFeaturesOutside()) ClearCompletion(GeneratorStage.Features);
        groups.LevelAgain(session);
        changes = RestoreBridges(taken, session, changes with { Towns = towns, Features = features, Groups = groupsDown });
        // Plan on the ground as it is now, with the bridges back and without the towns that came down.
        var cells = TownCells.Build(world, data.Biomes, data.Prefabs, settings.TerrainPlan, options.CrossBorders, tunnels);
        // A built town in a Keep area stays, and counts as one of the towns asked for.
        var result = PlanTownSites(cells, options, [.. settings.Sites.Where(s => s.Built)], _kept, _hold, cancel);
        ReplaceSites(result.SitePlan.Sites, session);
        settings.GroupSites = [.. result.SitePlan.GroupSites];
        TownSiteStage.MarkBuilt(world, data.Prefabs, settings.Sites);
        UpdateTownPlanCompletion();
        RestoreEmptyHighwaysWithoutTowns(highwaysRanEmpty);
        StandingGround.ForgetOrder(settings, session);
        guard?.Check();
        return new(result, WithKept(changes), result.Towns.Count, result.SitePlan.Shortfalls);
    }

    /// <summary>Builds the editor's planned POI groups and towns, using the town cells from before the take-down.</summary>
    public StageRun<TownBuildResult> Towns(EditSession session, TownCells? cells = null, CancellationToken cancel = default)
    {
        var options = settings.Towns.Clone();
        GeneratorEditState.Touch(session, settings);
        ClearRoadPlan(session);
        Begin(session);
        var guard = Guard(session);
        _hold = _addOnly ? null : HoldNow(_kept);
        cells ??= TownCells.Build(world, data.Biomes, data.Prefabs, settings.TerrainPlan, options.CrossBorders, tunnels);
        cells = _hold?.KeepClear(cells) ?? cells;
        List<string> notes = [], groupNotes = [], townNotes = [], featureNotes = [];
        if (_addOnly)
        {
            var keep = settings.Sites.Where(s => s.Built).ToList();
            var planned = PlanGroups(options, keep, _kept, _hold, cancel);
            settings.GroupSites = planned.Sites;
            groupNotes = planned.Notes;
            var plan = TownSiteStage.Plan(KeepOffGroups(cells, planned.Sites).KeepClear(_kept), data.Mixer, options, keep, cancel);
            ReplaceSites(plan.Sites, session);
            TownSiteStage.MarkBuilt(world, data.Prefabs, settings.Sites);
            notes = plan.Shortfalls;
        }
        var sites = settings.Sites.Where(s => !s.Built).ToList();
        bool highwaysRanEmpty = settings.RanEmpty.Contains(GeneratorStage.Highways);
        var groups = LiftForTakeDown(GeneratorStage.Highways, session, takeBridges: true);
        var (taken, changes) = TakeDownForRun(GeneratorStage.Highways, session, groups.StandingSites);
        // Building saves the reserved cells and trims the core to the cells used.
        if (sites.Count > 0) session.TouchList(settings.Sites, s => s.Clone(), GridRect.Empty);
        if (_kept is not null) townNotes.AddRange(TrimSites(sites, (cx, cz) => TownCells.ClearOf(_kept, cx, cz), GenerateSettingsText.TownsNearKeepAreas));
        if (_hold is not null) featureNotes.AddRange(TrimSites(sites, (cx, cz) => !_hold.IsOn(cx, cz), GenerateSettingsText.TownsOnFeaturesThatStay));
        int featuresInTheWay = 0, featuresOut = 0;
        var groupSites = settings.GroupSites;
        // A site that a Keep area or a feature that stays now rules out takes no feature out.
        var groupCells = TownCells.Touched(groupSites.Select(s => GroupSiteStage.Areas(s, FindGroup(s)).ToList())
            .Where(areas => !GroupSiteStage.NearKept(_kept, areas) && _hold?.IsOn(areas) != true).SelectMany(areas => areas));
        // Features in the way come out before planning, so each town is planned on the ground as it was before them
        // and gets flat ground at that level.
        bool TakeOutFeatures(IEnumerable<PlannedTown> towns)
        {
            var townCells = sites.SelectMany(s => s.AllCells).Concat(towns.SelectMany(t => t.Plan.Tiles).Select(t => (t.Cx, t.Cz))).Concat(groupCells).ToHashSet();
            var gone = TakingDown(FeatureStage.WithChains(settings.PlacedFeatures, settings.PlacedFeatures.Where(f => f.Drawn && f.Holds(townCells))));
            var inTheWay = gone.Where(f => f.Drawn && f.Holds(townCells)).ToList();
            featuresInTheWay += inTheWay.Count;
            groups = groups.LiftMore(session, FeatureAreas(gone));
            featuresOut += RemoveFeatures(session, gone, groups.StandingSites);
            return inTheWay.Count > 0;
        }
        if (!_addOnly) TakeOutFeatures([]);
        // A group that no longer fits doesn't keep a trader or a place from the towns.
        List<string> skipped = [];
        var ready = CheckGroups(groupSites, skipped);
        var towns = PlanTowns(cells, sites, options, ready, _kept, cancel);
        // Outskirts and gateways can take cells past the saved ones. A feature there comes out too, and the towns are
        // planned again on the ground without it.
        while (!_addOnly && TakeOutFeatures(towns))
        {
            skipped.Clear();
            ready = CheckGroups(groupSites, skipped);
            towns = PlanTowns(cells, sites, options, ready, _kept, cancel);
        }
        if (!_addOnly) changes = changes with { Features = featuresOut };
        groups.LevelAgain(session);
        groupNotes.AddRange(skipped);
        int placed = PlaceGroups(ready, groupNotes, session, cancel);
        TownSiteStage.Build(world, data.Prefabs, towns, session, cancel);
        var outskirts = BuildOutskirts(towns, session, cancel);
        int? repeats = options.AvoidRepeats ? towns.Sum(t => t.Plan.CountRepeats(data.Prefabs, outskirts.GetValueOrDefault(t.Plan))) : null;
        // Features that wait to be drawn again change no ground, so they go last, when the cells in use are known. One on a
        // POI group can stay: it waits until the group is gone.
        if (!_addOnly)
            featuresInTheWay += FeatureStage.DropWaiting(settings.PlacedFeatures, sites.Where(s => s.Built).SelectMany(s => s.AllCells).ToHashSet(), session);
        changes = RestoreBridges(taken, session, changes);
        if (featuresOut > 0 && !HasFeaturesOutside()) ClearCompletion(GeneratorStage.Features);
        settings.GroupSites = [];
        // Groups alone can all be skipped, and then the stage has placed nothing.
        SetCompletion(GeneratorStage.TownSites, groupNotes.Count + townNotes.Count + featureNotes.Count == 0 || TownOutput.HasBuilt(settings, world));
        RestoreEmptyHighwaysWithoutTowns(highwaysRanEmpty);
        guard?.Check();
        return new(new(towns, featuresInTheWay) { Groups = placed, Repeats = repeats, GroupNotes = groupNotes, TownNotes = townNotes, FeatureNotes = featureNotes }, WithKept(changes), towns.Count, notes);
    }

    /// <summary>
    /// Takes the cells that are not <paramref name="clear"/> from sites planned before a Keep area or tunnel was there, and drops a site without
    /// any cells left. Returns whole sentences on them.
    /// </summary>
    private IEnumerable<string> TrimSites(List<TownSite> sites, Func<int, int, bool> clear, Func<int, int, IEnumerable<string>> notes)
    {
        int skipped = 0, smaller = 0;
        foreach (var site in sites.ToList())
        {
            int cells = site.Cells.Count + (site.Land?.Count ?? 0);
            site.Land?.RemoveAll(c => !clear(c[0], c[1]));
            site.Reserve.RemoveAll(c => !clear(c[0], c[1]));
            // The last cells of a town that goes stay in its list, as the site goes with them.
            if (site.Core.Any(c => clear(c.Cx, c.Cz))) site.Cells.RemoveAll(c => !clear(c[0], c[1]));
            else
            {
                sites.Remove(site);
                settings.Sites.Remove(site);
                skipped++;
                continue;
            }
            if (site.Cells.Count + (site.Land?.Count ?? 0) < cells) smaller++;
        }
        return notes(skipped, smaller);
    }

    /// <summary>Builds the outskirts of the organic towns, once every core stands, so their POIs count all the others. Returns them by town.</summary>
    private Dictionary<TownPlan, OutskirtPlan> BuildOutskirts(IReadOnlyList<PlannedTown> towns, EditSession session, CancellationToken cancel)
    {
        var orders = StandingGround.CountFrom(settings, session);
        var room = RoomFor(towns, _kept);
        var outskirts = new Dictionary<TownPlan, OutskirtPlan>();
        foreach (var (site, plan) in towns.Where(TownsDraft.HasOutskirts))
        {
            cancel.ThrowIfCancellationRequested();
            if (OutskirtStage.Build(world, data.Prefabs, data.Mixer, data.Biomes, plan.Township, site.Seed, [.. plan.Tiles.Select(t => t.Cells)],
                    TownsDraft.LandOf(site), [], session, room, plan.AvoidRepeats) is not { } built) continue;
            built.Built.BuildOrder = orders.Next();
            site.Outskirts = built.Built;
            plan.PoiCount += built.Plan.Lots.Count;
            outskirts.Add(plan, built.Plan);
        }
        return outskirts;
    }

    // The tool bridges are down here but still listed, so their ground must not count as standing.
    private PoiGroupPlacer GroupPlacer() => new(world, data.Prefabs, data.StoredPrefabs, new BridgeOwners([], settings.PlacedRoads),
        settings.PlacedWilderness, tunnels) { Kept = _kept };

    /// <summary>The planned group sites that still work. Adds a sentence to <paramref name="notes"/> for each other one.</summary>
    private List<GroupSite> CheckGroups(IReadOnlyList<GroupSite> sites, List<string> notes)
    {
        var ready = new List<GroupSite>();
        if (sites.Count == 0) return ready;
        var placer = GroupPlacer();
        foreach (var site in sites)
            if (FindGroup(site) is not { } group) notes.Add(GenerateSettingsText.GroupNotInstalled(site.Name));
            else if (group.Width == 0) notes.Add(GenerateSettingsText.GroupPiecesMissing(site.Name));
            else if (_hold?.IsOn(GroupSiteStage.Areas(site, group)) == true)
                notes.Add(GenerateSettingsText.GroupSkipped(site.Name, GenerateSettingsText.SiteOnFeatureThatStays));
            else if (GroupSiteStage.Problem(world, placer, site, group, data, settings.Towns.CrossBorders, bridges, tunnels, _kept) is { } problem)
                notes.Add(GenerateSettingsText.GroupSkipped(site.Name, problem));
            else ready.Add(site);
        return ready;
    }

    private int PlaceGroups(IReadOnlyList<GroupSite> sites, List<string> notes, EditSession session, CancellationToken cancel)
    {
        int placed = 0;
        foreach (var site in sites)
        {
            cancel.ThrowIfCancellationRequested();
            // One at a time, so a group that now covers the next site makes that one step back.
            if (CheckGroups([site], notes) is not [_]) continue;
            GroupPlacer().Place(FindGroup(site)!, site.X, site.Z, site.Turn, session, stage: new PoiGroupOrigin(site.Key, site.Turn));
            placed++;
        }
        return placed;
    }

    /// <summary>Presses in the features again, keeping features placed by hand.</summary>
    public StageRun<FeatureResult> Features(EditSession session, IProgress<double>? progress = null,
        CancellationToken cancel = default)
    {
        GeneratorEditState.Touch(session, settings);
        ClearRoadPlan(session);
        Begin(session);
        var guard = Guard(session);
        _hold = HoldNow(_kept);
        bool highwaysRanEmpty = settings.RanEmpty.Contains(GeneratorStage.Highways);
        var featureAreas = settings.PlacedFeatures.Where(f => !f.ByHand && f.Drawn && Goes(f)).Select(f => f.Reach(world.Size));
        var groups = LiftForTakeDown(GeneratorStage.Highways, session, takeBridges: true, featureAreas);
        var (taken, changes) = TakeDownForRun(GeneratorStage.Highways, session, groups.StandingSites);
        var result = FeatureStage.Run(world, settings.Features.Clone(), settings.PlacedFeatures, data.Stamps, data.Mixer,
            data.Prefabs, AllSites(), settings.TerrainPlan, settings.Terrain.BaseHeight, session, progress, cancel,
            settings.GroundOffset, groups, settings, _kept, _hold, tunnels);
        changes = RestoreBridges(taken, session, changes with { Features = result.Removed, FeaturesWaiting = result.WaitingForTunnels });
        SetCompletion(GeneratorStage.Features);
        RestoreEmptyHighwaysWithoutTowns(highwaysRanEmpty);
        StandingGround.ForgetOrder(settings, session);
        guard?.Check();
        return new(result, WithKept(changes), result.Added.Count, result.Shortfalls);
    }

    /// <summary>Builds the saved road plan if one exists. Otherwise, generates a new road network.</summary>
    public StageRun<HighwayResult> Highways(EditSession session, IProgress<double>? progress = null,
        CancellationToken cancel = default) => settings.RoadPlan is { } plan
        ? BuildRoads(session, plan, progress, cancel)
        : HighwaysIgnoringPlan(session, progress, cancel);

    /// <summary>Lays a new network, keeping clear of tool bridges, and clears the saved road plan.</summary>
    public StageRun<HighwayResult> HighwaysIgnoringPlan(EditSession session, IProgress<double>? progress = null,
        CancellationToken cancel = default)
    {
        GeneratorEditState.Touch(session, settings);
        Begin(session, roads: true);
        var takeDownGuard = Guard(session);
        var (taken, changes) = TakeDownForRun(GeneratorStage.Highways, session);
        takeDownGuard?.Check();
        OpenWaysOut(cancel);
        var guard = Guard(session);
        var options = settings.Highways.Clone();
        var result = HighwayStage.Run(world, options, settings.PlacedRoads, data.Prefabs, data.Mixer,
            AllSites(), session, StandingGround.CountFrom(settings, session), progress, cancel, AreasToKeepClear(taken, roads: true), settings.SeaLevel,
            alreadyDown: _kept is not null, tunnels: tunnels, kept: PlacesIn(_kept));
        return FinishHighways(session, taken, changes, result with { Removed = result.Removed + changes.Highways }, options.Seed, guard);
    }

    private StageRun<HighwayResult> FinishHighways(EditSession session, List<PlacedBridge> taken,
        StageChanges changes, HighwayResult result, int seed, KeptGuard? guard)
    {
        changes = RestoreBridges(taken, session, changes with { Highways = result.Removed });
        ClearRoadPlan(session);
        SetCompletion(GeneratorStage.Highways, result.Added.Count > 0);
        guard?.Check();
        return new(result, WithKept(changes), result.Added.Count, result.Notes) { Seed = seed };
    }

    public static bool RoadPlanNeedsTakeDown(GeneratorSettings settings) => settings.PlacedRoads.Count > 0
        || settings.PlacedWilderness.Any(p => p.Drawn) || settings.PlacedSpawns.Count > 0;

    /// <summary>Plans roads on the ground with the stage's previous output taken down.</summary>
    public StageRun<RoadPlan?> PlanRoads(EditSession session, int? newSeed = null,
        IProgress<double>? progress = null, CancellationToken cancel = default, Action<GridRect>? bridgePreviewRestored = null)
    {
        if (ReadRoadTowns().Count == 0 && (newSeed is null || settings.RoadPlan is null))
            return new(null, new(), 0, ["There are no towns to join: build towns first."]);
        GeneratorEditState.Touch(session, settings);
        Begin(session, roads: true);
        var guard = Guard(session);
        var options = settings.Highways.Clone();
        if (newSeed is { } seed) options.Seed = seed;
        RoadPlan plan;
        StageChanges changes;
        if (RoadPlanNeedsTakeDown(settings))
        {
            var (taken, removed) = TakeDownForRun(GeneratorStage.Highways, session);
            plan = PlanOnBareGround(taken);
            changes = RestoreBridges(taken, session, removed);
        }
        else
        {
            changes = _addOnly ? new() : TakeDownFrom(GeneratorStage.Highways, session);
            plan = OnGroundWithoutToolBridges(PlanOnBareGround, bridgePreviewRestored);
        }
        if (bridges is { Count: > 0 }) plan = HighwayStage.UpdateRoadWarnings(world, plan, TownsAndKeptRoads(_kept));
        settings.Highways.Seed = options.Seed;
        settings.RoadPlan = plan;
        StandingGround.ForgetOrder(settings, session);
        guard?.Check();
        return new(plan, WithKept(changes), plan.Roads.Length, plan.Notes);

        RoadPlan PlanOnBareGround(List<PlacedBridge> taken)
        {
            OpenWaysOut(cancel);
            var result = HighwayStage.Plan(world, options, data.Prefabs, data.Mixer, AllSites(), progress, cancel,
                AreasToKeepClear(taken, roads: true), settings.SeaLevel, newSeed is null ? null : settings.RoadPlan, PlacesIn(_kept), out _);
            var keptRoads = HighwayStage.KeepRoadsOffAreas(world, result, () => TownsAndKeptRoads(_kept), _kept);
            var usable = HighwayStage.KeepRoadsOffTunnels(keptRoads, tunnels);
            return _kept is not null || !ReferenceEquals(keptRoads, result)
                ? HighwayStage.UpdateRoadWarnings(world, usable, TownsAndKeptRoads(_kept), _kept)
                : usable;
        }
    }

    /// <summary>Builds the saved routes and consumes the plan in the same edit.</summary>
    private StageRun<HighwayResult> BuildRoads(EditSession session, RoadPlan plan, IProgress<double>? progress,
        CancellationToken cancel)
    {
        GeneratorEditState.Touch(session, settings);
        Begin(session, roads: true);
        var takeDownGuard = Guard(session);
        var (taken, changes) = TakeDownForRun(GeneratorStage.Highways, session);
        takeDownGuard?.Check();
        OpenWaysOut(cancel);
        var guard = Guard(session);
        var buildPlan = plan with { DeckWrecks = settings.Highways.DeckWrecks };
        var result = HighwayStage.Build(world, buildPlan, settings.PlacedRoads, data.Prefabs, data.Mixer, AllSites(),
            session, StandingGround.CountFrom(settings, session), progress, cancel, tunnels: tunnels, kept: PlacesIn(_kept)) with { Removed = changes.Highways };
        return FinishHighways(session, taken, changes, result, plan.Seed, guard);
    }

    public void ClearRoadPlan(EditSession session) => ClearRoadPlan(settings, session);

    public static void ClearRoadPlan(GeneratorSettings settings, EditSession session)
    {
        if (settings.RoadPlan is null) return;
        GeneratorEditState.Touch(session, settings);
        settings.RoadPlan = null;
    }

    public List<HighwayStage.Town> ReadRoadTowns() => HighwayStage.ReadTowns(world, data.Prefabs, data.Mixer, AllSites());

    public bool RemovePlannedRoad(EditSession session, int index)
    {
        if (settings.RoadPlan is not { } plan || (uint)index >= plan.Roads.Length) return false;
        var roads = plan.Roads[index].Crossing is int crossing
            ? plan.Roads.RemoveAll(road => road.Crossing == crossing)
            : plan.Roads.RemoveAt(index);
        return ApplyRoadPlan(session, UpdateRoadWarnings(plan with { Roads = roads }));
    }

    public bool JoinPlannedTowns(EditSession session, int from, int to, CancellationToken cancel = default,
        Action<GridRect>? bridgePreviewRestored = null)
    {
        using var context = PrepareRoadEdit(null, bridgePreviewRestored);
        return context is not null && ApplyRoadEdit(session, context, context.JoinTowns(from, to, cancel));
    }

    public bool ChangePlannedRoute(EditSession session, int index, RoadPlanPoint via, CancellationToken cancel = default,
        Action<GridRect>? bridgePreviewRestored = null)
    {
        using var context = PrepareRoadEdit(index, bridgePreviewRestored);
        return context is not null && ApplyRoadEdit(session, context, context.ChangeRoute(via, cancel));
    }

    /// <summary>Reads the ground under tool bridges, then rolls back the scratch changes before any searches.</summary>
    public HighwayStage.RoadEditContext? PrepareRoadEdit(int? index, Action<GridRect>? bridgePreviewRestored = null)
    {
        if (settings.RoadPlan is not { } plan || index is int i && ((uint)i >= plan.Roads.Length || plan.Roads[i].Removed))
            return null;
        HighwayStage.RoadEditContext? context = null;
        try
        {
            Begin(null, roads: true);
            return OnGroundWithoutToolBridges(taken =>
            {
                OpenWaysOut();
                return context = new HighwayStage.RoadEditContext(world, data.Prefabs, settings.Highways.Clone(), settings.SeaLevel,
                    plan, TownsAndKeptRoads(_kept), index, AreasToKeepClear(taken, roads: true), _kept);
            }, bridgePreviewRestored);
        }
        catch
        {
            context?.Dispose();
            throw;
        }
    }

    public bool ApplyRoadEdit(EditSession session, HighwayStage.RoadEditContext context, RoadPlan? result)
    {
        if (result is null || !ReferenceEquals(settings.RoadPlan, context.Source)) return false;
        context.RefuseRoadsInAreas(result);
        if (tunnels is { Count: > 0 }) HighwayStage.RefuseRoadsInTunnelBuffer(result.Roads.Except(context.Source.Roads).Where(r => !r.Removed), tunnels);
        return ApplyRoadPlan(session, context.UpdateWarnings(world, result));
    }

    private RoadPlan UpdateRoadWarnings(RoadPlan plan)
    {
        if (settings.KeepAreas.Count == 0) return HighwayStage.UpdateRoadWarnings(world, plan, ReadRoadTowns());
        Begin(null, roads: true);
        OpenWaysOut();
        return HighwayStage.UpdateRoadWarnings(world, plan, TownsAndKeptRoads(_kept));
    }

    internal T OnGroundWithoutToolBridges<T>(Func<List<PlacedBridge>, T> work, Action<GridRect>? bridgePreviewRestored)
    {
        // A bridge in a Keep area is up when the roads are built, so the plan sees it as it stands.
        if (bridges?.FindAll(Goes) is not { Count: > 0 } taken) return work([]);
        var preview = new EditSession("Read ground under bridges", world);
        // Rollback puts back copies of the prefabs. Put back the same objects, so selections and Validation rows that
        // hold them stay valid.
        var originals = world.Prefabs.ToList();
        try
        {
            // On copies of the features, so the list and its records stay as they are.
            var fill = FeatureStage.FillAfterTakeDown(world, [.. settings.PlacedFeatures.Select(f => f.Clone())], null, taken, data.Stamps,
                preview, PlacedGroupSites.Read(world, data.Prefabs).With(_kept));
            var ground = BridgeTool.GroundUnder(world, data.Prefabs, preview, PlacedGroupSites.Read(world, data.Prefabs).With(_kept), taken, bridges, settings, region: _kept);
            for (int i = taken.Count - 1; i >= 0; i--) BridgeTool.TakeDown(world, taken[i], preview, ground);
            ground.Level();
            fill();
            return work(taken);
        }
        finally
        {
            preview.Rollback();
            if (world.Prefabs.Count == originals.Count)
            {
                world.Prefabs.Clear();
                world.Prefabs.AddRange(originals);
            }
            bridgePreviewRestored?.Invoke(preview.Bounds);
        }
    }

    private bool ApplyRoadPlan(EditSession session, RoadPlan? plan)
    {
        if (plan is null) return false;
        GeneratorEditState.Touch(session, settings);
        // The planner's shortfalls describe the old network. Keep the current town warnings after an edit.
        settings.RoadPlan = plan with { Notes = [] };
        return true;
    }

    /// <summary>Places wilderness POIs and roads again, keeping clear of the tool bridges.</summary>
    public StageRun<WildernessResult> Wilderness(EditSession session, IProgress<double>? progress = null,
        CancellationToken cancel = default)
    {
        GeneratorEditState.Touch(session, settings);
        Begin(session, roads: true);
        var forPois = _kept is null ? null : KeptNow();
        var guard = Guard(session);
        int drawn = settings.PlacedWilderness.Count(p => p.Drawn);
        int removed = OnlyAdds ? 0 : settings.PlacedWilderness.Count(p => !p.ByHand && p.Drawn && (_kept is null || p.Prefabs.Count > 0 && Goes(p)));
        var (taken, changes) = TakeDownForRun(GeneratorStage.Wilderness, session);
        var result = WildernessStage.Run(world, settings.Wilderness.Clone(), settings.PlacedWilderness, data.Prefabs, data.Mixer,
            data.Biomes, AllSites(), session, StandingGround.CountFrom(settings, session), progress, cancel, AreasToKeepClear(taken),
            alreadyDown: _kept is not null, tunnels: tunnels, kept: PlacesIn(_kept, forPois));
        result = result with { Removed = result.Removed + removed };
        changes = RestoreBridges(taken, session, changes with { Wilderness = _kept is null ? drawn : changes.Wilderness });
        SetCompletion(GeneratorStage.Wilderness, settings.PlacedWilderness.Any(p => _kept is null || !WildernessStage.IsLeftover(p)));
        guard?.Check();
        return new(result, WithKept(changes), result.Added.Count, result.Notes);
    }

    /// <summary>Places spawn points again, keeping hand-placed ones.</summary>
    public StageRun<SpawnResult> Spawns(EditSession session, CancellationToken cancel = default)
    {
        GeneratorEditState.Touch(session, settings);
        Begin(null, rebuilds: false);
        var guard = Guard(session);
        var result = SpawnStage.Run(world, settings.Spawns.Clone(), settings.PlacedSpawns, data.Prefabs, data.Biomes,
            AllSites(), settings.PlacedWilderness, session, cancel, _kept);
        SetCompletion(GeneratorStage.Spawns, settings.PlacedSpawns.Count > 0);
        guard?.Check();
        return new(result, WithKept(new StageChanges(Spawns: result.Removed)), result.Added, result.Notes);
    }

    /// <summary>Removes a stage's output as the panel's Remove button does, including the dependent stages.</summary>
    public StageChanges Remove(GeneratorStage stage, EditSession session)
    {
        GeneratorEditState.Touch(session, settings);
        // Those two take down what the road stages built, also where that lies over a river or the bank of a town that stays.
        Begin(stage == GeneratorStage.Spawns ? null : session, rebuilds: false, roads: stage is GeneratorStage.Highways or GeneratorStage.Wilderness);
        var guard = Guard(session);
        if (stage == GeneratorStage.Features) _hold = HoldNow(_kept, roadsStay: true);
        // The Remove buttons leave tool bridges where they are. Removing features is selective or independent
        // of the later stages, while highways and wilderness can invalidate what follows.
        var changes = stage switch
        {
            GeneratorStage.Features => new StageChanges(Features: RemoveFeatures(session, TakingDown([.. settings.PlacedFeatures]))),
            GeneratorStage.Highways => TakeDownFrom(stage, session, standing: bridges),
            GeneratorStage.Wilderness => WithoutWilderness(),
            GeneratorStage.Spawns => TakeDownFrom(stage, session),
            _ => throw new ArgumentOutOfRangeException(nameof(stage), stage, null),
        };
        StandingGround.ForgetOrder(settings, session);
        ClearCompletion(stage);
        if (changes.Highways > 0 && settings.RoadPlan is { } roadPlan)
        {
            var kept = _kept;
            try { settings.RoadPlan = UpdateRoadWarnings(roadPlan); }
            finally { _kept = kept; }
        }
        guard?.Check();
        return WithKept(changes);

        StageChanges WithoutWilderness()
        {
            var spawns = TakeDownFrom(GeneratorStage.Spawns, session);
            var (pois, tunnelsDown) = RemoveWilderness(session);
            return spawns with { Wilderness = pois, Tunnels = tunnelsDown };
        }
    }

    /// <summary>
    /// Drops the selected features, including any river chains they belong to. The user picked them, so also in a Keep area. Refuses when one
    /// of them has to stay for a tunnel.
    /// </summary>
    public void DropFeatures(EditSession session, IReadOnlyList<Feature> which)
    {
        _kept = null;
        _hold = HoldNow(null, roadsStay: true);
        var held = FeatureStage.WithChains(settings.PlacedFeatures, which).Where(f => !Goes(f)).DistinctBy(TunnelHold.KeyOf).ToList();
        if (held.Count > 0) throw new EditRefusedException(GenerateSettingsText.CannotDrop(held));
        RemoveFeatures(session, which);
    }

    private IEnumerable<GridRect> FeatureAreas(IEnumerable<Feature> features) =>
        features.Where(f => f.Drawn).Select(f => f.Reach(world.Size));

    private int RemoveFeatures(EditSession session, IReadOnlyList<Feature> which)
    {
        if (which.Count == 0) return 0;
        var gone = FeatureStage.WithChains(settings.PlacedFeatures, which);
        var groups = LiftForTakeDown(GeneratorStage.Spawns, session, takeBridges: false, FeatureAreas(gone));
        int removed = RemoveFeatures(session, gone, groups.StandingSites, bridges);
        groups.LevelAgain(session);
        return removed;
    }

    // standing: the tool bridges, if they are not down for a stage.
    private int RemoveFeatures(EditSession session, List<Feature> gone, PlacedGroupSites sites, List<PlacedBridge>? standing = null)
    {
        int removed = gone.Count(f => f.Drawn);
        FeatureStage.Remove(world, settings.PlacedFeatures, gone, data.Stamps, session, data.Prefabs, sites, settings, standing);
        if (removed > 0) ClearRoadPlan(session);
        return removed;
    }

    private (int Pois, int Tunnels) RemoveWilderness(EditSession session)
    {
        int drawn = settings.PlacedWilderness.Count(p => p.Drawn && (_kept is null || p.Prefabs.Count > 0 && Goes(p)));
        var groups = LiftForTakeDown(GeneratorStage.Wilderness, session, takeBridges: false);
        var fill = FillAfterTakeDown(session, groups.StandingSites);
        int tunnelsDown = TakeDownTunnels(GeneratorStage.Wilderness, session, groups.StandingSites, bridges);
        WildernessStage.Remove(world, settings.PlacedWilderness, settings.PlacedWilderness, session, data.Prefabs, groups.StandingSites, bridges, _kept, Standing(session), tunnels);
        fill();
        groups.LevelAgain(session);
        return (drawn, tunnelsDown);
    }

    // standing: the tool bridges, if they are not down for a stage.
    private StageChanges TakeDownFrom(GeneratorStage first, EditSession session, PlacedGroupSites? alreadyLifted = null,
        List<PlacedBridge>? standing = null, IReadOnlySet<PrefabInstance>? leaving = null)
    {
        // Newest first, so each puts back the ground it found. Earlier changes also invalidate empty runs.
        int spawns = SpawnStage.TakeDown(world, settings.PlacedSpawns, session, _kept);
        if (spawns > 0 || _kept?.StayedOf(GeneratorStage.Spawns) > 0 || settings.RanEmpty.Contains(GeneratorStage.Spawns)) ClearCompletion(GeneratorStage.Spawns);
        if (first > GeneratorStage.Wilderness) return new(Spawns: spawns);
        var groups = alreadyLifted is null ? LiftForTakeDown(first, session, takeBridges: false) : null;
        var sites = alreadyLifted ?? groups!.StandingSites;
        // For a stage run, TakeDownForRun fills the features once the tool bridges are down too.
        var fill = alreadyLifted is null ? FillAfterTakeDown(session, sites) : null;
        if (first <= GeneratorStage.Highways && settings.PlacedRoads.Any(r => r.Prefabs.Count > 0 && Goes(r)))
            leaving = PlacedPrefab.FindMatches(world.Prefabs, settings.PlacedRoads.Where(Goes).SelectMany(r => r.Prefabs)).Select(m => m.Prefab)
                .Concat(leaving ?? new HashSet<PrefabInstance>()).ToHashSet();
        int tunnelsDown = TakeDownTunnels(first, session, sites, standing);
        // What stays in a Keep area doesn't keep the stage's mark.
        bool hadPois = settings.PlacedWilderness.Any(p => p.Drawn), hadRoads = settings.PlacedRoads.Count > 0;
        int wilderness = WildernessStage.TakeDown(world, settings.PlacedWilderness, session, data.Prefabs, sites, standing, leaving, _kept, Standing(session), tunnels);
        int highways = first <= GeneratorStage.Highways ? HighwayStage.TakeDown(world, settings.PlacedRoads, session, data.Prefabs, sites, standing, _kept, Standing(session), tunnels,
            leaving, GroupGroundEdit.AllRecords(settings, standing ?? bridges?.FindAll(b => !Goes(b)))) : 0;
        fill?.Invoke();
        groups?.LevelAgain(session);
        if (hadPois || settings.RanEmpty.Contains(GeneratorStage.Wilderness))
            ClearCompletion(GeneratorStage.Wilderness);
        if (first <= GeneratorStage.Highways && (hadRoads || settings.RanEmpty.Contains(GeneratorStage.Highways)))
            ClearCompletion(GeneratorStage.Highways);
        return new(Highways: highways, Wilderness: wilderness, Spawns: spawns) { Tunnels = tunnelsDown };
    }

    /// <summary>How many tunnels go when all the generated roads do, for the question before a run.</summary>
    public static int TunnelsOnRoads(GeneratorSettings? settings, IReadOnlyList<PlacedTunnel> tunnels, World world)
    {
        if (settings is null || tunnels.Count == 0) return 0;
        var roads = RoadsOf(settings, highways: true);
        return tunnels.Count(t => TunnelTakeDown.RunsThrough(t, roads, world.Size));
    }

    public static List<HighwayRoad> RoadsOf(GeneratorSettings settings, bool highways) => [.. highways ? settings.PlacedRoads : [],
        .. settings.PlacedWilderness.Where(p => p.Drawn).Select(p => p.Road).OfType<HighwayRoad>()];

    /// <summary>
    /// The tunnels that go when <paramref name="first"/> and the stages after it are taken down: a tunnel goes with the generated road that
    /// ran through it, and new ground takes those it touches. Any other tunnel stays, also one that a road only crosses.
    /// </summary>
    private (List<PlacedTunnel> All, List<PlacedTunnel> WithRoad) TunnelsToGo(GeneratorStage first)
    {
        if (tunnels is not { Count: > 0 } || first > GeneratorStage.Wilderness) return ([], []);
        var roads = RoadsOf(settings, highways: first <= GeneratorStage.Highways);
        var withRoad = tunnels.FindAll(t => TunnelTakeDown.RunsThrough(t, roads, world.Size));
        return ([.. tunnels.Where(t => withRoad.Contains(t) || _newGround is { } ground && TunnelTakeDown.Touches(t, ground))], withRoad);
    }

    // Before the roads, whose records put back the ground under the tunnels. standing: the tool bridges, if they are not down for a stage.
    private int TakeDownTunnels(GeneratorStage first, EditSession session, PlacedGroupSites sites, List<PlacedBridge>? standing)
    {
        var (all, withRoad) = TunnelsToGo(first);
        if (_kept is not null) foreach (var tunnel in all.Where(_kept.Keeps)) _kept.Stay(tunnel);
        all.RemoveAll(t => !Goes(t));
        if (all.Count > 0) TunnelTakeDown.TakeDown(world, data.Prefabs, tunnels!, all, withRoad, session, sites, standing, settings, _kept);
        return all.Count;
    }

    private void ClearCompletion(GeneratorStage stage)
    {
        settings.Done.Remove(stage);
        settings.RanEmpty.Remove(stage);
    }

    private void SetCompletion(GeneratorStage stage, bool placed = true)
    {
        ClearCompletion(stage);
        (placed ? settings.Done : settings.RanEmpty).Add(stage);
    }

    private void RestoreEmptyHighwaysWithoutTowns(bool highwaysRanEmpty)
    {
        if (highwaysRanEmpty && HighwayStage.ReadTowns(world, data.Prefabs, data.Mixer, settings.Sites).Count == 0)
            SetCompletion(GeneratorStage.Highways, placed: false);
    }

    /// <summary>Whether the features stage still has something on the map. What stays in a Keep area doesn't keep its mark.</summary>
    private bool HasFeaturesOutside() => settings.PlacedFeatures.Any(f => f.Drawn && (_addOnly || Goes(f)));

    /// <summary>The same for the towns and the groups of the town stage.</summary>
    private bool HasTownsOutside() => settings.Sites.Any(s => s.Built && (_addOnly || Goes(s))) || TownOutput.Groups(world).Any(g => _addOnly || Goes(g));

    private void UpdateTownPlanCompletion()
    {
        const GeneratorStage stage = GeneratorStage.TownSites;
        if (!settings.Done.Contains(stage) || !TownOutput.HasBuilt(settings, world)) ClearCompletion(stage);
        if (!TownOutput.HasPlanned(settings) && !settings.Done.Contains(stage)) SetCompletion(stage, placed: _kept is not null && TownOutput.HasBuilt(settings, world));
    }

    private int TakeDownTowns(IEnumerable<TownSite> sites, GridRect? area, EditSession session, IReadOnlySet<PrefabInstance>? leaving = null)
    {
        // The newest first.
        var built = sites.Where(s => s.Built).Reverse().ToList();
        if (_kept is not null) foreach (var site in built.Where(_kept.Keeps)) _kept.Stay(GeneratorStage.TownSites, site);
        built.RemoveAll(s => !Goes(s));
        if (built.Count == 0) return 0;
        session.TouchList(settings.Sites, s => s.Clone(), GridRect.Empty);
        return TownSiteStage.TakeDown(world, data.Prefabs, built, area, session, leaving, standing: null, region: _kept, over: Standing(session), tunnels: tunnels);
    }

    private void ReplaceSites(List<TownSite> sites, EditSession session)
    {
        session.TouchList(settings.Sites, s => s.Clone(), WholeWorld);
        settings.Sites.Clear();
        settings.Sites.AddRange(sites);
    }

    private GroupGroundEdit LiftForTakeDown(GeneratorStage first, EditSession session, bool takeBridges,
        IEnumerable<GridRect>? changed = null)
    {
        bool takeRoads = !OnlyAdds && first <= GeneratorStage.Highways;
        bool takePois = !OnlyAdds && first <= GeneratorStage.Wilderness;
        var roadLayers = GroupGroundEdit.RoadLayers(settings.PlacedRoads, world, data.Prefabs);
        var poiLayers = GroupGroundEdit.WildernessLayers(settings.PlacedWilderness, world, data.Prefabs);
        var bridgeLayers = bridges is null ? [] : GroupGroundEdit.BridgeLayers(bridges, world, data.Prefabs);
        var tunnelLayers = tunnels is null ? [] : GroupGroundEdit.TunnelLayers(tunnels);
        var tunnelsGone = takePois ? TunnelsToGo(first).All.FindAll(Goes) : [];
        var records = (takeRoads ? roadLayers : []).Concat(takePois ? poiLayers : []).Concat(takeBridges ? bridgeLayers : [])
            .SelectMany(l => l.Grounds).Concat(tunnelsGone.SelectMany(t => t.Grounds));
        var prefabs = (OnlyAdds ? [] : PrefabsToGo(first))
            .Concat(takeBridges && bridges is not null ? bridges.Where(Goes).SelectMany(b => b.Prefabs) : [])
            .Concat(tunnelsGone.SelectMany(t => t.Prefabs));
        var leaving = PlacedPrefab.FindMatches(world.Prefabs, prefabs).Select(p => p.Prefab).ToHashSet();
        var groups = GroupGroundEdit.Find(world, data.Prefabs, leaving: leaving, changed: changed,
            records: records, region: _kept);
        // The stage takes the tool bridges down after this, and builds them again at the end.
        groups.Lift(session, roadLayers.Concat(poiLayers).Concat(bridgeLayers).Concat(tunnelLayers),
            later: takeBridges ? roadLayers.Concat(poiLayers).Concat(tunnelLayers) : null);
        return groups;
    }

    /// <summary>The prefabs of the wilderness and the highways that go with <paramref name="first"/>.</summary>
    private IEnumerable<PlacedPrefab> PrefabsToGo(GeneratorStage first) => PrefabsToGo(first, _kept);

    private IEnumerable<PlacedPrefab> PrefabsToGo(GeneratorStage first, KeptRegion? kept) =>
        (first <= GeneratorStage.Wilderness ? settings.PlacedWilderness.Where(p => p.Drawn && kept?.Keeps(p) != true).SelectMany(p => p.Prefabs) : [])
            .Concat(first <= GeneratorStage.Highways ? settings.PlacedRoads.Where(r => kept?.Keeps(r) != true).SelectMany(r => r.Prefabs) : []);

    // fillLater: the caller takes more down after this, and fills the features when all of it is.
    private (List<PlacedBridge> Taken, StageChanges Changes) TakeDownForRun(GeneratorStage first, EditSession session,
        PlacedGroupSites? alreadyLifted = null, IReadOnlySet<PrefabInstance>? leaving = null, bool fillLater = false)
    {
        var groups = alreadyLifted is null ? LiftForTakeDown(first, session, takeBridges: true) : null;
        var sites = alreadyLifted ?? groups!.StandingSites;
        var fill = fillLater ? null : FillAfterTakeDown(session, sites);
        // The POIs of the run go after the bridges, so they hold no ground under them.
        var going = OnlyAdds ? [] : PlacedPrefab.FindMatches(world.Prefabs, PrefabsToGo(first)).Select(m => m.Prefab).Concat(leaving ?? new HashSet<PrefabInstance>()).ToHashSet();
        var taken = bridges is null ? [] : BridgeTool.TakeDownAll(world, bridges, session, data.Prefabs, sites, _kept, tunnels, settings, going);
        if (_kept is not null)
            foreach (var bridge in (bridges ?? []).Where(_kept.Keeps)) _kept.Stay(bridge);
        var changes = OnlyAdds ? new StageChanges() : TakeDownFrom(first, session, sites, leaving: leaving);
        fill?.Invoke();
        groups?.LevelAgain(session);
        return (taken, changes);
    }

    private Action FillAfterTakeDown(EditSession session, PlacedGroupSites sites) => _addOnly
        ? () => { }
        : FeatureStage.FillAfterTakeDown(world, settings.PlacedFeatures, settings, bridges, data.Stamps, session, sites);

    /// <summary>
    /// What new roads and POIs keep clear of: the tool bridges that are down for the stage, and the tunnels that stay. For roads, not
    /// those of a Keep area, which <see cref="HighwayStage.PathGrid"/> keeps clear of itself.
    /// </summary>
    private GridRect[]? AreasToKeepClear(List<PlacedBridge> taken, bool roads = false) => taken.Count == 0 && tunnels is not { Count: > 0 } ? null
        : [.. taken.Select(b => BridgeTool.KeepClearArea(b, world.Size)),
           .. TunnelBuffer.AreasOf(roads ? tunnels?.FindAll(Goes) : tunnels).Select(a => roads
               ? TunnelBuffer.Expand(a, HighwayStage.Step * 2)
               : a)];

    private StageChanges RestoreBridges(List<PlacedBridge> taken, EditSession session, StageChanges changes)
    {
        if (taken.Count == 0 || bridges is null) return changes;
        int dropped = BridgeTool.RebuildAll(world, BridgeKit.From(data.Prefabs), bridges, taken, session, bridgeWrecks, tunnels);
        return changes with { BridgesRebuilt = taken.Count - dropped, BridgesDropped = dropped };
    }
}
