using System.Numerics;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
using MapEditor.Core.IO;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;
using MapEditor.Core.Outskirts;

namespace MapEditor.Core.Tests;

/// <summary>Areas that no Generate stage changes: what a take-down leaves alone, and the ground at the edge (#1006).</summary>
public sealed partial class KeepAreaTests : IDisposable
{
    private const int Size = 1024;

    private static readonly PrefabInfo Shop = new("shop", "POIs", new Int3(30, 12, 30), -1, 0, 0, [], null);
    private static readonly PrefabInfo Tile = new("rwg_tile_downtown_cap", "RWGTiles", new Int3(150, 20, 150), -1, 0, 0, [], null);
    private static readonly PrefabLibrary Library = PrefabLibrary.Of(
    [
        new PrefabInfo(BridgeOp.Tile, "POIs", new Int3(14, 14, 9), -1, 0, 0, ["rwgonly"], null),
        new PrefabInfo(BridgeOp.End, "POIs", new Int3(14, 14, 9), -1, 0, 0, ["rwgonly"], null),
        Shop, Tile,
    ]);
    private static readonly BridgeKit Kit = BridgeKit.From(Library)!;

    /// <summary>The Keep area of most tests.</summary>
    private static readonly GridRect Box = new(400, 400, 640, 640);

    private readonly string _dir = Directory.CreateTempSubdirectory("mapeditor-keep-").FullName;
    private World _world = TestWorlds.Flat(Size, roads: true, water: true);
    private GeneratorSettings _settings = new();
    private List<PlacedBridge> _bridges = [];
    private List<PlacedTunnel> _tunnels = [];
    private UndoStack _undo = new();
    private EditRunner _edits;
    private readonly GeneratorData _data;
    private GeneratorStages _stages;

    public KeepAreaTests()
    {
        for (int z = 0; z < Size; z++)
            for (int x = 0; x < Size; x++)
                _world.Height[x, z] = World.MetresToHeight(45 + 4 * MathF.Sin(x / 60f) + 3 * MathF.Cos(z / 45f));
        var biomes = new Grid<byte>(Size / 8, Size / 8);
        for (int i = 0; i < biomes.Data.Length; i++) biomes.Data[i] = (byte)(i * 7 % 3);
        _world.Biomes = new IndexedLayer(biomes, [0x004000, 0xFFE477, 0xBA00FF]);
        _world.Radiation = new Grid<byte>(Size / 32, Size / 32);
        _world.Radiation[14, 14] = 255;

        // A lake that digs by its alpha, and a river straight across with water down its middle.
        WriteStamp("lake_01", (x, y) => MathF.Sqrt((x - 64f) * (x - 64) + (y - 64f) * (y - 64)) / 60 is var d && d < 1 ? (0, 0.4f * (1 - d), 20) : (0, 0, 0));
        WriteStamp("river_01", (_, y) => Math.Abs(y - 64) < 12 ? (15, 0.5f, Math.Abs(y - 64) < 6 ? 5 : 0) : (0, 0, 0));
        var mixer = RwgMixer.Parse(XDocument.Parse("<rwgmixer/>"), Size);
        _data = new(StampLibrary.Load(_dir), mixer, Library, BiomeTable.Vanilla);
        _stages = new(_world, _settings, _data, _bridges, tunnels: _tunnels);
        _settings.Features.Rows = [.. FeatureStage.Order.Select(kind => new FeatureRow { Kind = kind, Count = 0 })];
        _settings.Spawns.Min = 0;
        _edits = new EditRunner(_undo);
        _edits.Failed += (_, e) => _error = e.Error;
    }

    private Exception? _error;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private void WriteStamp(string name, Func<int, int, (float H, float A, float W)> at)
    {
        const int size = 128;
        var bytes = new byte[size * size * 6];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                var (h, a, w) = at(x, y);
                int o = (x + y * size) * 6;
                BitConverter.TryWriteBytes(bytes.AsSpan(o), (ushort)(h * 257));
                BitConverter.TryWriteBytes(bytes.AsSpan(o + 2), (ushort)(Math.Clamp(a, 0, 1) * 65535));
                BitConverter.TryWriteBytes(bytes.AsSpan(o + 4), (ushort)(w * 257));
            }
        File.WriteAllBytes(Path.Combine(_dir, name + ".raw"), bytes);
    }

    private void Run(Action<EditSession> edit) => Assert.True(_edits.Run(_world, "Test", edit), _error?.ToString());

    private void Keep(params GridRect[] boxes) => Run(s => GeneratorEditState.SetKeepAreas(s, _settings, [.. boxes.Select(KeepArea.Box)]));

    private KeptRegion Region() => KeptRegion.Find(_world, _settings, _bridges, Library, _data.Stamps, rebuilds: true, tunnels: _tunnels)!;

    // ---- building a world by hand, as the stages do ----

    private HighwayRoad Lay(EditSession session, RoadType type, float rise, Vector2[] points, BuildCounter? orders = null)
    {
        var road = new HighwayRoad { Type = type, Kind = type == RoadType.Gravel ? HighwayKind.Country : HighwayKind.Highway, Radius = 5, Points = [.. points.Select(p => new[] { p.X, p.Y })] };
        var path = new RoadPath([.. points], type, 5);
        return GroundCaptures.Run(captures =>
        {
            var line = RoadOp.Centreline(path.Points, RoadOp.CornerRounding(type));
            new RoadLayer(_world, Library, session, captures, orders ?? Orders(session)).Lay(road, path, line, [.. RoadOp.HeightProfile(_world, line, type).Select(h => h + rise)]);
            return road;
        });
    }

    private BuildCounter Orders(EditSession session)
    {
        StandingGround.EnsureOrder(_world, _settings, _bridges, _tunnels, session);
        return StandingGround.CountFrom(_settings, session);
    }

    private void Highway(float rise, params Vector2[] points) => Run(s =>
    {
        s.TouchList(_settings.PlacedRoads, r => r.Clone(), GridRect.Empty);
        _settings.PlacedRoads.Add(Lay(s, RoadType.Asphalt, rise, points));
        _settings.Done.Add(GeneratorStage.Highways);
    });

    private PrefabInstance Add(EditSession session, PrefabInfo info, int x, int z, int ground)
    {
        session.TouchList(_world.Prefabs, p => p.Clone(), GridRect.Empty);
        var prefab = new PrefabInstance { Name = info.Name, Position = new(_world.GridToWorld(x), PrefabPlacer.PrefabY(info, ground), _world.GridToWorld(z)) };
        _world.Prefabs.Add(prefab);
        return prefab;
    }

    private int NextWild() => _settings.PlacedWilderness.Count == 0 ? 0 : _settings.PlacedWilderness.Max(p => Math.Max(p.Order, p.RoadOrder)) + 1;

    /// <summary>A shop with its ground levelled, and a gravel road from its south-west corner through these points.</summary>
    private WildernessPoi Poi(int x, int z, float rise, params Vector2[] road)
    {
        var poi = new WildernessPoi { Name = Shop.Name, Drawn = true, Order = NextWild(), RoadOrder = NextWild() + 1 };
        // As the stage does.
        if (_world.Prefabs.Any(p => p.Group is not null)) poi.GroundOrder = GroupGroundEdit.NextOrder(_world);
        Run(s =>
        {
            var orders = Orders(s);
            s.TouchList(_settings.PlacedWilderness, p => p.Clone(), GridRect.Empty);
            var pad = new GridRect(x, z, x + 30, z + 30);
            int ground = PrefabPlacer.MedianGround(_world, pad) + 3;
            poi.Ground = GroundRecord.Capture(_world, [new(x - 20, z - 20, x + 50, z + 50)],
                () => PrefabPlacer.Flatten(_world, pad, ground, PrefabPlacer.PoiBlend, s, library: Library));
            poi.Prefabs = [PlacedPrefab.Of(Add(s, Shop, x, z, ground))];
            poi.BuildOrder = orders.Next();
            if (road.Length > 0) poi.Road = Lay(s, RoadType.Gravel, rise, road, orders);
            _settings.PlacedWilderness.Add(poi);
            _settings.Done.Add(GeneratorStage.Wilderness);
        });
        return poi;
    }

    private TownSite Town(int cx, int cz)
    {
        var site = new TownSite { Township = "town", Built = true, Cells = [[cx, cz]] };
        Run(s =>
        {
            s.TouchList(_settings.Sites, t => t.Clone(), GridRect.Empty);
            var cell = new GridRect(cx, cz, cx + 1, cz + 1).Scale(150);
            PrefabPlacer.Flatten(_world, cell, 46, 20, s, library: Library);
            Add(s, Tile, cell.X0, cell.Z0, 46);
            Add(s, Shop, cell.X0 + 20, cell.Z0 + 30, 46);
            _settings.Sites.Add(site);
        });
        return site;
    }

    /// <summary>A town whose outskirts have a POI on levelled ground.</summary>
    private TownSite OrganicTown(int cx, int cz, GridRect land)
    {
        var site = Town(cx, cz);
        Run(s =>
        {
            s.TouchList(_settings.Sites, t => t.Clone(), GridRect.Empty);
            var pad = new GridRect(land.X0 + 40, land.Z0 + 40, land.X0 + 70, land.Z0 + 70);
            site.Land = [];
            site.Outskirts = new() { Area = land };
            site.Outskirts.Ground = GroundRecord.Capture(_world, [land], () => PrefabPlacer.Flatten(_world, pad, 52, 25, s, library: Library));
            site.Outskirts.Prefabs = [PlacedPrefab.Of(Add(s, Shop, pad.X0, pad.Z0, 52))];
        });
        return site;
    }

    private PlacedPoiGroup Group(int x, int z, bool stage = true)
    {
        var group = new PoiGroup(new PoiGroupFile($"rwg_group_{x}.xml", "Test", [new(Shop.Name, new(0, 50, 0), 0), new(Shop.Name, new(40, 50, 0), 0)]), Library);
        int from = _world.Prefabs.Count;
        Run(s => new PoiGroupPlacer(_world, Library, bridges: new BridgeOwners(_bridges, _settings.PlacedRoads))
            .Place(group, x, z, 0, s, _settings.PlacedWilderness, stage: stage ? new PoiGroupOrigin(group.File.Key, 0) : null));
        return _world.Prefabs[from].Group!;
    }

    private Feature Lake(int x, int z, float size, float ground = 45) => Press(new Feature { Kind = FeatureKind.Lake, Stamp = "lake_01", X = x, Z = z, Size = size, BaseHeight = ground, WaterLevel = 40 })[0];

    private List<Feature> Press(params Feature[] features)
    {
        Run(s =>
        {
            s.TouchList(_settings.PlacedFeatures, f => f.Clone(), GridRect.Empty);
            foreach (var f in features)
            {
                // Drawn by the stage as features that wait to be drawn again, which draws them exactly where they are.
                bool byHand = f.ByHand;
                f.ByHand = true;
                var one = new List<Feature> { f };
                FeatureStage.Run(_world, _settings.Features, one, _data.Stamps, _data.Mixer, Library, [], null, 45, s);
                f.ByHand = byHand;
                Assert.True(f.Drawn);
                _settings.PlacedFeatures.Add(f);
            }
            _settings.Done.Add(GeneratorStage.Features);
        });
        return [.. features];
    }

    private PlacedBridge Bridge(BridgeLine line)
    {
        PlacedBridge made = null!;
        Run(s => made = BridgeTool.Add(_world, Kit, _bridges, line, BridgeTool.AutoY(_world, line) + 3, s));
        return made;
    }

    private void Spawn(int x, int z) => Run(s =>
    {
        s.TouchList(_world.Spawns, p => p.Clone(), GridRect.Empty);
        s.TouchList(_settings.PlacedSpawns, p => p.Clone(), GridRect.Empty);
        var spawn = new SpawnPoint { X = _world.GridToWorld(x), Y = 50, Z = _world.GridToWorld(z) };
        _world.Spawns.Add(spawn);
        _settings.PlacedSpawns.Add(new() { X = spawn.X, Y = spawn.Y, Z = spawn.Z });
        _settings.Done.Add(GeneratorStage.Spawns);
    });

    // ---- comparing ----

    private sealed record State(ushort[] Height, byte[] Roads, byte[] Water, byte[] Biomes, byte[] Radiation, string[] Prefabs, string[] Spawns, string Settings, string Bridges);

    private string Describe(PrefabInstance p) => $"{p.Name} {p.Position} {p.Rotation} {p.Group?.Id} {(p.Group is { } g ? Convert.ToHexString(g.GroundRecord) : "")}";

    private State Take() => new([.. _world.Height.Data], [.. _world.Roads!.Data], [.. _world.Water!.Data], [.. _world.Biomes!.Indices.Data], [.. _world.Radiation!.Data],
        [.. _world.Prefabs.Select(Describe)], [.. _world.Spawns.Select(s => $"{s.X} {s.Y} {s.Z}")], JsonSerializer.Serialize(_settings), JsonSerializer.Serialize(_bridges));

    private void AssertWorld(State expected, State now)
    {
        Assert.True(expected.Height.AsSpan().SequenceEqual(now.Height), "The heights differ.");
        Assert.True(expected.Roads.AsSpan().SequenceEqual(now.Roads), "The roads differ.");
        Assert.True(expected.Water.AsSpan().SequenceEqual(now.Water), "The water differs.");
        Assert.Equal(expected.Biomes, now.Biomes);
        Assert.Equal(expected.Radiation, now.Radiation);
        Assert.Equal(expected.Prefabs, now.Prefabs);
        Assert.Equal(expected.Spawns, now.Spawns);
    }

    /// <summary>Every layer, prefab and spawn point in the region is as it was.</summary>
    private void AssertKept(KeptRegion region, State before, string[] prefabs, string[] spawns)
    {
        var now = Take();
        for (int i = 0; i < Size * Size; i++)
        {
            int x = i % Size, z = i / Size;
            if (!region.Contains(x, z)) continue;
            Assert.True(before.Height[i] == now.Height[i], $"The height changed at {x}, {z}: {before.Height[i]} to {now.Height[i]}.");
            Assert.True(before.Roads[i] == now.Roads[i], $"The road changed at {x}, {z}.");
            Assert.True(before.Water[i] == now.Water[i], $"The water changed at {x}, {z}.");
            Assert.True(before.Biomes[x / 8 + z / 8 * (Size / 8)] == now.Biomes[x / 8 + z / 8 * (Size / 8)], $"The biome changed at {x}, {z}.");
            Assert.True(before.Radiation[x / 32 + z / 32 * (Size / 32)] == now.Radiation[x / 32 + z / 32 * (Size / 32)], $"The radiation changed at {x}, {z}.");
        }
        Assert.Equal(prefabs, PrefabsIn(region));
        Assert.Equal(spawns, SpawnsIn(region));
    }

    private string[] PrefabsIn(KeptRegion region) => [.. _world.Prefabs.Where(p => region.Overlaps(PlacedGroupSites.Footprint(_world, p, Library))).Select(Describe).Order()];

    private string[] SpawnsIn(KeptRegion region) => [.. _world.Spawns.Where(s => region.Contains(_world, s)).Select(s => $"{s.X} {s.Y} {s.Z}").Order()];

    /// <summary>One of everything inside, across the edge of <see cref="Box"/> and outside it.</summary>
    private void Everything()
    {
        Town(4, 2);
        Town(0, 5);
        Group(560, 650);
        Group(300, 850);
        Lake(520, 400, 80);
        Lake(200, 330, 100);
        Run(s => Add(s, Shop, 390, 560, 47));
        Run(s => Add(s, Shop, 60, 600, 47));
        Highway(5, new(60, 520), new(980, 520));
        Highway(2, new(60, 200), new(980, 200));
        Poi(450, 440, 1, new(465, 440), new(440, 425), new(280, 460));
        Poi(850, 470, 2, new(850, 480), new(700, 475), new(560, 470));
        Poi(850, 290, 1, new(850, 300), new(800, 260));
        Bridge(new BridgeLine(false, 590, 610, 6));
        Bridge(new BridgeLine(false, 930, 500, 6));
        Spawn(500, 500);
        Spawn(100, 100);
    }

    private static readonly CancellationToken Cancelled = new(canceled: true);

    /// <summary>Runs the take-down of a stage. Terrain, highways and wilderness stop before they build, which is not part of this.</summary>
    private StageChanges? TakeDown(string run, EditSession s)
    {
        try
        {
            switch (run)
            {
                case "terrain": _stages.Terrain(s, cancel: Cancelled); break;
                case "terrain in an area": _stages.Terrain(s, area: new GridRect(2, 1, 4, 3), cancel: Cancelled); break;
                case "replan towns": return _stages.ReplanTowns(s).Changes;
                case "towns": return _stages.Towns(s).Changes;
                case "features": return _stages.Features(s).Changes;
                case "highways": _stages.Highways(s, cancel: Cancelled); break;
                case "plan roads": return _stages.PlanRoads(s).Changes;
                case "wilderness": return _stages.Wilderness(s).Changes;
                case "spawns": return _stages.Spawns(s).Changes;
                default: return _stages.Remove(Enum.Parse<GeneratorStage>(run), s);
            }
        }
        catch (OperationCanceledException) { }
        return null;
    }

    public static TheoryData<string> TakeDowns => ["terrain", "terrain in an area", "replan towns", "towns", "features", "highways", "plan roads",
        "wilderness", "spawns", "Features", "Highways", "Wilderness", "Spawns"];

    [Theory]
    [MemberData(nameof(TakeDowns))]
    public void A_take_down_leaves_everything_in_the_region_as_it_was(string run)
    {
        Everything();
        Keep(Box);
        var region = Region();
        var before = Take();
        string[] prefabs = PrefabsIn(region), spawns = SpawnsIn(region);
        // The shop, the town's tile and shop, the two in the group, the loose shop and the bridge.
        Assert.True(prefabs.Length > 6, string.Join("\n", prefabs));
        Assert.Single(spawns);

        StageChanges? changes = null;
        Run(s => changes = TakeDown(run, s));

        AssertKept(region, before, prefabs, spawns);
        var after = Take();
        Assert.True(before.Spawns.Length > after.Spawns.Length || run == "Features", "Nothing outside went.");
        if (changes is not null) Assert.True(changes.Kept.Total > 0);
        _undo.Undo();
        var undone = Take();
        AssertWorld(before, undone);
        Assert.Equal(before.Settings, undone.Settings);
        Assert.Equal(before.Bridges, undone.Bridges);
        _undo.Redo();
        AssertWorld(after, Take());
        Assert.Equal(after.Settings, Take().Settings);
    }

    [Theory]
    [MemberData(nameof(TakeDowns))]
    public void A_run_that_stops_after_the_take_down_puts_everything_back(string run)
    {
        Everything();
        Keep(Box);
        var before = Take();

        Assert.False(_edits.Run(_world, "Test", s =>
        {
            TakeDown(run, s);
            throw new OperationCanceledException();
        }));

        var now = Take();
        AssertWorld(before, now);
        Assert.Equal(before.Settings, now.Settings);
        Assert.Equal(before.Bridges, now.Bridges);
    }

    [Fact]
    public void The_changes_say_what_stayed_and_what_went()
    {
        Everything();
        Keep(Box);

        StageRun<TownPlanResult> run = null!;
        Run(s => run = _stages.ReplanTowns(s));

        Assert.Equal(new KeptItems(Towns: 1, Groups: 1, Features: 1, Highways: 2, Wilderness: 1, Spawns: 1, Bridges: 1), run.Changes.Kept);
        Assert.Equal((1, 1, 1, 2, 2, 1, 1), (run.Changes.Towns, run.Changes.Groups, run.Changes.Features, run.Changes.Highways, run.Changes.Wilderness,
            run.Changes.Spawns, run.Changes.BridgesRebuilt));
        // The town in the area is still a town of the stage.
        Assert.Equal([4, 2], Assert.Single(_settings.Sites, t => t.Built).Cells[0]);
        Assert.Single(_settings.PlacedFeatures);
        Assert.Equal(2, _bridges.Count);
    }

    [Fact]
    public void Without_keep_areas_nothing_stays_and_there_is_no_region()
    {
        Everything();
        Assert.Null(Region());
        StageChanges changes = null!;
        Run(s => changes = _stages.Remove(GeneratorStage.Highways, s));
        Assert.Equal(new StageChanges(Highways: 2, Wilderness: 3, Spawns: 2), changes);
        Assert.Empty(_settings.PlacedRoads);
        Assert.Empty(_settings.PlacedWilderness);
    }

    // ---- cut roads ----

    /// <summary>
    /// Outside the region the roads are as they were in <paramref name="bare"/>, and so is the ground under the tails of the cut roads
    /// and POIs, which end less than 50 m away. The water is back where no tail is above it.
    /// </summary>
    private void AssertOutside(KeptRegion region, State bare)
    {
        ushort[] heights = WithoutTails(region);
        for (int i = 0; i < Size * Size; i++)
        {
            int x = i % Size, z = i / Size;
            if (region.Contains(x, z)) continue;
            Assert.True(bare.Height[i] == heights[i], $"The old ground isn't back at {x}, {z}: {bare.Height[i]}, not {heights[i]}.");
            if (region.ShareNear(x, z, StandingGround.TailLength) == 0) Assert.True(bare.Height[i] == _world.Height.Data[i], $"There is a tail at {x}, {z}.");
            Assert.True(bare.Roads[i] == _world.Roads!.Data[i], $"There is a road at {x}, {z}.");
            Assert.True(bare.Water[i] == _world.Water!.Data[i] || _world.Water.Data[i] == 0 && World.HeightToMetres(_world.Height.Data[i]) - 0.5f > bare.Water[i],
                $"The water differs at {x}, {z}.");
        }
    }

    /// <summary>The heights outside the region once the tails go, the newest first, and before them what a tool bridge took over of them.</summary>
    private ushort[] WithoutTails(KeptRegion region)
    {
        ushort[] heights = [.. _world.Height.Data];
        foreach (var run in _bridges.SelectMany(b => b.Grounds).Reverse().SelectMany(GroundRecord.ReadRuns).Where(r => r.Kind == 4))
            for (int i = 0; i < run.Count; i++)
                if (heights[run.X0 + i + run.Z * Size] == run.Values[2 * i + 1]) heights[run.X0 + i + run.Z * Size] = (ushort)run.Values[2 * i];
        foreach (var piece in StandingGround.NewestFirst(_settings).OfType<IOrderedGround>())
            foreach (var run in GroundRecord.ReadRuns(piece.Tail ?? []))
                for (int i = 0; i < run.Count; i++)
                {
                    if (region.Contains(run.X0 + i, run.Z)) continue;
                    ref ushort height = ref heights[run.X0 + i + run.Z * Size];
                    Assert.True(height == run.Values[2 * i + 1], $"The tail doesn't match the ground at {run.X0 + i}, {run.Z}.");
                    height = (ushort)run.Values[2 * i];
                }
        return heights;
    }

    /// <summary>
    /// Outside the region no step between two cells is more than <paramref name="extra"/> m higher than the highest one within 2 m in
    /// one of <paramref name="built"/>.
    /// </summary>
    private void AssertNoNewSteps(KeptRegion? region, float extra, params State[] built)
    {
        int limit = (int)(extra * 257);
        var now = _world.Height.Data;
        for (int z = 2; z < Size - 3; z++)
            for (int x = 2; x < Size - 3; x++)
                foreach (int side in new[] { 1, Size })
                {
                    int i = x + z * Size, step = Math.Abs(now[i] - now[i + side]);
                    if (step <= limit || region is not null && region.Contains(x, z) && region.Contains((i + side) % Size, (i + side) / Size)) continue;
                    int before = built.Max(b => Enumerable.Range(-2, 5).Max(dz => Enumerable.Range(-2, 5).Max(dx =>
                    {
                        int n = i + dx + dz * Size;
                        return Math.Max(Math.Abs(b.Height[n] - b.Height[n + 1]), Math.Abs(b.Height[n] - b.Height[n + Size]));
                    })));
                    Assert.True(step <= before + limit, $"There is a step of {step / 257f} m at {x}, {z}, where it was {before / 257f} m.");
                }
    }

    private static GridRect Around(GridRect r, int reach) => new(r.X0 - reach, r.Z0 - reach, r.X1 + reach, r.Z1 + reach);

    [Theory]
    [InlineData(6)]
    [InlineData(-5)]
    [InlineData(0)]
    public void A_cut_highway_gives_the_old_ground_back_outside_and_comes_out_exactly_later(float rise)
    {
        var bare = Take();
        Highway(rise, new(60, 520), new(980, 520));
        Highway(rise, new(300, 60), new(700, 980));
        Poi(850, 700, rise / 2, new(850, 710), new(700, 610), new(560, 600));
        Keep(Box);
        var region = Region();
        var built = Take();

        Run(s => _stages.Remove(GeneratorStage.Highways, s));

        AssertKept(region, built, [], []);
        var cut = Take();
        AssertOutside(region, bare);
        AssertNoNewSteps(region, 0.3f, bare, built);

        // Taking it down again changes nothing.
        Run(s => _stages.Remove(GeneratorStage.Highways, s));
        AssertWorld(cut, Take());
        Assert.Equal(cut.Settings, Take().Settings);

        Keep();
        Run(s => _stages.Remove(GeneratorStage.Highways, s));
        AssertWorld(bare, Take());
        Assert.Empty(_settings.PlacedRoads);
        Assert.Empty(_settings.PlacedWilderness);
    }

    /// <summary>The bank and the cut run out over 50 m from the edge, also round the corner of the area.</summary>
    [Theory]
    [InlineData(6)]
    [InlineData(-5)]
    public void A_cut_road_ends_in_a_slope(float rise)
    {
        Ground((_, _) => 45);
        Highway(rise, new(60, 636), new(980, 636));
        Keep(Box);
        Run(s => _stages.Remove(GeneratorStage.Highways, s));

        float Change(int x, int z) => (_world.Height[x, z] / 257f - 45) / rise;
        Assert.InRange(Change(639, 636), 0.99f, 1.01f);
        Assert.InRange(Change(640, 636), 0.99f, 1.01f);
        Assert.InRange(Change(664, 636), 0.45f, 0.55f);
        Assert.Equal(0, Change(690, 636));
        // 30 m along x and 4 m along z from the corner.
        Assert.Equal(Change(669, 643), Change(370, 643), 0.01f);
        for (int x = 640; x < 690; x++)
        {
            Assert.InRange(Change(x + 1, 636), Change(x, 636) - 0.04f, Change(x, 636));
            Assert.Equal(0, _world.Roads![x, 636]);
        }
    }

    /// <summary>The ground of a POI and its gravel road fit each other, so when one of them is cut, both end in a slope.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_poi_and_its_road_are_cut_together(bool road)
    {
        var bare = Take();
        // The road comes out of the area to a POI beside it, or leads away from a POI whose bank is in it.
        if (road) Poi(658, 473, 6, new(658, 473), new(626, 522));
        else Poi(645, 500, 6, new(676, 515), new(760, 515));
        Keep(Box);
        var region = Region();
        var built = Take();
        Assert.NotEqual(road, GroundRecord.ReachesInto(_settings.PlacedWilderness[0].Ground, region));
        Assert.Equal(road, GroundRecord.ReachesInto(_settings.PlacedWilderness[0].Road!.Ground, region));
        Run(s => _stages.Remove(GeneratorStage.Wilderness, s));

        AssertOutside(region, bare);
        AssertNoNewSteps(region, 0.3f, bare, built);
        var left = Assert.Single(_settings.PlacedWilderness);
        Assert.NotNull(left.Tail);
        Assert.NotNull(left.Road?.Tail);
        Keep();
        Run(s => _stages.Remove(GeneratorStage.Wilderness, s));
        AssertWorld(bare, Take());
    }

    /// <summary>A highway over the tail of a gravel road goes down with it when the area is gone.</summary>
    [Theory]
    [InlineData(6)]
    [InlineData(-5)]
    public void A_road_over_a_tail_moves_with_the_ground(float gravel)
    {
        var bare = Take();
        Poi(850, 700, gravel, new(850, 710), new(700, 520), new(300, 520));
        Keep(Box);
        Run(s => _stages.Remove(GeneratorStage.Wilderness, s));
        var cut = Take();
        Highway(1, new(665, 60), new(665, 980));
        var built = Take();
        Keep();
        Run(s => _stages.Remove(GeneratorStage.Wilderness, s));
        Assert.Empty(_settings.PlacedWilderness);
        Assert.NotEqual(built.Height[665 + 520 * Size], _world.Height[665, 520]);
        Assert.Equal(built.Roads[665 + 520 * Size], _world.Roads![665, 520]);
        AssertNoNewSteps(null, 0.3f, bare, cut, built);
        Run(s => _stages.Remove(GeneratorStage.Highways, s));
        AssertWorld(bare, Take());
    }

    /// <summary>A tail somewhere else doesn't change how whole roads that cross come down.</summary>
    [Theory]
    [InlineData(5, 3)]
    [InlineData(-4, 6)]
    public void Whole_roads_that_cross_come_down_beside_a_tail(float under, float over)
    {
        var bare = Take();
        Highway(6, new(60, 520), new(980, 520));
        Keep(Box);
        Run(s => _stages.Remove(GeneratorStage.Highways, s));
        Assert.True(StandingGround.HasTails(_settings));
        Highway(under, new(300, 850), new(980, 850));
        Highway(over, new(800, 700), new(800, 980));
        Keep();
        Run(s => _stages.Remove(GeneratorStage.Highways, s));
        Assert.Empty(_settings.PlacedRoads);
        AssertWorld(bare, Take());
    }

    /// <summary>
    /// A POI and its gravel road stay in an area that goes later, and a new highway crosses the road. So the wilderness is older than the
    /// highway, though no area and no tail tells so any more: only the order does.
    /// </summary>
    [Fact]
    public void A_highway_over_a_road_that_stayed_comes_down_first_when_the_area_is_gone()
    {
        var bare = Take();
        Poi(450, 450, 2, new(450, 460), new(520, 480), new(600, 600));
        Keep(Box);
        Run(s => _stages.Remove(GeneratorStage.Wilderness, s));
        Assert.Single(_settings.PlacedWilderness);
        Assert.False(StandingGround.HasTails(_settings));
        Highway(2, new(60, 480), new(980, 480));
        Keep();
        Remove(GeneratorStage.Features);
        Assert.True(_settings.PlacedRoads[0].BuildOrder > _settings.PlacedWilderness[0].Road!.BuildOrder);
        Run(s => _stages.Remove(GeneratorStage.Highways, s));
        AssertWorld(bare, Take());
    }

    /// <summary>
    /// A highway over the gravel that stayed of a cut road, or a country road with the same paint. The gravel under it comes out with
    /// its road, whichever goes first.
    /// </summary>
    [Theory]
    [InlineData(RoadType.Asphalt, false)]
    [InlineData(RoadType.Asphalt, true)]
    [InlineData(RoadType.Gravel, false)]
    [InlineData(RoadType.Gravel, true)]
    public void The_paint_under_a_newer_road_comes_out_with_its_own_road(RoadType type, bool wildFirst)
    {
        var bare = Take();
        Vector2[] line = [new(520, 60), new(520, 980)];
        void Build() => Run(s =>
        {
            s.TouchList(_settings.PlacedRoads, r => r.Clone(), GridRect.Empty);
            _settings.PlacedRoads.Add(Lay(s, type, 2, line));
            _settings.Done.Add(GeneratorStage.Highways);
        });
        Build();
        byte[] alone = [.. _world.Roads!.Data];
        _undo.Undo();

        Poi(750, 520, 6, new(750, 530), new(640, 520), new(450, 520));
        Keep(Box);
        Run(s => _stages.Remove(GeneratorStage.Wilderness, s));
        Assert.NotNull(Assert.Single(_settings.PlacedWilderness).Road?.Tail);
        Keep();
        Build();
        if (wildFirst)
        {
            Run(s => _stages.Remove(GeneratorStage.Wilderness, s));
            Assert.Empty(_settings.PlacedWilderness);
            Assert.Equal(alone, _world.Roads!.Data);
        }
        Run(s => _stages.Remove(GeneratorStage.Highways, s));
        AssertWorld(bare, Take());
    }

    /// <summary>Two highways that meet beside the edge, in a project from when the records only had the change of the ground.</summary>
    [Theory]
    [InlineData(645)]
    [InlineData(700)]
    public void Roads_with_old_records_come_out_exactly(int x)
    {
        var bare = Take();
        Highway(5, new(60, 520), new(980, 520));
        Highway(3, new(x, 300), new(620, 560));
        void Cut()
        {
            Keep(Box);
            Run(s => _stages.Remove(GeneratorStage.Highways, s));
        }
        Cut();
        ushort[] cut = [.. _world.Height.Data];
        _undo.Undo();
        _undo.Undo();
        ToOldRecords();
        Cut();
        Assert.Equal(2, _settings.PlacedRoads.Count);
        // The same slopes as with the records of today.
        Assert.Equal(cut, _world.Height.Data);
        AssertOutside(Region(), bare);
        Keep();
        Run(s => _stages.Remove(GeneratorStage.Highways, s));
        AssertWorld(bare, Take());
    }

    /// <summary>Two cut roads and an area that moves along them, and then goes.</summary>
    [Fact]
    public void A_moved_area_cuts_what_was_left_again()
    {
        var bare = Take();
        Highway(6, new(60, 520), new(980, 520));
        Poi(850, 700, -4, new(850, 710), new(700, 540), new(300, 540));
        State[] built = [bare, Take()];
        foreach (var box in new GridRect[] { Box, new(480, 400, 640, 640), new(480, 400, 560, 640), new(540, 500, 900, 600), new(700, 400, 760, 640) })
        {
            Keep(box);
            var region = Region();
            var before = Take();
            Run(s => _stages.Remove(GeneratorStage.Highways, s));
            AssertKept(region, before, [], []);
            AssertOutside(region, bare);
            AssertNoNewSteps(region, 0.3f, built);
        }
        Keep();
        Run(s => _stages.Remove(GeneratorStage.Highways, s));
        AssertWorld(bare, Take());
    }

    /// <summary>Roads and POIs in a random order, with cuts and moved areas between them. New ones stay out of the areas.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    public void Any_order_of_building_and_cutting_comes_out_exactly(int seed)
    {
        var random = new Random(seed);
        var bare = Take();
        List<State> built = [bare];
        GridRect NewBox()
        {
            int x = random.Next(25, 75) * 8, z = random.Next(25, 75) * 8;
            return new(x, z, x + random.Next(10, 30) * 8, z + random.Next(10, 30) * 8);
        }
        Vector2 Point() => new(random.Next(60, 960), random.Next(60, 960));
        for (int round = 0; round < 6; round++)
        {
            var region = Region();
            for (int i = 0; i < 2; i++)
            {
                bool highway = random.Next(2) == 0;
                if (highway) Highway(random.Next(-6, 9), Point(), Point());
                else
                {
                    var at = Point();
                    Poi((int)at.X, (int)at.Y, random.Next(-6, 9), at, Point());
                }
                byte[][] grounds = highway ? [_settings.PlacedRoads[^1].Ground] : [_settings.PlacedWilderness[^1].Ground, _settings.PlacedWilderness[^1].Road!.Ground];
                if (region is not null && grounds.SelectMany(GroundRecord.ChangedCells).Any(region.Overlaps)) _undo.Undo();
                else built.Add(Take());
            }
            if (round is 0 or 2 or 4) Keep(NewBox(), NewBox());
            region = Region();
            var before = Take();
            string[] prefabs = PrefabsIn(region);
            Run(s => _stages.Remove(random.Next(2) == 0 ? GeneratorStage.Highways : GeneratorStage.Wilderness, s));
            AssertKept(region, before, prefabs, []);
            AssertNoNewSteps(region, 0.45f, [.. built]);
        }
        Keep();
        foreach (var stage in new[] { GeneratorStage.Wilderness, GeneratorStage.Highways }) Run(s => _stages.Remove(stage, s));
        AssertWorld(bare, Take());
        Assert.Empty(_settings.PlacedRoads);
        Assert.Empty(_settings.PlacedWilderness);
    }

    [Fact]
    public void The_distance_to_the_areas_is_exact()
    {
        Keep(new(130, 200, 200, 216), new(320, 320, 520, 520), new(900, 1000, 1024, 1024));
        Run(s =>
        {
            GeneratorEditState.Touch(s, _settings);
            _settings.KeepAreas = [.. _settings.KeepAreas, KeepArea.Outline([new(600, 100), new(800, 140), new(640, 300)])];
        });
        var region = Region();
        var edge = new List<(int X, int Z)>();
        for (int z = 0; z < Size; z++)
            for (int x = 0; x < Size; x++)
                if (region.Contains(x, z) && (x == 0 || z == 0 || x == Size - 1 || z == Size - 1 || !region.Contains(x - 1, z) || !region.Contains(x + 1, z)
                    || !region.Contains(x, z - 1) || !region.Contains(x, z + 1))) edge.Add((x, z));
        for (int z = 3; z < Size; z += 13)
            for (int x = 5; x < Size; x += 11)
            {
                if (region.Contains(x, z)) continue;
                int nearest = edge.Min(e => (e.X - x) * (e.X - x) + (e.Z - z) * (e.Z - z));
                var found = region.Distances.Nearest(x, z);
                if (nearest >= KeptDistance.Reach * KeptDistance.Reach) Assert.Null(found);
                else Assert.Equal(nearest, (found!.Value.X - x) * (found.Value.X - x) + (found.Value.Z - z) * (found.Value.Z - z));
            }
    }

    [Fact]
    public void A_cut_road_keeps_the_points_inside()
    {
        Highway(3, new(60, 520), new(500, 520), new(980, 520));
        Keep(Box);
        Run(s => _stages.Remove(GeneratorStage.Highways, s));

        var road = Assert.Single(_settings.PlacedRoads);
        Assert.Equal(3, road.Points.Count);
        Assert.InRange(road.Points[0][0], 400, 400.5f);
        Assert.Equal([500f, 520f], road.Points[1]);
        Assert.InRange(road.Points[2][0], 639.5f, 640);
        Assert.NotEmpty(GroundRecord.RoadRuns(road.Ground));
        Assert.All(GroundRecord.RoadRuns(road.Ground), run => Assert.True(run.X0 >= 400 && run.X0 + run.Count <= 640));
    }

    [Fact]
    public void A_road_through_two_keep_areas_stays_in_two_stretches()
    {
        var bare = Take();
        Highway(3, new(60, 520), new(980, 520));
        Keep(new(200, 480, 280, 560), new(600, 480, 680, 560));
        Run(s => _stages.Remove(GeneratorStage.Highways, s));

        Assert.Equal(2, _settings.PlacedRoads.Count);
        Assert.InRange(_settings.PlacedRoads[0].Points[^1][0], 279.5f, 280);
        Assert.InRange(_settings.PlacedRoads[1].Points[0][0], 600, 600.5f);
        Run(s => _stages.Remove(GeneratorStage.Highways, s));
        Assert.Equal(2, _settings.PlacedRoads.Count);

        // One area goes: its road goes with the next take-down. The other one stays, and the first entry holds the ground of both.
        Keep(new GridRect(600, 480, 680, 560));
        Run(s => _stages.Remove(GeneratorStage.Highways, s));
        Assert.InRange(Assert.Single(_settings.PlacedRoads, r => r.Points.Count > 0).Points[0][0], 600, 600.5f);
        Assert.Equal(0, _world.Roads![240, 520]);
        Assert.NotEqual(0, _world.Roads![640, 520]);
        Keep();
        Run(s => _stages.Remove(GeneratorStage.Highways, s));
        Assert.Empty(_settings.PlacedRoads);
        AssertWorld(bare, Take());
    }

    [Fact]
    public void Gravel_roads_of_pois_on_either_side_are_cut_and_come_out_exactly_later()
    {
        var bare = Take();
        var inside = Poi(450, 440, 3, new(465, 440), new(440, 425), new(280, 430));
        var outside = Poi(850, 470, 3, new(850, 480), new(700, 475), new(560, 470));
        outside.ByHand = true;
        Keep(Box);
        var region = Region();
        Assert.True(region.Keeps(inside));
        Assert.False(region.Keeps(outside));
        var built = Take();
        string[] prefabs = PrefabsIn(region);

        StageChanges changes = null!;
        Run(s => changes = _stages.Remove(GeneratorStage.Wilderness, s));

        AssertKept(region, built, prefabs, []);
        Assert.Equal(1, changes.Wilderness);
        // The rest of the other POI is only a road.
        Assert.Equal((1, 1), (changes.Kept.Wilderness, changes.Kept.Highways));
        Assert.Single(_world.Prefabs);
        Assert.Contains(inside, _settings.PlacedWilderness);
        Assert.InRange(inside.Road!.Points[^1][0], 400, 400.5f);
        var rest = Assert.Single(_settings.PlacedWilderness, p => p != inside);
        Assert.Equal((true, false, 0), (rest.Drawn, rest.ByHand, rest.Prefabs.Count));
        Assert.InRange(rest.Road!.Points[0][0], 639.5f, 640);

        // Only the POI outside counts as removed, and what is left of it doesn't count again.
        _undo.Undo();
        foreach (int count in new[] { 1, 0 })
        {
            var again = Region();
            Run(s => Assert.Equal(count, WildernessStage.Remove(_world, _settings.PlacedWilderness, _settings.PlacedWilderness, s, Library,
                PlacedGroupSites.Read(_world, Library).With(again), region: again)));
        }
        _undo.Undo();
        _undo.Undo();
        Run(s => _stages.Remove(GeneratorStage.Wilderness, s));
        AssertOutside(region, bare);

        Keep();
        Run(s => _stages.Remove(GeneratorStage.Wilderness, s));
        AssertWorld(bare, Take());
        Assert.Empty(_settings.PlacedWilderness);
    }

    [Fact]
    public void The_bank_of_a_poi_beside_the_edge_stays_inside_and_goes_with_the_area()
    {
        var bare = Take();
        Poi(645, 500, 0);
        Keep(Box);
        var region = Region();
        var built = Take();

        Run(s => _stages.Remove(GeneratorStage.Wilderness, s));

        AssertKept(region, built, [], []);
        Assert.Empty(_world.Prefabs);
        Assert.Contains(Enumerable.Range(0, Size * Size), i => _world.Height.Data[i] != bare.Height[i] && region.Contains(i % Size, i / Size));
        AssertOutside(region, bare);
        Keep();
        Run(s => _stages.Remove(GeneratorStage.Wilderness, s));
        AssertWorld(bare, Take());
    }

    /// <summary>The level ground of a prefab that stays slopes to the ground that comes back, but not into the region.</summary>
    [Fact]
    public void A_loose_prefab_on_a_road_along_the_edge_changes_nothing_inside()
    {
        Poi(850, 470, 3, new(850, 700), new(648, 600), new(648, 350));
        var pad = new GridRect(648, 460, 678, 490);
        Run(s =>
        {
            int ground = PrefabPlacer.MedianGround(_world, pad);
            PrefabPlacer.Flatten(_world, pad, ground, PrefabPlacer.PoiBlend, s, library: Library);
            s.TouchList(_world.Prefabs, p => p.Clone(), pad);
            _world.Prefabs.Add(new PrefabInstance { Name = Shop.Name, Position = new Int3(_world.GridToWorld(pad.X0), ground, _world.GridToWorld(pad.Z0)) });
        });
        Keep(Box);
        var region = Region();
        Assert.False(region.Overlaps(pad));
        var built = Take();
        string[] prefabs = PrefabsIn(region);

        Run(s => _stages.Remove(GeneratorStage.Wilderness, s));

        AssertKept(region, built, prefabs, []);
        Assert.Single(_world.Prefabs);
        Assert.Equal(built.Height[pad.X0 + pad.Z0 * Size], _world.Height[pad.X0, pad.Z0]);
    }

    [Fact]
    public void Ground_changed_by_hand_beside_a_cut_stays()
    {
        Highway(6, new(60, 520), new(980, 520));
        Run(s =>
        {
            s.Touch(_world.Height, new GridRect(385, 515, 395, 525));
            for (int z = 515; z < 525; z++) for (int x = 385; x < 395; x++) _world.Height[x, z] = World.MetresToHeight(58);
        });
        Keep(Box);
        Run(s => _stages.Remove(GeneratorStage.Highways, s));
        for (int z = 515; z < 525; z++) for (int x = 385; x < 395; x++) Assert.Equal(World.MetresToHeight(58), _world.Height[x, z]);
    }

    /// <summary>The lake's shore is just outside the area, and a road goes through it on a bank or in a cut below the surface.</summary>
    [Theory]
    [InlineData(8)]
    [InlineData(-10)]
    public void The_water_and_the_ground_of_a_lake_beside_a_cut_come_back(float rise)
    {
        for (int i = 0; i < Size * Size; i++) _world.Height.Data[i] = World.MetresToHeight(32);
        var lake = Lake(308, 520, 180, ground: 32);
        int level = lake.WaterLevel;
        var filled = Take();
        Highway(rise, new(60, 520), new(980, 520));
        // As a run of the Features stage leaves it with the bank in place.
        Run(s =>
        {
            s.Touch(_world.Water!, new GridRect(0, 0, Size, Size));
            s.TouchList(_settings.PlacedFeatures, f => f.Clone(), GridRect.Empty);
            var dry = new List<int[]>();
            foreach (var run in lake.Water)
                for (int x = run[1]; x < run[2]; x++)
                    if (World.HeightToMetres(_world.Height[x, run[0]]) - 0.5f > level) _world.Water![x, run[0]] = 0;
                    else dry.Add([run[0], x, x + 1]);
            lake.Water = dry;
        });
        Keep(Box);
        var region = Region();
        Assert.False(region.Keeps(lake));
        var built = Take();
        Run(s => _stages.Remove(GeneratorStage.Highways, s));

        AssertKept(region, built, [], []);
        Assert.True(filled.Water[308 + 520 * Size] == level && _world.Water![308, 520] == level, "The water is not back.");
        AssertOutside(region, filled);
        Keep();
        Run(s => _stages.Remove(GeneratorStage.Highways, s));
        AssertWorld(filled, Take());
    }

    /// <summary>
    /// Highways and gravel roads that are cut near each other: the ground outside is the same whatever comes down next, and as
    /// often as it does.
    /// </summary>
    [Theory]
    // Parallel, on banks and in cuts. The first is on the highway, the next ones run 15 m and 40 m beside it.
    [InlineData(8, 8, 520, false)]
    [InlineData(3, 3, 535, false)]
    [InlineData(4, 4, 535, false)]
    [InlineData(-5, -5, 535, false)]
    [InlineData(8, 8, 535, false)]
    [InlineData(6, -6, 545, false)]
    [InlineData(8, 4, 545, false)]
    [InlineData(8, 8, 560, false)]
    [InlineData(-6, 5, 560, false)]
    // The gravel road leaves the highway inside the area.
    [InlineData(1.5f, 1.5f, 545, true)]
    [InlineData(3, 1, 560, true)]
    [InlineData(3, 3, 560, true)]
    [InlineData(3, 3, 640, true)]
    [InlineData(-3, -2, 550, true)]
    public void Roads_cut_beside_each_other_leave_the_same_ground_in_any_order(float rise, float gravel, int z, bool fork)
    {
        var bare = Take();
        Highway(rise, new(60, 520), new(980, 520));
        Poi(850, 700, gravel, new(850, 710), new(700, z), fork ? new(540, 520) : new(300, z));
        Keep(Box);
        var region = Region();
        var built = Take();

        Run(s => _stages.Remove(GeneratorStage.Highways, s));
        AssertKept(region, built, [], []);
        AssertOutside(region, bare);
        var cut = Take();
        foreach (var stage in new[] { GeneratorStage.Wilderness, GeneratorStage.Wilderness, GeneratorStage.Highways, GeneratorStage.Wilderness })
        {
            Run(s => _stages.Remove(stage, s));
            AssertWorld(cut, Take());
            Assert.Equal(cut.Settings, Take().Settings);
        }
        Run(s => _stages.Wilderness(s));
        AssertWorld(cut, Take());

        // Without the area, the wilderness leaves the highway as it is.
        Keep();
        Run(s => _stages.Remove(GeneratorStage.Wilderness, s));
        Assert.Empty(_settings.PlacedWilderness);
        AssertOutside(region, bare);
        Run(s => _stages.Remove(GeneratorStage.Highways, s));
        AssertWorld(bare, Take());
    }

    /// <summary>The gravel road is cut while the highway beside it stands whole, and the highway comes down later.</summary>
    [Theory]
    [InlineData(8, 6, 545)]
    [InlineData(8, 6, 560)]
    [InlineData(-5, 4, 545)]
    public void A_road_cut_later_gives_the_ground_that_cutting_both_at_once_does(float rise, float gravel, int z)
    {
        var bare = Take();
        Highway(rise, new(60, 520), new(980, 520));
        Poi(850, 700, gravel, new(850, 710), new(700, z), new(300, z));
        Keep(Box);
        Run(s => _stages.Remove(GeneratorStage.Highways, s));
        var both = Take();
        _undo.Undo();
        Run(s => _stages.Remove(GeneratorStage.Wilderness, s));
        Run(s => _stages.Remove(GeneratorStage.Highways, s));
        AssertWorld(both, Take());
        Keep();
        Run(s => _stages.Remove(GeneratorStage.Highways, s));
        AssertWorld(bare, Take());
    }

    /// <summary>A road is cut, and later a new one is built over the place where the rest of it was, outside the area.</summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void A_road_built_over_an_old_cut_comes_out_exactly(bool oldHighway, bool newHighway)
    {
        var bare = Take();
        if (oldHighway) Highway(8, new(60, 520), new(980, 520));
        else Poi(850, 700, 8, new(850, 710), new(700, 520), new(300, 520));
        Keep(Box);
        var region = Region();
        Run(s => _stages.Remove(GeneratorStage.Highways, s));
        var cut = Take();
        for (int i = 0; i < 3; i++)
        {
            if (newHighway) Highway(2, new(700, 60), new(700, 980));
            else Poi(850, 820, 2, new(850, 830), new(700, 830), new(700, 300));
            Run(s => _stages.Remove(GeneratorStage.Highways, s));
            AssertWorld(cut, Take());
            AssertOutside(region, bare);
        }
        Keep();
        Run(s => _stages.Remove(GeneratorStage.Highways, s));
        AssertWorld(bare, Take());
    }

    /// <summary>The Highways stage runs several times beside the rest of a gravel road that was cut before.</summary>
    [Theory]
    [InlineData(6)]
    [InlineData(3)]
    [InlineData(-4)]
    public void Highways_built_again_and_again_beside_an_old_cut_come_out_exactly(float gravel)
    {
        Town(4, 0);
        Town(4, 5);
        Town(0, 5);
        var bare = Take();
        Poi(850, 560, gravel, new(850, 570), new(700, 550), new(250, 550));
        Keep(new GridRect(400, 480, 520, 600));
        var region = Region();
        Run(s => _stages.Remove(GeneratorStage.Highways, s));
        var cut = Take();
        string rest = JsonSerializer.Serialize(Assert.Single(_settings.PlacedWilderness));

        State? built = null;
        for (int i = 0; i < 3; i++)
        {
            Run(s => _stages.Highways(s));
            Assert.NotEmpty(_settings.PlacedRoads);
            Assert.All(_settings.PlacedRoads, r => Assert.False(region.Overlaps(GroundRecord.BoundsOf(r.Ground)), "The new road is in the area."));
            if (built is not null) AssertWorld(built, Take());
            built = Take();
        }
        Assert.Equal(rest, JsonSerializer.Serialize(Assert.Single(_settings.PlacedWilderness)));
        Run(s => _stages.Remove(GeneratorStage.Highways, s));
        AssertWorld(cut, Take());
        AssertOutside(region, bare);
        Keep();
        Run(s => _stages.Remove(GeneratorStage.Highways, s));
        AssertWorld(bare, Take());
    }

    /// <summary>A tool bridge and a change by hand beside the cut ends of two roads stay, and only the change is left at the end.</summary>
    [Fact]
    public void What_is_built_beside_two_cut_roads_stays()
    {
        var bare = Take();
        Highway(8, new(60, 520), new(980, 520));
        Poi(850, 700, 5, new(850, 710), new(700, 545), new(300, 545));
        Keep(Box);
        Run(s => _stages.Remove(GeneratorStage.Highways, s));
        var line = new BridgeLine(true, 660, 570, 4);
        Run(s => BridgeTool.Add(_world, Kit, _bridges, line, BridgeTool.AutoY(_world, line) + 2, s));
        var bridge = Assert.Single(_bridges);
        var hand = new GridRect(380, 520, 390, 530);
        Run(s =>
        {
            s.Touch(_world.Height, hand);
            for (int z = hand.Z0; z < hand.Z1; z++) _world.Height.Row(z)[hand.X0..hand.X1].Fill(World.MetresToHeight(60));
        });
        foreach (var stage in new[] { GeneratorStage.Wilderness, GeneratorStage.Highways, GeneratorStage.Wilderness }) Run(s => _stages.Remove(stage, s));
        Assert.Same(bridge, Assert.Single(_bridges));
        Assert.All(bridge.Prefabs, p => Assert.Contains(_world.Prefabs, p.Matches));

        Run(s => BridgeTool.Remove(_world, _bridges, bridge, s, Library, _settings, _data.Stamps));
        Keep();
        Run(s => _stages.Remove(GeneratorStage.Highways, s));
        for (int z = hand.Z0; z < hand.Z1; z++)
            for (int x = hand.X0; x < hand.X1; x++) bare.Height[x + z * Size] = World.MetresToHeight(60);
        AssertWorld(bare, Take());
    }

    /// <summary>A stage run keeps a bridge that a new ramp could bring to the area, and a Remove doesn't, so the roads are cut in two places.</summary>
    [Fact]
    public void A_road_cut_at_two_different_edges_comes_out_exactly()
    {
        Ground((_, _) => 45);
        var bare = Take();
        Highway(6, new(60, 520), new(980, 520));
        Poi(850, 700, 4, new(850, 710), new(700, 545), new(300, 545));
        var bridge = Bridge(new BridgeLine(true, 700, 460, 4));
        Keep(new GridRect(400, 400, 640, 640), new GridRect(640, 200, 760, 240));
        KeptRegion Now(bool rebuilds) => KeptRegion.Find(_world, _settings, _bridges, Library, _data.Stamps, rebuilds)!;
        // The larger region, which has the bridge.
        var region = Now(true);
        Assert.True(Now(true).Keeps(bridge));
        Assert.False(Now(false).Keeps(bridge));

        Run(s => _stages.ReplanTowns(s));
        AssertOutside(region, bare);
        Assert.Contains(_settings.PlacedRoads, r => r.Points.Any(p => p[0] > 650));
        Run(s => _stages.Remove(GeneratorStage.Highways, s));
        AssertOutside(region, bare);
        Assert.DoesNotContain(_settings.PlacedRoads, r => r.Points.Any(p => p[0] > 650));
        var removed = Take();
        Run(s => _stages.Remove(GeneratorStage.Wilderness, s));
        AssertWorld(removed, Take());
        Run(s => _stages.Wilderness(s));
        AssertOutside(region, bare);
        Run(s => _stages.ReplanTowns(s));
        AssertOutside(region, bare);

        Keep();
        Run(s => BridgeTool.Remove(_world, _bridges, bridge, s, Library, _settings, _data.Stamps));
        Run(s => _stages.Remove(GeneratorStage.Highways, s));
        AssertWorld(bare, Take());
    }

    // ---- new ground ----

    /// <summary>Stages that can make new ground: the stamps are round hills.</summary>
    private GeneratorStages TerrainStages()
    {
        foreach (string kind in new[] { "plains", "hills", "mountains" })
            for (int k = 0; k < 3; k++)
                WriteStamp($"{kind}_0{k}", (x, y) => MathF.Sqrt((x - 64f) * (x - 64) + (y - 64f) * (y - 64)) / 62 is var d && d < 1
                    ? (40 + 12 * MathF.Sin(x / 11f + k), (1 - d) * (1 + d), 0) : (0, 0, 0));
        return new(_world, _settings, new(StampLibrary.Load(_dir), _data.Mixer, Library, BiomeTable.Vanilla), _bridges, tunnels: _tunnels);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void New_ground_fades_into_the_areas_with_the_tails_on_it(bool inArea)
    {
        var stages = TerrainStages();
        var options = new TerrainOptions { Seed = 5, BaseHeight = 38, Shape = new() { Kind = LandShapeKind.Island, Seed = 3, LandPercent = 60 } };
        GridRect? area = inArea ? new GridRect(1, 1, 4, 4) : null;
        var old = Take();
        Run(s => stages.Terrain(s, options.Clone(), area));
        var free = Take();
        _undo.Undo();
        Highway(6, new(60, 520), new(980, 520));
        Poi(850, 700, -4, new(850, 710), new(700, 545), new(300, 545));
        Keep(Box);
        var region = Region();
        var built = Take();

        Run(s => stages.Terrain(s, options.Clone(), area));

        AssertHeld(region, built);
        AssertNoNewSteps(region, 0.6f, old, free, built);
        AssertNoNewWalls(region, old, free);
        var made = Take();
        ushort[] bare = WithoutTails(region);
        for (int i = 0; i < Size * Size; i++)
        {
            int x = i % Size, z = i / Size;
            if (region.Contains(x, z)) continue;
            Assert.Equal(0, made.Roads[i]);
            float share = region.ShareNear(x, z, TerrainStage.Feather);
            if (share == 0) Assert.Equal((free.Height[i], free.Water[i]), (made.Height[i], made.Water[i]));
            // No water needed the ground raised here.
            else if (!inArea) Assert.InRange(bare[i] - (free.Height[i] + (old.Height[i] - free.Height[i]) * share), -1.01f, 1.01f);
        }

        _undo.Undo();
        AssertWorld(built, Take());
        Assert.Equal(built.Settings, Take().Settings);
        _undo.Redo();
        AssertWorld(made, Take());
        // The cut roads come out of the new ground.
        Keep();
        Run(s => _stages.Remove(GeneratorStage.Highways, s));
        Assert.Empty(_settings.PlacedRoads);
        Assert.Empty(_settings.PlacedWilderness);
        for (int i = 0; i < Size * Size; i++)
            if (!region.Contains(i % Size, i / Size)) Assert.True(bare[i] == _world.Height.Data[i], $"The ground differs at {i % Size}, {i / Size}.");
        AssertNoNewSteps(null, 0.6f, old, free, built);
    }

    private void AssertHeld(KeptRegion region, State before)
    {
        for (int i = 0; i < Size * Size; i++)
            if (region.Contains(i % Size, i / Size))
                Assert.True((before.Height[i], before.Water[i], before.Roads[i]) == (_world.Height.Data[i], _world.Water!.Data[i], _world.Roads!.Data[i]),
                    $"The area changed at {i % Size}, {i / Size}.");
    }

    /// <summary>Outside the region no water ends in an open wall, where it did not within 2 m in one of <paramref name="others"/>.</summary>
    private void AssertNoNewWalls(KeptRegion region, params State[] others)
    {
        for (int z = 2; z < Size - 3; z++)
            for (int x = 2; x < Size - 3; x++)
                foreach (int side in new[] { 1, Size })
                {
                    int i = x + z * Size;
                    if (region.Contains(x, z) && region.Contains((i + side) % Size, (i + side) / Size) || !IsWall(_world.Height.Data, _world.Water!.Data, i, side)) continue;
                    Assert.True(others.Any(o => Enumerable.Range(0, 25).Any(k => i - 2 - 2 * Size + k % 5 + k / 5 * Size is var n
                        && (IsWall(o.Height, o.Water, n, 1) || IsWall(o.Height, o.Water, n, Size)))), $"The water ends in a wall at {x}, {z}.");
                }

        static bool IsWall(ushort[] height, byte[] water, int i, int side)
        {
            int j = i + side;
            return water[i] != water[j] && (water[i] > water[j] ? World.HeightToMetres(height[j]) - 0.5f <= water[i] : World.HeightToMetres(height[i]) - 0.5f <= water[j]);
        }
    }

    /// <summary>
    /// A lake (or a hollow without water) across the east edge of the area, on ground at 45 m, and new ground at
    /// <paramref name="land"/> m, which is sea at 40 m where it is lower.
    /// </summary>
    [Theory]
    // The new ground would let the lake out, on land and into lower water.
    [InlineData(true, 30, false, 40)]
    [InlineData(true, 20, true, 44)]
    // It is above the lake, or has the same water.
    [InlineData(true, 48, false, 40)]
    [InlineData(true, 34, true, 40)]
    // The sea would run into the hollow.
    [InlineData(false, 20, true, 0)]
    [InlineData(false, 38, true, 0)]
    public void Water_at_the_edge_joins_or_ground_rises_above_it(bool lake, float land, bool sea, byte level)
    {
        Ground((x, z) => MathF.Sqrt((x - 640f) * (x - 640) + (z - 520f) * (z - 520)) / 70 is var d && d < 1 ? 45 - 11 * (1 - d * d) : 45);
        for (int i = 0; i < Size * Size; i++)
            if (lake && World.HeightToMetres(_world.Height.Data[i]) - 0.5f <= level) _world.Water!.Data[i] = level;
        Keep(Box);
        var region = Region();
        var before = Take();
        Run(s =>
        {
            GridRect all = new(0, 0, Size, Size);
            var edge = new KeptEdge(_world, region, all, s);
            s.Touch(_world.Height, all);
            s.Touch(_world.Water!, all);
            Ground((_, _) => land);
            Array.Clear(_world.Water!.Data);
            edge.Blend(keepsWater: false, default);
            // The new coast is 100 m from the area.
            for (int i = 0; sea && i < Size * Size; i++)
                if (region.ShareNear(i % Size, i / Size, 100) == 0) _world.Water.Data[i] = 40;
            edge.JoinWater(40, null, default);
        });

        AssertHeld(region, before);
        // The sea goes on to where the old ground is higher.
        Assert.Equal(sea ? 40 : 0, _world.Water![735, 420]);
        AssertNoNewWalls(region);
        AssertNoNewSteps(region, 0.75f, before);
        for (int i = 0; i < Size * Size; i++)
            if (region.ShareNear(i % Size, i / Size, TerrainStage.Feather) == 0) Assert.Equal(World.MetresToHeight(land), _world.Height.Data[i]);
    }

    /// <summary>
    /// The land beside the lake is just above its water, and the ground outside just below it. So the lake would run along the edge
    /// to the end of the ground that was raised for it.
    /// </summary>
    [Fact]
    public void Water_does_not_run_along_the_edge_past_the_raised_ground()
    {
        Ground((x, z) => MathF.Sqrt((x - 640f) * (x - 640) + (z - 430f) * (z - 430)) / 25 is var d && d < 1 ? 34 + 6.4f * d : x < 640 ? 40.6f : 40.4f);
        for (int i = 0; i < Size * Size; i++)
            if (MathF.Sqrt(MathF.Pow(i % Size - 640, 2) + MathF.Pow(i / Size - 430, 2)) < 25) _world.Water!.Data[i] = 40;
        Keep(Box);
        var region = Region();
        var before = Take();
        Join(region, (_, _) => 30, (_, _) => false);

        AssertHeld(region, before);
        AssertNoNewWalls(region, before);
        AssertNoNewSteps(region, 0.75f, before);
    }

    /// <summary>
    /// The sea comes in over the low old ground near the area, and there is low dry ground past the end of the blend, or past the end
    /// of the new ground. The Terrain stage leaves that dry without areas, so a rise keeps the sea away from it.
    /// </summary>
    [Theory]
    [InlineData(Size)]
    [InlineData(720)]
    public void The_sea_stays_out_of_low_dry_ground_past_the_blend(int end)
    {
        Ground((x, z) => Box.Contains(x, z) ? 45 : 30);
        Keep(Box);
        var region = Region();
        var before = Take();
        float Land(int x, int z) => z < 390 || x is > 640 and < 860 && z is > 450 and < 590 ? 35 : 60;
        bool IsSea(int x, int z) => z < 390 && (x >= end || region.ShareNear(x, z, TerrainStage.Feather) == 0);
        GridRect run = new(0, 0, end, Size);
        Join(region, Land, IsSea, run);

        AssertHeld(region, before);
        Assert.Equal(40, _world.Water![520, 380]);
        for (int i = 0; i < Size * Size; i++)
            if (!run.Contains(i % Size, i / Size) || region.ShareNear(i % Size, i / Size, TerrainStage.Feather) == 0)
                Assert.Equal((World.MetresToHeight(Land(i % Size, i / Size)), IsSea(i % Size, i / Size) ? 40 : 0), (_world.Height.Data[i], _world.Water.Data[i]));
        // At the end of an area run, the sea there now has nothing to do with the areas.
        AssertNoNewWalls(region);
    }

    /// <summary>
    /// Past the blend the sea ends in an open wall at low dry ground, and it would run along the raised ground to the dry side. No rise
    /// can hold that, so the sea leaves the strip there and stays everywhere else.
    /// </summary>
    [Fact]
    public void Sea_that_no_rise_holds_leaves_only_the_strip_beside_the_dry_ground()
    {
        Ground((x, z) => Box.Contains(x, z) ? 45 : 30);
        Keep(Box);
        var region = Region();
        var before = Take();
        Join(region, (_, z) => z < 390 ? 35 : 60, (x, z) => z < 390 && x < 560 && region.ShareNear(x, z, TerrainStage.Feather) == 0);

        AssertHeld(region, before);
        Assert.Equal(40, _world.Water![450, 300]);
        int walls = 0;
        for (int z = 1; z < 390; z++)
            for (int x = 1; x < Size - 1; x++)
                if (region.ShareNear(x, z, TerrainStage.Feather) is > 0 and < 1 && _world.Water[x, z] == 40)
                    foreach (var (sx, sz) in new[] { (x + 1, z), (x - 1, z), (x, z + 1), (x, z - 1) })
                        if (_world.Water[sx, sz] == 0 && World.HeightToMetres(_world.Height[sx, sz]) - 0.5f <= 40)
                        {
                            Assert.False(region.ShareNear(sx, sz, TerrainStage.Feather) == 0, $"The sea ends beside the dry ground at {x}, {z}.");
                            walls++;
                        }
        Assert.InRange(walls, 0, 40);
    }

    /// <summary>
    /// The area has a lake at its edge that ends in an open wall inside, and low dry ground beside it. The water runs along the edge
    /// from the one to the other, under the raised ground: it leaves the dry side, but for the one cell where it has to end.
    /// </summary>
    [Fact]
    public void Water_leaves_the_strip_beside_low_dry_ground_of_the_area()
    {
        Ground((x, z) => x < 600 || z is < 440 or > 600 ? 45 : 34);
        for (int z = 520; z <= 600; z++) _world.Water!.Row(z)[600..Size].Fill(40);
        Keep(Box);
        var region = Region();
        var before = Take();
        Join(region, (_, _) => 20, (x, z) => region.ShareNear(x, z, 100) == 0);

        AssertHeld(region, before);
        Assert.Equal(40, _world.Water![640, 560]);
        for (int z = 440; z < 510; z++) Assert.Equal(0, _world.Water[640, z]);
        AssertNoNewWalls(region, before);
        AssertNoNewSteps(region, 0.75f, before);
    }

    /// <summary>The ground is raised in tiles of 512 m, and very low ground further on has its effect on both sides of a border.</summary>
    [Fact]
    public void Raised_ground_has_no_step_where_its_tiles_meet()
    {
        Ground((x, z) => MathF.Sqrt((x - 640f) * (x - 640) + (z - 405f) * (z - 405)) / 15 is var d && d < 1 ? 40.6f - 7 * (1 - d * d) : Box.Contains(x, z) ? 45 : 40.6f);
        for (int i = 0; i < Size * Size; i++) if (World.HeightToMetres(_world.Height.Data[i]) - 0.5f <= 40) _world.Water!.Data[i] = 40;
        Keep(Box);
        var region = Region();
        var before = Take();
        Join(region, (_, z) => 34 - 33 * Math.Clamp((z - 640) / 60f, 0, 1), (_, _) => false);
        AssertHeld(region, before);
        AssertNoNewSteps(region, 0.75f, before);
    }

    /// <summary>Sea in the areas is not new sea: what it does at the edge has its own rules.</summary>
    [Fact]
    public void Only_the_sea_it_may_start_from_spreads()
    {
        Ground((_, _) => 30);
        for (int z = 500; z < 540; z++) _world.Water!.Row(z)[500..640].Fill(40);
        byte[] before = [.. _world.Water!.Data];
        GridRect all = new(0, 0, Size, Size);
        Run(s => LandShapes.SpreadSea(_world.Height, _world.Water, all, 40, s, from: (x, z) => !Box.Contains(x, z)));
        Assert.Equal(before, _world.Water.Data);
        Run(s => LandShapes.SpreadSea(_world.Height, _world.Water, all, 40, s, open: (x, z) => z < 600));
        Assert.Equal((40, 0), (_world.Water[800, 599], _world.Water[800, 600]));
    }

    /// <summary>With the sea level at 0 there is no sea, and low ground is just low ground.</summary>
    [Fact]
    public void Without_a_sea_low_ground_stays_as_it_is()
    {
        Ground((x, z) => Box.Contains(x, z) ? 45 : 0.2f);
        Keep(Box);
        var region = Region();
        var before = Take();
        Join(region, (_, _) => 0.2f, (_, _) => false, seaLevel: 0);
        Assert.Equal(before.Height, _world.Height.Data);
        Assert.Equal(before.Water, _world.Water!.Data);
    }

    /// <summary>New ground in some tiles leaves the lakes in them. One beside the area also stays where the old ground does.</summary>
    [Fact]
    public void A_lake_beside_the_area_stays_as_far_as_the_old_ground()
    {
        Ground((x, z) => x is >= 640 and < 740 && z is > 480 and < 560 ? 34 : 45);
        for (int z = 481; z < 560; z++) _world.Water!.Row(z)[640..740].Fill(40);
        Keep(Box);
        var region = Region();
        var before = Take();
        Join(region, (_, _) => 60, (_, _) => false, new(0, 0, 900, Size));
        for (int x = 640; x < 760; x++)
            Assert.Equal(x < 740 && World.HeightToMetres(_world.Height[x, 520]) - 0.5f <= 40 ? 40 : 0, _world.Water![x, 520]);
        Assert.Equal(40, _world.Water![660, 520]);
        AssertNoNewWalls(region, before);
    }

    /// <summary>
    /// A cut road runs along the edge beside a lake, and the new ground is lower than the lake. The ground that holds the lake covers
    /// the road's slope, so nothing is missing from it when the road is gone, and its far side fades into the ground under the slope.
    /// </summary>
    /// <param name="land">The height of the old ground outside, past the lake.</param>
    [Theory]
    [InlineData(-4, 520, 45, Size)]
    [InlineData(-4, 600, 45, Size)]
    [InlineData(10, 520, 45, Size)]
    [InlineData(10, 620, 30, Size)]
    // The slope goes on past the end of an area run.
    [InlineData(10, 620, 30, 612)]
    public void Ground_that_holds_water_stays_whole_without_the_road_beside_it(float rise, int z, float land, int end)
    {
        Ground((x, z) => MathF.Sqrt((x - 640f) * (x - 640) + (z - 480f) * (z - 480)) / 30 is var d && d < 1
            ? 45 - 11 * (1 - d * d) : Box.Contains(x, z) ? 45 : 45 + (land - 45) * Math.Clamp((z - 535) / 30f, 0, 1));
        for (int i = 0; i < 520 * Size; i++) if (World.HeightToMetres(_world.Height.Data[i]) - 0.5f <= 40) _world.Water!.Data[i] = 40;
        var old = Take();
        Highway(rise, new(60, z), new(980, z));
        Keep(Box);
        Run(s => _stages.Remove(GeneratorStage.Highways, s));
        var region = Region();
        var before = Take();
        // It fades out at the end, as the ground of an area run does.
        Join(region, (x, z) => 12 + (World.HeightToMetres(_world.Height[x, z]) - 12) * Math.Clamp((z - end) / 60f + 1, 0, 1),
            (_, _) => false, end == Size ? null : new(0, 0, Size, end), lift: true);

        AssertHeld(region, before);
        AssertNoNewWalls(region, before);
        AssertNoNewSteps(region, 1, old, before);
        var made = Take();
        Keep();
        Run(s => _stages.Remove(GeneratorStage.Highways, s));
        AssertNoNewWalls(region, before);
        AssertNoNewSteps(region, 1, old, before);
        Assert.Equal(made.Water, _world.Water!.Data);
    }

    /// <summary>
    /// New ground up to x = 700 makes the bank of a lake there lower, so the lake would run into the area. The rest of the lake is
    /// past the new ground, so the part on it doesn't dry up.
    /// </summary>
    [Fact]
    public void A_lake_that_goes_on_past_the_new_ground_stays()
    {
        static bool IsLake(int x, int z) => x is >= 665 and < 760 && z is > 480 and < 560;
        static float Old(int x, int z) => z is <= 480 or >= 560 || x >= 760 ? 45 : x < 650 ? 38 : x < 665 ? 40.6f : 35;
        Ground(Old);
        for (int i = 0; i < Size * Size; i++) if (IsLake(i % Size, i / Size)) _world.Water!.Data[i] = 40;
        Keep(Box);
        var region = Region();
        var before = Take();
        Join(region, (x, z) => x < 700 && z is > 480 and < 560 ? 30 : Old(x, z), IsLake, new(0, 0, 700, Size));

        AssertHeld(region, before);
        Assert.Equal(40, _world.Water![698, 520]);
        AssertNoNewWalls(region, before);
    }

    /// <summary>New ground with a sea at 40 m, as the Terrain stage makes it.</summary>
    /// <param name="run">The cells that get new ground, if not all of them.</param>
    /// <param name="lift">There are cut roads near.</param>
    private void Join(KeptRegion region, Func<int, int, float> land, Func<int, int, bool> sea, GridRect? run = null, bool lift = false, byte seaLevel = 40) => Run(s =>
    {
        GridRect all = new(0, 0, Size, Size);
        var tails = lift ? StandingGround.Find(_world, _settings, s, region)!.LiftTails(run ?? all, region) : null;
        var edge = new KeptEdge(_world, region, run ?? all, s);
        s.Touch(_world.Height, all);
        s.Touch(_world.Water!, all);
        Ground(land);
        for (int i = 0; i < Size * Size; i++) _world.Water!.Data[i] = (byte)(sea(i % Size, i / Size) ? seaLevel : 0);
        edge.Blend(keepsWater: run is not null, default);
        edge.JoinWater(seaLevel, tails, default);
    });

    // ---- what stands across the edge ----

    [Fact]
    public void A_town_partly_inside_stays_whole_with_what_stands_on_it()
    {
        var town = Town(4, 2);
        var other = Town(0, 5);
        Keep(Box);
        var region = Region();
        Assert.True(region.Keeps(town));
        Assert.False(region.Keeps(other));
        Assert.True(region.Contains(745, 305));
        Assert.Equal(2, PrefabsIn(region).Length);
        Run(s => _stages.ReplanTowns(s));
        Assert.Equal(town.Cells, Assert.Single(_settings.Sites, t => t.Built).Cells);
        Assert.Equal(2, _world.Prefabs.Count);
    }

    /// <summary>Two tiles side by side from the Town tool or the game are one town.</summary>
    [Fact]
    public void Street_tiles_that_no_stage_placed_stay_as_a_town()
    {
        Run(s =>
        {
            Add(s, Tile, 600, 300, 46);
            Add(s, Tile, 750, 300, 46);
            Add(s, Tile, 0, 0, 46);
        });
        Keep(Box);
        var region = Region();
        Assert.True(region.Contains(890, 310));
        Run(s => TakeDown("terrain", s));
        Assert.Equal(2, _world.Prefabs.Count);
    }

    [Fact]
    public void An_organic_town_stays_whole_when_its_outskirts_reach_in()
    {
        var town = OrganicTown(5, 1, new(600, 300, 900, 450));
        var other = OrganicTown(0, 5, new(0, 600, 300, 900));
        Keep(Box);
        var region = Region();
        Assert.True(region.Keeps(town));
        Assert.True(region.Contains(760, 160), "The street tile outside is part of the town.");
        var before = Take();
        string[] prefabs = PrefabsIn(region);

        Run(s => _stages.ReplanTowns(s));

        AssertKept(region, before, prefabs, []);
        // The plan makes a new entry for it.
        var stays = Assert.Single(_settings.Sites, t => t.Built);
        Assert.Equal(JsonSerializer.Serialize(town.Outskirts), JsonSerializer.Serialize(stays.Outskirts));
        Assert.Null(other.Outskirts);
        Assert.Equal(3, _world.Prefabs.Count);
        // Later it comes down like any other.
        Keep();
        Run(s => _stages.ReplanTowns(s));
        Assert.Empty(_world.Prefabs);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_poi_group_partly_inside_stays_whole_and_is_not_lifted(bool stage)
    {
        var bare = Take();
        var group = Group(560, 655, stage);
        var other = Group(300, 850, stage);
        Highway(3, new(60, 700), new(980, 700));
        Highway(3, new(60, 880), new(980, 880));
        Keep(Box);
        var region = Region();
        Assert.True(region.Keeps(group));
        Assert.False(region.Keeps(other));
        var before = Take();
        string[] prefabs = PrefabsIn(region);
        Assert.Equal(2, prefabs.Length);

        Run(s => _stages.ReplanTowns(s));

        AssertKept(region, before, prefabs, []);
        Assert.Equal(2, _world.Prefabs.Count(p => ReferenceEquals(p.Group, group)));
        Assert.Equal(stage ? 2 : 4, _world.Prefabs.Count);

        Keep();
        Run(s => _stages.Remove(GeneratorStage.Highways, s));
        Run(s => new PrefabGroup(_world, Library, _world.Prefabs, [], bridges: new BridgeOwners(_bridges, _settings.PlacedRoads), wilderness: _settings.PlacedWilderness).Delete(s));
        AssertWorld(bare, Take());
    }

    [Fact]
    public void A_river_partly_inside_stays_whole_with_its_end_lake()
    {
        var bare = Take();
        Feature Part(int x, FeatureKind kind, string stamp) => new() { Kind = kind, Stamp = stamp, X = x, Z = 500, Size = 128, BaseHeight = 45, WaterLevel = 40, Chain = 1 };
        var chain = Press(Part(420, FeatureKind.River, "river_01"), Part(300, FeatureKind.River, "river_01"), Part(180, FeatureKind.Lake, "lake_01"));
        var other = Lake(850, 850, 100);
        Keep(Box);
        var region = Region();
        Assert.All(chain, f => Assert.True(region.Keeps(f)));
        Assert.True(region.Contains(180, 500));
        // Only the cells it changed: not the corners of its stamp.
        Assert.False(region.Contains(300, 455));
        var before = Take();

        StageChanges changes = null!;
        Run(s => changes = _stages.Remove(GeneratorStage.Features, s));

        AssertKept(region, before, [], []);
        Assert.Equal(chain, _settings.PlacedFeatures);
        Assert.Equal((1, 3), (changes.Features, changes.Kept.Features));
        Assert.DoesNotContain(other, _settings.PlacedFeatures);
        // The user's own delete takes it out, also inside.
        Run(s => _stages.DropFeatures(s, [chain[0]]));
        Assert.Empty(_settings.PlacedFeatures);
        AssertWorld(bare, Take());
    }

    [Fact]
    public void A_tool_bridge_partly_inside_is_not_built_again()
    {
        var kept = Bridge(new BridgeLine(false, 590, 610, 6));
        Bridge(new BridgeLine(false, 900, 500, 6));
        Highway(2, new(60, 590), new(500, 590));
        Keep(Box);
        var region = Region();
        Assert.True(region.Keeps(kept));
        var before = Take();
        string[] prefabs = PrefabsIn(region);

        StageChanges changes = null!;
        Run(s => changes = _stages.ReplanTowns(s).Changes);

        AssertKept(region, before, prefabs, []);
        Assert.Same(kept, _bridges[0]);
        Assert.Equal(2, _bridges.Count);
        Assert.Equal((1, 1), (changes.BridgesRebuilt, changes.Kept.Bridges));
    }

    private void Ground(Func<int, int, float> metres)
    {
        for (int z = 0; z < Size; z++)
            for (int x = 0; x < Size; x++) _world.Height[x, z] = World.MetresToHeight(metres(x, z));
    }

    /// <summary>
    /// The bridge stands outside at the end of an embankment on low ground, so its ramp is short. Without the embankment the ramp
    /// built for it again would run down into the area.
    /// </summary>
    [Theory]
    [InlineData(660)]
    [InlineData(670)]
    [InlineData(690)]
    public void A_tool_bridge_whose_new_ramp_could_reach_the_area_is_not_built_again(int start)
    {
        Ground((x, _) => x < start + 20 ? 34 : 42);
        var bare = Take();
        Highway(8, new(60, 520), new(start, 520));
        var line = new BridgeLine(false, 520, start, 6);
        Run(s => BridgeTool.Add(_world, Kit, _bridges, line, BridgeTool.AutoY(_world, line), s));
        var bridge = Assert.Single(_bridges);
        Keep(Box);
        var region = Region();
        Assert.True(region.Keeps(bridge));
        var before = Take();
        string[] prefabs = PrefabsIn(region);

        StageChanges changes = null!;
        Run(s => changes = _stages.ReplanTowns(s).Changes);

        AssertKept(region, before, prefabs, []);
        Assert.Same(bridge, Assert.Single(_bridges));
        Assert.Equal((0, 1), (changes.BridgesRebuilt, changes.Kept.Bridges));

        Keep();
        Run(s => _stages.Remove(GeneratorStage.Highways, s));
        Run(s => BridgeTool.Remove(_world, _bridges, bridge, s, Library, _settings, _data.Stamps));
        AssertWorld(bare, Take());
    }

    /// <summary>The second bridge can't reach the area, but it can reach the first one, which stays.</summary>
    [Fact]
    public void A_bridge_that_stays_brings_the_next_one_within_reach()
    {
        var first = Bridge(new BridgeLine(false, 520, 690, 6));
        var second = Bridge(new BridgeLine(false, 520, 900, 6));
        var beside = Bridge(new BridgeLine(false, 250, 900, 6));
        Assert.True(BridgeTool.RebuildArea(second, Size).X0 > Box.X1);
        Keep(Box);
        var region = Region();
        Assert.Equal((true, true, false), (region.Keeps(first), region.Keeps(second), region.Keeps(beside)));
        _bridges.Remove(first);
        Assert.False(Region().Keeps(second));
    }

    /// <summary>A terrain run drops the bridges near its ground for good (#302), so no new ramp of theirs can reach the area.</summary>
    [Fact]
    public void New_ground_takes_down_a_tool_bridge_that_only_a_new_ramp_brings_in_reach()
    {
        Ground((_, _) => 45);
        var inside = Bridge(new BridgeLine(false, 590, 610, 6));
        var near = Bridge(new BridgeLine(false, 450, 770, 6));
        Keep(Box);
        Assert.True(Region().Keeps(near));

        // On ground far from both, neither goes.
        Run(s => _stages.Terrain(s, area: new GridRect(0, 0, 1, 1)));
        Assert.Equal([inside, near], _bridges);
        Assert.All(_bridges, b => Assert.NotEmpty(b.Prefabs));

        Run(s => TakeDown("terrain", s));
        Assert.Same(inside, Assert.Single(_bridges));
        Assert.Equal(inside.Prefabs.Count, _world.Prefabs.Count);
    }

    /// <summary>A raised ramp stands beside the cut end of a road, and its bank reaches over the road's.</summary>
    [Fact]
    public void A_standing_tool_bridge_beside_a_cut_comes_out_exactly()
    {
        Ground((_, _) => 40);
        var bare = Take();
        Highway(13, new(60, 520), new(645, 520));
        // Its deck is 42 m from the edge, too far to reach the area.
        var line = new BridgeLine(true, 689, 560, 6);
        Run(s => BridgeTool.Add(_world, Kit, _bridges, line, BridgeTool.AutoY(_world, line) + 16, s));
        var bridge = Assert.Single(_bridges);
        Keep(Box);
        Assert.False(Region().Keeps(bridge));
        Assert.True(bridge.Grounds.SelectMany(GroundRecord.ChangedHeights).Min(c => c.X) < Box.X1 + 20);

        Run(s => _stages.Remove(GeneratorStage.Highways, s));
        Run(s => BridgeTool.Remove(_world, _bridges, bridge, s, Library, _settings, _data.Stamps));
        Keep();
        Run(s => _stages.Remove(GeneratorStage.Highways, s));

        Assert.Empty(_settings.PlacedRoads);
        AssertWorld(bare, Take());
    }

    /// <summary>
    /// The outskirts of a Town tool town stand on the bank of an older road. The town stands while the road is cut, and later both
    /// come out exactly.
    /// </summary>
    [Fact]
    public void An_organic_town_drawn_later_beside_a_cut_comes_out_exactly()
    {
        var bare = Take();
        Highway(13, new(60, 520), new(645, 520));
        Run(s =>
        {
            s.TouchList(_settings.DrawnOutskirts, t => t.Clone(), GridRect.Empty);
            var pad = new GridRect(672, 545, 702, 575);
            var town = new TownOutskirts { Area = new(650, 540, 750, 700), Tiles = [[750, 600]] };
            Add(s, Tile, 750, 600, 46);
            town.Ground = GroundRecord.Capture(_world, [Around(pad, 40)], () => PrefabPlacer.Flatten(_world, pad, 52, 25, s, library: Library));
            town.Prefabs = [PlacedPrefab.Of(Add(s, Shop, pad.X0, pad.Z0, 52))];
            _settings.DrawnOutskirts.Add(town);
        });
        Keep(Box);
        Assert.False(Region().Keeps(_settings.DrawnOutskirts[0]));
        var built = Take();
        Run(s => _stages.Remove(GeneratorStage.Highways, s));
        Assert.Equal(built.Height[687 + 560 * Size], _world.Height[687, 560]);
        Run(s =>
        {
            s.TouchList(_settings.DrawnOutskirts, t => t.Clone(), GridRect.Empty);
            s.TouchList(_world.Prefabs, p => p.Clone(), GridRect.Empty);
            var town = Assert.Single(_settings.DrawnOutskirts);
            OutskirtStage.TakeDown(_world, town, s, new GroundTakeDown(_world, Library, s, PlacedGroupSites.Read(_world, Library), standing: null, kept: null,
                over: StandingGround.Find(_world, _settings, s, null)));
            _settings.DrawnOutskirts.Remove(town);
            _world.Prefabs.Clear();
        });
        Keep();
        Run(s => _stages.Remove(GeneratorStage.Highways, s));
        AssertWorld(bare, Take());
    }

    [Fact]
    public void A_stage_bridge_partly_inside_stays_whole()
    {
        Run(s =>
        {
            s.TouchList(_settings.PlacedRoads, r => r.Clone(), GridRect.Empty);
            _settings.PlacedRoads.Add(BridgeOp.Build(_world, new BridgePlan(Kit, false, 480, 380, 6, 45), s));
            _settings.PlacedRoads.Add(BridgeOp.Build(_world, new BridgePlan(Kit, false, 100, 380, 6, 45), s));
        });
        var kept = _settings.PlacedRoads[0];
        Keep(Box);
        var region = Region();
        var before = Take();
        string[] prefabs = PrefabsIn(region);
        Run(s => _stages.Remove(GeneratorStage.Highways, s));
        AssertKept(region, before, prefabs, []);
        Assert.Same(kept, Assert.Single(_settings.PlacedRoads));
        Assert.Equal(kept.Prefabs.Count, _world.Prefabs.Count);
    }

    /// <summary>A feature that waits to be drawn again and holds ground level in the area (#820) goes on waiting.</summary>
    [Fact]
    public void A_feature_that_waits_in_the_area_is_not_drawn()
    {
        Feature Waits(int x) => new()
        {
            Kind = FeatureKind.Lake, Stamp = "lake_01", X = x, Z = 500, Size = 80, BaseHeight = 45, WaterLevel = 40, ByHand = true,
            Held = [[x, 500, World.MetresToHeight(45)]],
        };
        var kept = Waits(500);
        var other = Waits(850);
        _settings.PlacedFeatures.AddRange([kept, other]);
        Keep(Box);
        var region = Region();
        var before = Take();
        Run(s => _stages.Features(s));
        AssertKept(region, before, [], []);
        Assert.Contains(_settings.PlacedFeatures, f => f.X == 500 && !f.Drawn && f.Held is not null);
        Assert.Contains(_settings.PlacedFeatures, f => f.X == 850 && f.Drawn);
    }

    /// <summary>The lake reaches into the area and the bridge only stands on the lake. The road runs from the area to the far lake.</summary>
    [Fact]
    public void What_joins_brings_what_it_overlaps_but_a_road_does_not()
    {
        var lake = Lake(660, 600, 100);
        var bridge = Bridge(new BridgeLine(false, 600, 690, 6));
        var far = Lake(850, 250, 60);
        Highway(1, new(500, 480), new(850, 250));
        Keep(Box);
        var region = Region();
        Assert.True(region.Keeps(lake));
        Assert.True(region.Keeps(bridge));
        Assert.False(region.Keeps(far));
    }

    /// <summary>The site takes both lakes, of which one reaches into the area. The cells near the area go, so that one is not in the way.</summary>
    [Fact]
    public void Building_towns_takes_out_only_the_features_that_are_not_in_the_area()
    {
        var kept = Lake(420, 430, 80);
        var other = Lake(375, 75, 80);
        kept.Cells = [[2, 2]];
        other.Cells = [[2, 0]];
        _settings.Sites.Add(new() { Township = "town", Cells = [[2, 0], [2, 2]] });
        Keep(Box);
        var region = Region();
        Assert.True(region.Keeps(kept));
        Assert.False(region.Keeps(other));
        var before = Take();

        StageRun<TownBuildResult> run = null!;
        Run(s => run = _stages.Towns(s));

        AssertKept(region, before, [], []);
        Assert.Same(kept, Assert.Single(_settings.PlacedFeatures));
        Assert.Equal((1, 1, 0), (run.Changes.Features, run.Result.FeaturesInTheWay, run.Changes.Kept.Features));
    }

    [Fact]
    public void New_ground_counts_the_loose_prefabs_and_spawns_that_stay()
    {
        Everything();
        Run(s => Add(s, Shop, 450, 550, 47));
        Keep(Box);
        StageChanges changes = null!;
        Run(s => changes = _stages.Terrain(s).Changes);
        Assert.Equal(new KeptItems(Towns: 1, Groups: 1, Features: 1, Highways: 2, Wilderness: 1, Spawns: 1, Bridges: 1, Prefabs: 2), changes.Kept);
    }

    /// <summary>
    /// The new ramp of the bridge could reach the area when a stage builds it again. A Remove leaves the bridge up, so the lake
    /// under it goes there (244 m from the area).
    /// </summary>
    [Fact]
    public void A_remove_takes_out_what_only_a_new_ramp_brings_in_reach()
    {
        Ground((_, _) => 45);
        var lake = Lake(884 + 40, 520, 160);
        var bridge = Bridge(new BridgeLine(false, 520, 884, 9));
        Keep(Box);
        Assert.True(Region().Keeps(lake));
        StageChanges changes = null!;
        Run(s => changes = _stages.Remove(GeneratorStage.Features, s));
        Assert.Empty(_settings.PlacedFeatures);
        Assert.Equal((1, 0), (changes.Features, changes.Kept.Features));
        _undo.Undo();
        Run(s => changes = _stages.ReplanTowns(s).Changes);
        Assert.Equal((0, 1), (changes.Features, changes.Kept.Features));
        Assert.Equal(bridge.Y, Assert.Single(_bridges).Y);
    }

    // ---- the areas themselves ----

    [Fact]
    public void The_mask_is_made_of_whole_biome_cells()
    {
        _settings.KeepAreas = [KeepArea.Box(new(403, 405, 500, 500)), KeepArea.Outline([new(100, 100), new(300, 100), new(100, 300)])];
        var region = Region();
        for (int cz = 0; cz < Size / 8; cz++)
            for (int cx = 0; cx < Size / 8; cx++)
            {
                bool first = region.Contains(cx * 8, cz * 8);
                for (int i = 0; i < 64; i++) Assert.Equal(first, region.Contains(cx * 8 + i % 8, cz * 8 + i / 8));
                float x = cx * 8 + 4, z = cz * 8 + 4;
                Assert.Equal(x is > 403 and < 500 && z is > 405 and < 500 || x >= 100 && z >= 100 && x + z < 400, first);
            }
    }

    [Fact]
    public void Changing_the_areas_is_an_undo_step()
    {
        Keep(Box);
        var first = _settings.KeepAreas;
        Keep(Box, new(0, 0, 80, 80));
        _undo.Undo();
        Assert.Same(first, _settings.KeepAreas);
        _undo.Undo();
        Assert.Empty(_settings.KeepAreas);
        _undo.Redo();
        Assert.Same(first, _settings.KeepAreas);
    }

    [Fact]
    public void Presets_leave_the_areas_of_the_world_alone()
    {
        Keep(Box);
        var areas = _settings.KeepAreas;
        Assert.DoesNotContain("KeepArea", JsonSerializer.Serialize(_settings.ToPreset("Mine")));
        _settings.Apply(new GeneratorSettings().ToPreset("Other"));
        Assert.Same(areas, _settings.KeepAreas);
    }

    [Fact]
    public void Areas_and_cut_roads_survive_saving()
    {
        Highway(5, new(60, 520), new(980, 520));
        Poi(850, 470, 2, new(850, 480), new(700, 475), new(560, 470));
        Keep(Box);
        Run(s => _stages.Remove(GeneratorStage.Highways, s));
        _settings.KeepAreas = [.. _settings.KeepAreas, KeepArea.Outline([new(100, 100), new(300, 100), new(100, 300)])];

        var loaded = SaveAndLoad(null);

        Assert.Equal(JsonSerializer.Serialize(_settings.KeepAreas), JsonSerializer.Serialize(loaded.KeepAreas));
        Assert.Equal(JsonSerializer.Serialize(_settings.PlacedRoads), JsonSerializer.Serialize(loaded.PlacedRoads));
        Assert.Equal(JsonSerializer.Serialize(_settings.PlacedWilderness), JsonSerializer.Serialize(loaded.PlacedWilderness));
        Assert.NotNull(loaded.PlacedRoads[0].Tail);
        Assert.NotNull(loaded.PlacedWilderness[0].Road!.Tail);
    }

    /// <summary>A project from before the tails has none, and a road without one doesn't write any.</summary>
    [Fact]
    public void A_road_without_a_tail_saves_none()
    {
        Highway(5, new(60, 520), new(980, 520));
        Poi(850, 470, 2, new(850, 480), new(700, 475), new(560, 470));
        string without = JsonSerializer.Serialize(_settings);
        Assert.DoesNotContain("\"Tail\"", without);
        Assert.DoesNotContain("\"GroundOrder\"", without);
        Assert.DoesNotContain("\"BuildOrder\"", without);
        Assert.Null(SaveAndLoad(null).PlacedRoads[0].Tail);
        Keep(Box);
        Run(s => _stages.Remove(GeneratorStage.Highways, s));
        Assert.Contains("\"Tail\"", JsonSerializer.Serialize(_settings));
        Assert.Null(SaveAndLoad(root => Generator(root)["PlacedRoads"]![0]!.AsObject().Remove("Tail")).PlacedRoads[0].Tail);
    }

    [Fact]
    public void An_older_project_has_no_areas()
    {
        _settings.KeepAreas = [KeepArea.Box(Box)];
        Assert.Empty(SaveAndLoad(root => root["Format"] = 13).KeepAreas);
        Assert.Single(SaveAndLoad(null).KeepAreas);
        Assert.Empty(SaveAndLoad(root => Generator(root).Remove("KeepAreas")).KeepAreas);
        Assert.Empty(SaveAndLoad(root => Generator(root)["KeepAreas"] = null).KeepAreas);
    }

    [Fact]
    public void Damaged_areas_are_dropped_or_cut_to_the_world()
    {
        _settings.KeepAreas = [KeepArea.Box(Box)];
        var loaded = SaveAndLoad(root => Generator(root)["KeepAreas"] = JsonNode.Parse("""
            [
              null,
              { "Id": "3d1f6b52-8c47-4e0a-9b6d-2a5c7e9f1034", "IsBox": true, "Points": [{ "X": 900, "Z": 900 }, { "X": 5000, "Z": 1000 }] },
              { "Id": "3d1f6b52-8c47-4e0a-9b6d-2a5c7e9f1034", "IsBox": true, "Points": [{ "X": 0, "Z": 0 }, { "X": 80, "Z": 80 }] },
              { "Id": "b7a90c1e-5f23-4d68-8e14-6c0d3b2a9f75", "IsBox": true, "Points": [{ "X": 2000, "Z": 0 }, { "X": 3000, "Z": 80 }] },
              { "Id": "b7a90c1e-5f23-4d68-8e14-6c0d3b2a9f76", "IsBox": true, "Points": [{ "X": 10, "Z": 10 }] },
              { "Id": "b7a90c1e-5f23-4d68-8e14-6c0d3b2a9f77", "IsBox": false, "Points": [{ "X": 10, "Z": 10 }, { "X": 90, "Z": 10 }] },
              { "IsBox": false }
            ]
            """)).KeepAreas;
        Assert.Equal(2, loaded.Count);
        Assert.Equal<LandPoint>([new(900, 900), new(1024, 1000)], loaded[0].Points);
        Assert.Equal(new Guid("3d1f6b52-8c47-4e0a-9b6d-2a5c7e9f1034"), loaded[0].Id);
        Assert.NotEqual(loaded[0].Id, loaded[1].Id);
    }

    private static JsonObject Generator(JsonNode root) => (root["DrawnWorldSettings"] ?? root["Settings"])!["Generator"]!.AsObject();

    private GeneratorSettings SaveAndLoad(Action<JsonNode>? change)
    {
        string path = Path.Combine(_dir, Guid.NewGuid() + ProjectStore.Extension);
        ProjectStore.Save(_world, path, new ProjectStore.ProjectSettings { Generator = _settings });
        if (change is not null)
        {
            using var zip = System.IO.Compression.ZipFile.Open(path, System.IO.Compression.ZipArchiveMode.Update);
            var entry = zip.GetEntry("project.json")!;
            JsonNode root;
            using (var read = entry.Open()) root = JsonNode.Parse(read)!;
            change(root);
            entry.Delete();
            using var write = new StreamWriter(zip.CreateEntry("project.json").Open());
            write.Write(root.ToJsonString());
        }
        ProjectStore.Load(path, out var settings);
        return settings.Generator!;
    }
}
