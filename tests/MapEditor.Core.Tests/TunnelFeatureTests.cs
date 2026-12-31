using System.Numerics;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Xml.Linq;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Tests;

/// <summary>A feature stays while the approach of a tunnel is on its ground, and waits while a tunnel is in its place (#1087). None is placed by hand at a tunnel (#1102).</summary>
public sealed class TunnelFeatureTests : IDisposable
{
    private const int Size = 1024, Middle = Size / 2;
    private const float Base = 60;

    /// <summary>Where the crater of most tests is: its level bottom goes from the road's south end of the tunnel well into the mountain.</summary>
    private const int CraterZ = 400, CraterRadius = 200;

    private static readonly RwgMixer Mixer = RwgMixer.Parse(XDocument.Parse("""
        <rwgmixer>
          <world name="t"><property name="world_size" value="0,99000"/></world>
          <township name="town"><property name="spawn_gateway" value="false"/></township>
          <district name="downtown"><property name="spawn_weight" value="1"/><property name="required_township" value="town"/></district>
        </rwgmixer>
        """), Size);

    private readonly string _dir = Directory.CreateTempSubdirectory("mapeditor-tunnel-features-").FullName;
    private readonly World _world = TestWorlds.Flat(Size, Base, water: true, roads: true);
    private readonly PrefabLibrary _library = PrefabLibrary.Of([.. TownGenerator.ShapeNames.Select(shape =>
            new PrefabInfo($"rwg_tile_downtown_{shape}", "RWGTiles", new Int3(150, 22, 150), -12, 0, 0, ["streettile"], null)),
        new PrefabInfo("shop", "POIs", new Int3(30, 12, 30), -1, 0, 0, [], null)]);
    private readonly PoiGroup _group;
    private readonly StampLibrary _stamps;
    private readonly List<PlacedTunnel> _tunnels = [];
    private readonly GeneratorSettings _settings = new();
    private readonly UndoStack _undo = new();
    private readonly EditRunner _edits;
    private readonly GeneratorStages _stages;
    private Exception? _error;
    private int _edit;

    public TunnelFeatureTests()
    {
        _edits = new(_undo);
        _edits.Failed += (_, e) => _error = e.Error;
        _world.Biomes = new IndexedLayer(new Grid<byte>(Size / 8, Size / 8), [BiomeLayout.ForestColor]);
        for (int z = 0; z < Size; z++)
            for (int x = 0; x < Size; x++) _world.Height[x, z] = TerrainBrush.ToRaw(Base + MathF.Sin(x / 70f));
        // Pits with a level bottom, 10 m deep. The lake's middle is deep enough for water.
        WriteStamp("crater_01", d => (0.25f * Math.Clamp((1 - d) * 2.5f, 0, 1), 0));
        WriteStamp("lake_01", d => (d < 0.2f ? 0.95f : 0.25f * Math.Clamp((1 - d) * 2.5f, 0, 1), d < 0.3f ? 20 : 0));
        WriteStamp("canyon_01", d => (0.25f * Math.Clamp((1 - d) * 2.5f, 0, 1), 0));
        // A band from the west edge to the east.
        WriteStamp("river_01", (_, y) => Math.Abs(y - 64) < 12 ? (0.25f, Math.Abs(y - 64) < 6 ? 5 : 0) : default);
        _stamps = StampLibrary.Load(_dir);
        _group = new PoiGroup(new PoiGroupFile("rwg_group_yard.xml", "Test", [new("shop", new(0, 61, 0), 0), new("shop", new(40, 61, 0), 0)]), _library);
        _settings.Features.Rows = Rows();
        _settings.Terrain.BaseHeight = 40;
        _stages = Stages(_tunnels);
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private GeneratorStages Stages(List<PlacedTunnel>? tunnels) =>
        new(_world, _settings, new(_stamps, Mixer, _library, BiomeTable.Vanilla) { Groups = [_group] }, [], tunnels: tunnels);

    private void WriteStamp(string name, Func<float, (float Alpha, float Water)> at) => WriteStamp(name, (x, y) =>
        MathF.Sqrt((x - 64f) * (x - 64) + (y - 64f) * (y - 64)) / 62 is < 1 and var d ? at(d) : default);

    private void WriteStamp(string name, Func<int, int, (float Alpha, float Water)> at)
    {
        const int size = 128;
        var cells = new ushort[size * size * 3];
        for (int i = 0; i < size * size; i++)
        {
            var (alpha, water) = at(i % size, i / size);
            (cells[i * 3 + 1], cells[i * 3 + 2]) = ((ushort)(alpha * 65535), (ushort)(water * 257));
        }
        File.WriteAllBytes(Path.Combine(_dir, name + ".raw"), MemoryMarshal.AsBytes(cells.AsSpan()).ToArray());
    }

    private static List<FeatureRow> Rows(int craters = 0, float scale = 1) =>
        [.. FeatureStage.Order.Select(kind => new FeatureRow { Kind = kind, Count = kind == FeatureKind.Crater ? craters : 0, ScaleMin = scale, ScaleMax = scale })];

    private void Run(Action<EditSession> change) => Assert.True(_edits.Run(_world, "Edit", change), _error?.ToString());

    // ---- the scene ----

    private Feature Place(FeatureKind kind = FeatureKind.Crater, int x = Middle, int z = CraterZ, int radius = CraterRadius, bool byHand = false, int chain = 0)
    {
        float scale = 2 * radius / 128f / FeatureStage.ScaleFactor;
        var options = new FeatureOptions { Rows = [new() { Kind = kind, Count = 1, ScaleMin = scale, ScaleMax = scale }] };
        Run(s => FeatureStage.PlaceByHand(_world, kind, x, z, options, _settings.PlacedFeatures, _stamps, Mixer, _library, [], null, 40, 1, s, stages: _settings));
        var made = _settings.PlacedFeatures[^1];
        (made.ByHand, made.Chain) = (byHand, chain);
        return made;
    }

    private static List<Vector2> Route => [new(Middle + 0.5f, 60), new(Middle + 0.5f, 960)];

    /// <summary>A road over the ground as it is, a mountain from west to east over it, and the road's tunnel.</summary>
    private PlacedTunnel Tunnel(bool generated = false)
    {
        if (generated)
        {
            Run(s =>
            {
                GeneratorEditState.Touch(s, _settings);
                var road = new HighwayRoad { Type = RoadType.Asphalt, Radius = 5, Points = [.. Route.Select(p => new[] { p.X, p.Y })] };
                GroundCaptures.Run(captures =>
                {
                    var line = RoadOp.Centreline(Route, RoadOp.CornerRounding(road.Type));
                    new RoadLayer(_world, _library, s, captures, BuildCounter.None).Lay(road, new RoadPath(Route, road.Type, 5), line, [.. RoadOp.HeightProfile(_world, line, road.Type)]);
                    return road;
                });
                _settings.PlacedRoads.Add(road);
            });
        }
        else Run(s =>
        {
            s.Touch(_world.Roads!, new(0, 0, Size, Size));
            foreach (var (x, z, _) in new TunnelField(new TunnelLine([.. Route.Select(p => new TunnelPoint(p.X, p.Y, Base))]), 4.5).Cells()) _world.Roads![x, z] = (byte)RoadType.Asphalt;
        });
        List<TunnelPoint> points = [.. Enumerable.Range(0, 181).Select(i => 60 + i * 5).Select(z => new TunnelPoint(Middle + 0.5f, z, World.HeightToMetres(_world.Height[Middle, z])))];
        Run(s =>
        {
            s.Touch(_world.Height, new(0, 0, Size, Size));
            for (int z = 440; z < 610; z++)
                for (int x = 0; x < Size; x++) _world.Height[x, z] += (ushort)(257 * Math.Clamp(Math.Min(z - 440, 610 - z), 0, 40));
        });
        var plan = Assert.Single(TunnelTool.Plan(_world, _library, _tunnels, new(points, 9, 6, RoadType.Asphalt), [], GeneratorStages.RoadsOf(_settings, highways: true)));
        Assert.Null(plan.Refusal);
        PlacedTunnel made = null!;
        Run(s => made = TunnelTool.Add(_world, _library, _tunnels, plan, s, _settings, []));
        return made;
    }

    private void Delete(PlacedTunnel tunnel) => Run(s => TunnelTakeDown.RemoveToSolidGround(_world, _library, _tunnels, tunnel, s, [], _settings));

    private sealed record State(ushort[] Height, byte[] Water, byte[] Roads, string[] Prefabs, string Tunnels, string Settings);

    private State Take() => new([.. _world.Height.Data], [.. _world.Water!.Data], [.. _world.Roads!.Data],
        [.. _world.Prefabs.Select(p => $"{p.Name} {p.Position} {p.Rotation}")], JsonSerializer.Serialize(_tunnels), JsonSerializer.Serialize(_settings));

    private static void AssertSame(State was, State now)
    {
        Assert.True(was.Height.AsSpan().SequenceEqual(now.Height), "The heights differ.");
        Assert.True(was.Water.AsSpan().SequenceEqual(now.Water), "The water differs.");
        Assert.True(was.Roads.AsSpan().SequenceEqual(now.Roads), "The roads differ.");
        Assert.Equal(was.Prefabs, now.Prefabs);
        Assert.Equal(was.Tunnels, now.Tunnels);
        Assert.Equal(was.Settings, now.Settings);
    }

    /// <summary>Runs the edit, and checks that Undo and Redo are exact.</summary>
    private void RunBothWays(Action<EditSession> edit)
    {
        var before = Take();
        string name = $"Both ways {++_edit}";
        Assert.True(_edits.Run(_world, name, edit), _error?.ToString());
        var after = Take();
        // An edit that changes nothing makes no undo step.
        if (_undo.UndoName != name)
        {
            AssertSame(before, after);
            return;
        }
        _undo.Undo();
        AssertSame(before, Take());
        _undo.Redo();
        AssertSame(after, Take());
    }

    private StageChanges RemoveAll()
    {
        StageChanges changes = null!;
        RunBothWays(s => changes = _stages.Remove(GeneratorStage.Features, s));
        return changes;
    }

    private StageRun<FeatureResult> Reroll()
    {
        StageRun<FeatureResult> run = null!;
        RunBothWays(s => run = _stages.Features(s, cancel: TestContext.Current.CancellationToken));
        return run;
    }

    // ---- placing by hand ----

    private List<Feature> PlaceAtTunnel(EditSession session, FeatureKind kind, int x, int z, int radius, List<PlacedTunnel>? tunnels, int riverSegments = 0)
    {
        float scale = 2 * radius / 128f / FeatureStage.ScaleFactor;
        var options = new FeatureOptions { Rows = [new() { Kind = kind, Count = 1, ScaleMin = scale, ScaleMax = scale }], LongRivers = riverSegments > 0, RiverSegments = riverSegments };
        return FeatureStage.PlaceByHand(_world, kind, x, z, options, _settings.PlacedFeatures, _stamps, Mixer, _library, [], null, 40, 1, session,
            stages: _settings, tunnels: tunnels);
    }

    private void AssertRefusedAtTunnel(Action<EditSession> place)
    {
        var before = Take();
        string? undo = _undo.UndoName;
        Assert.False(_edits.Run(_world, "Place feature", place));
        Assert.Equal("The feature would be too close to a tunnel. Place it somewhere else, or delete the tunnel first.", Assert.IsType<EditRefusedException>(_error).Message);
        AssertSame(before, Take());
        Assert.Equal(undo, _undo.UndoName);
    }

    /// <summary>Whether the feature, with the water it can get, comes into the buffer of the tunnel.</summary>
    private bool MeetsBuffer(PlacedTunnel tunnel, Feature f) => TunnelHold.Meets(Size, f, _stamps, [TunnelBuffer.Of(tunnel)], anyWater: true);

    [Theory]
    [InlineData(FeatureKind.Crater, 435)]
    [InlineData(FeatureKind.Crater, 525)]
    [InlineData(FeatureKind.Lake, 435)]
    [InlineData(FeatureKind.Lake, 525)]
    public void Placing_by_hand_is_refused_at_the_entrance_and_over_the_middle(FeatureKind kind, int z)
    {
        Tunnel();
        AssertRefusedAtTunnel(s => PlaceAtTunnel(s, kind, Middle, z, 40, _tunnels));
    }

    /// <summary>No river fits on the cells of a tunnel's pieces, but the message must still name the tunnel.</summary>
    [Fact]
    public void A_long_river_that_starts_on_the_tunnel_is_refused_for_the_tunnel()
    {
        Tunnel();
        Run(s => Assert.Empty(PlaceAtTunnel(s, FeatureKind.River, Middle, 525, 80, null, riverSegments: 2)));
        AssertRefusedAtTunnel(s => PlaceAtTunnel(s, FeatureKind.River, Middle, 525, 80, _tunnels, riverSegments: 2));
    }

    [Theory]
    [InlineData(FeatureKind.River, 800, 80, 2)]
    [InlineData(FeatureKind.Lake, 800, 100, 1)]
    public void A_long_river_is_refused_when_only_a_later_stamp_or_its_end_lake_reaches_the_tunnel(FeatureKind reaches, int z, int radius, int segments)
    {
        // The ground falls towards the tunnel, and the river runs down it.
        for (int gz = 0; gz < Size; gz++) _world.Height.Row(gz).Fill(TerrainBrush.ToRaw(Base - 10 + gz / 50f));
        var tunnel = Tunnel();
        List<Feature> made = [];
        Run(s => made = PlaceAtTunnel(s, FeatureKind.River, Middle, z, radius, null, segments));
        Assert.False(MeetsBuffer(tunnel, made[0]));
        Assert.Equal(reaches, made.First(f => MeetsBuffer(tunnel, f)).Kind);
        _undo.Undo();
        AssertRefusedAtTunnel(s => PlaceAtTunnel(s, FeatureKind.River, Middle, z, radius, _tunnels, segments));
    }

    [Theory]
    [InlineData(380, 290, 150, true)]
    [InlineData(150, 850, 100, false)]
    public void Placing_by_hand_is_allowed_where_the_ground_of_the_feature_is_clear_of_the_tunnel(int x, int z, int radius, bool boxMeets)
    {
        var tunnel = Tunnel();
        List<Feature> made = [];
        RunBothWays(s => made = PlaceAtTunnel(s, FeatureKind.Crater, x, z, radius, _tunnels));
        var crater = Assert.Single(made);
        Assert.Equal(boxMeets, TunnelBuffer.Overlaps(tunnel, crater.Reach(Size)));
        Assert.True(TunnelBuffer.DistanceSquared(TunnelBuffer.Of(tunnel), new(x, z, x + 1, z + 1)) > radius * radius);
        Assert.Single(_settings.PlacedFeatures);
    }

    // ---- which features stay ----

    [Theory]
    [InlineData(FeatureKind.Crater, true)]
    [InlineData(FeatureKind.Lake, false)]
    public void Remove_leaves_a_feature_under_an_approach_and_takes_the_others(FeatureKind kind, bool byHand)
    {
        // The lake's water is beside the road.
        var held = Place(kind, kind == FeatureKind.Lake ? Middle + 90 : Middle, byHand: byHand);
        ushort[] other = [.. _world.Height.Data];
        Place(FeatureKind.Lake, 150, 850, 100);
        Assert.Contains(_world.Water!.Data, w => w > 0);
        Tunnel();
        _settings.Done.Add(GeneratorStage.Features);
        var before = Take();
        var changes = RemoveAll();
        Assert.Equal((1, 1, 0), (changes.Features, changes.FeaturesStayed, changes.Kept.Total));
        Assert.Same(held, Assert.Single(_settings.PlacedFeatures));
        Assert.True(held.Drawn);
        Assert.DoesNotContain(GeneratorStage.Features, _settings.Done);
        for (int z = 0; z < Size; z++)
            for (int x = 0; x < Size; x++)
                Assert.Equal(z > 740 && x < 260 ? other[x + z * Size] : before.Height[x + z * Size], _world.Height[x, z]);
        Assert.Equal("1 feature stayed, as the approach of a tunnel is on its ground. The others were taken out.", GenerateSettingsText.FeaturesRemoved(changes));
        Assert.Equal("1 feature stayed, as the approach of a tunnel is on its ground.", GenerateSettingsText.FeaturesRemoved(RemoveAll()));
    }

    [Fact]
    public void Drop_is_refused_without_an_undo_step()
    {
        var held = Place(byHand: true);
        var free = Place(FeatureKind.Lake, 150, 850, 100, byHand: true);
        Tunnel();
        var before = Take();
        string? undo = _undo.UndoName;
        foreach (var which in new Feature[][] { [held], [free, held] })
        {
            Assert.False(_edits.Run(_world, "Drop feature", s => _stages.DropFeatures(s, which)));
            Assert.Equal("The crater stays: the approach of a tunnel is on its ground. Delete the tunnel first.", Assert.IsType<EditRefusedException>(_error).Message);
            AssertSame(before, Take());
            Assert.Equal(undo, _undo.UndoName);
        }
        RunBothWays(s => _stages.DropFeatures(s, [free]));
        Assert.Same(held, Assert.Single(_settings.PlacedFeatures));
    }

    [Fact]
    public void A_long_river_stays_whole_and_counts_as_one()
    {
        // The second stamp and the end lake are far from the tunnel.
        Place(chain: 1);
        var far = Place(x: 200, z: 200, radius: 150, chain: 1);
        Place(FeatureKind.Lake, 150, 850, 100, chain: 1);
        Tunnel();
        var before = Take();
        var changes = RemoveAll();
        Assert.Equal((0, 1), (changes.Features, changes.FeaturesStayed));
        Assert.Equal(3, _settings.PlacedFeatures.Count);
        Assert.True(before.Height.AsSpan().SequenceEqual(_world.Height.Data));
        Assert.False(_edits.Run(_world, "Drop feature", s => _stages.DropFeatures(s, [far])));
        Assert.Equal("The river stays: the approach of a tunnel is on its ground. Delete the tunnel first.", Assert.IsType<EditRefusedException>(_error).Message);
        // It is the one river that the run asks for.
        _settings.Features.Rows.Single(r => r.Kind == FeatureKind.River).Count = 1;
        var run = Reroll();
        Assert.Empty(run.Result.Added);
        Assert.Empty(run.Result.Shortfalls);
        Assert.Equal(1, run.Changes.FeaturesStayed);
    }

    [Fact]
    public void A_feature_over_the_middle_of_a_tunnel_only_still_goes()
    {
        var tunnel = Tunnel();
        ushort[] ground = [.. _world.Height.Data];
        var over = Place(z: 525, radius: 40);
        Assert.True(TunnelBuffer.Overlaps(tunnel, over.Reach(Size)));
        Assert.Equal((1, 0), (RemoveAll() is var changes ? changes.Features : 0, changes.FeaturesStayed));
        Assert.True(ground.AsSpan().SequenceEqual(_world.Height.Data));
        Assert.Equal("Every feature taken out.", GenerateSettingsText.FeaturesRemoved(changes));
    }

    /// <summary>The box round the feature meets the approach, but none of its ground does.</summary>
    [Fact]
    public void Only_the_ground_of_a_feature_counts_and_not_the_box_round_it()
    {
        var beside = Place(x: Middle + 150, z: 270, radius: 190);
        var tunnel = Tunnel();
        var approach = tunnel.Grounds.Take(2).SelectMany(GroundRecord.ChangedCells).Concat(TunnelCutting.RoadsOut(tunnel)).ToList();
        Assert.Contains(approach, r => GroupGroundEdit.Overlaps(r, beside.Reach(Size)));
        Assert.DoesNotContain(approach, r => Vector2.Distance(new(r.X0, r.Z0), new(beside.X, beside.Z)) < 190);
        Assert.Equal(0, RemoveAll().FeaturesStayed);
    }

    // ---- runs ----

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_new_features_run_leaves_it_unless_the_tunnel_goes_with_its_generated_road(bool generated)
    {
        ushort[] ground = [.. _world.Height.Data];
        var held = Place();
        Tunnel(generated);
        _settings.Features.Rows = Rows(craters: 1);
        var before = Take();
        Assert.Equal(!generated, !_stages.TownsToTakeDown().Others);
        var run = Reroll();
        Assert.Equal(generated ? 1 : 0, run.Changes.Tunnels);
        Assert.Equal(generated ? (1, 0) : (0, 1), (run.Changes.Features, run.Changes.FeaturesStayed));
        Assert.Equal(!generated, _settings.PlacedFeatures.Contains(held));
        // The one that stays is the one asked for.
        Assert.Equal(generated ? 1 : 0, run.Result.Added.Count);
        Assert.Contains(GeneratorStage.Features, _settings.Done);
        if (!generated) Assert.True(before.Height.AsSpan().SequenceEqual(_world.Height.Data));
        else
        {
            Assert.Equal(1, RemoveAll().Features);
            for (int z = 0; z < 440; z++) Assert.Equal(ground.AsSpan(z * Size, Size), _world.Height.Row(z));
        }
        Assert.Equal(generated ? "" : " 1 feature stayed, as the approach of a tunnel is on its ground.", GenerateSettingsText.FeaturesAtTunnels(run.Changes));
    }

    [Fact]
    public void A_tunnel_on_a_generated_road_holds_a_feature_while_the_road_stays()
    {
        Place();
        Tunnel(generated: true);
        Assert.Equal((0, 1), (RemoveAll() is var changes ? changes.Features : 0, changes.FeaturesStayed));
    }

    [Theory]
    [InlineData(CraterZ, CraterRadius)]
    [InlineData(525, 40)]
    public void A_waiting_feature_waits_until_the_tunnel_is_gone(int z, int radius)
    {
        var crater = Place(z: z, radius: radius, byHand: true, chain: 1);
        var end = Place(x: 150, z: 850, radius: 100, byHand: true, chain: 1);
        Run(s => FeatureStage.TakeDown(_world, _settings.PlacedFeatures, null, _stamps, s, _library));
        Assert.False(crater.Drawn || end.Drawn);
        var tunnel = Tunnel();
        ushort[] ground = [.. _world.Height.Data];
        var run = Reroll();
        Assert.False(crater.Drawn || end.Drawn);
        Assert.True(ground.AsSpan().SequenceEqual(_world.Height.Data));
        Assert.Equal((0, 1), (run.Changes.FeaturesStayed, run.Changes.FeaturesWaiting));
        Assert.Equal(" 1 feature you placed by hand still waits, as a tunnel is in its place.", GenerateSettingsText.FeaturesAtTunnels(run.Changes));

        Delete(tunnel);
        run = Reroll();
        Assert.True(crater.Drawn && end.Drawn);
        Assert.Equal(0, run.Changes.FeaturesWaiting);
        // Remove takes a waiting one off the list, as that changes no ground.
        Run(s => FeatureStage.TakeDown(_world, _settings.PlacedFeatures, null, _stamps, s, _library));
        Tunnel();
        Assert.Equal((0, 0), (RemoveAll() is var changes ? changes.Features : 0, changes.FeaturesStayed));
        Assert.Empty(_settings.PlacedFeatures);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void New_features_keep_off_all_of_a_tunnel(bool longRivers)
    {
        var tunnel = Tunnel();
        ushort[] ground = [.. _world.Height.Data];
        _settings.Features.Rows = [.. Rows(craters: longRivers ? 0 : 20, scale: 0.8f)];
        if (longRivers) (_settings.Features.LongRivers, _settings.Features.Rows.Single(r => r.Kind == FeatureKind.River).Count) = (true, 8);
        int placed = 0;
        for (int seed = 1; seed < 6; seed++)
        {
            _settings.Features.Seed = seed;
            Run(s => placed += _stages.Features(s, cancel: TestContext.Current.CancellationToken).Added);
            foreach (var area in TunnelBuffer.Of(tunnel))
                for (int z = area.Z0; z < area.Z1; z++)
                    Assert.True(ground.AsSpan(z * Size + area.X0, area.X1 - area.X0).SequenceEqual(_world.Height.Row(z)[area.X0..area.X1]));
        }
        Assert.True(placed > 5, $"Only {placed} features.");
    }

    [Fact]
    public void After_the_tunnel_is_deleted_the_feature_gives_back_the_ground_from_before_both()
    {
        ushort[] ground = [.. _world.Height.Data];
        var lake = Place(FeatureKind.Lake, Middle + 90, byHand: true);
        var tunnel = Tunnel();
        Delete(tunnel);
        RunBothWays(s => _stages.DropFeatures(s, [lake]));
        for (int z = 0; z < Size; z++)
            for (int x = 0; x < Size; x++)
            {
                int mountain = z is >= 440 and < 610 ? 257 * Math.Clamp(Math.Min(z - 440, 610 - z), 0, 40) : 0;
                Assert.Equal(ground[x + z * Size] + mountain, _world.Height[x, z]);
            }
        Assert.DoesNotContain(_world.Water!.Data, w => w > 0);
    }

    // ---- towns ----

    private TownSite Site(params int[][] cells)
    {
        var site = new TownSite { Township = "town", Seed = 3, Cells = [.. cells] };
        _settings.Sites.Add(site);
        return site;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Building_towns_leaves_the_feature_and_keeps_the_towns_off_it(bool byHand)
    {
        var held = Place(z: 380, radius: 120, byHand: byHand);
        var other = Place(x: 830, z: 800, radius: 60);
        Tunnel();
        _settings.Done.Add(GeneratorStage.Features);
        var smaller = Site([1, 1], [2, 1]);
        Site([3, 1]);
        Site([5, 5]);
        Assert.True(held.Cells.All(c => c is not [1, 1]) && held.Cells.Any(c => c is [2, 1]) && held.Cells.Any(c => c is [3, 1]) && other.Cells.Any(c => c is [5, 5]));
        _settings.GroupSites = [new GroupSite(_group.File.Key, "Yard", 450, 260, 0, 70, 30)];
        Assert.DoesNotContain(_stages.PlanTowns(TownCells.Build(_world, BiomeTable.Vanilla, _library, null, tunnels: _tunnels), _settings.Sites, _settings.Towns, TestContext.Current.CancellationToken)
            .SelectMany(t => t.Plan.Tiles), t => held.Cells.Any(c => c[0] == t.Cx && c[1] == t.Cz));
        var before = Take();
        StageRun<TownBuildResult> run = null!;
        RunBothWays(s => run = _stages.Towns(s, cancel: TestContext.Current.CancellationToken));

        Assert.True(held.Drawn);
        Assert.Same(held, Assert.Single(_settings.PlacedFeatures));
        Assert.Equal((1, 1, 0), (run.Changes.Features, run.Result.FeaturesInTheWay, run.Result.Groups));
        Assert.DoesNotContain(GeneratorStage.Features, _settings.Done);
        Assert.Equal(2, run.Result.Towns.Count);
        Assert.Equal([1, 1], Assert.Single(_settings.Sites.Single(s => s.Seed == smaller.Seed && s.Cells[0][0] == 1).Cells));
        Assert.Equal(["1 planned town was skipped: a feature there stays, as the approach of a tunnel is on its ground.",
            "1 planned town was made smaller: a feature there stays, as the approach of a tunnel is on its ground."], run.Result.FeatureNotes);
        Assert.Equal(["Yard was skipped: a feature there stays, as the approach of a tunnel is on its ground."], run.Result.GroupNotes);
        Assert.Equal("; some groups were skipped; a feature that stays was in the way of some towns", GenerateSettingsText.BuildNotesShort(run.Result));
        foreach (var area in TunnelBuffer.GroundOf(_tunnels[0]))
            for (int z = area.Z0; z < area.Z1; z++)
                Assert.True(before.Height.AsSpan(z * Size + area.X0, area.X1 - area.X0).SequenceEqual(_world.Height.Row(z)[area.X0..area.X1]));
    }

    [Fact]
    public void A_new_town_plan_leaves_the_feature_and_keeps_off_it()
    {
        var held = Place();
        Place(x: 830, z: 800, radius: 60);
        Tunnel();
        _settings.Done.Add(GeneratorStage.Features);
        _settings.Towns.Rows = [new() { Township = "town", Count = 9, MinTiles = 1, MaxTiles = 1, Distance = 1 }];
        bool OnIt(TownSite site) => site.AllCells.Any(c => held.Cells.Any(h => h[0] == c.Item1 && h[1] == c.Item2));
        var cells = TownCells.Build(_world, BiomeTable.Vanilla, _library, null, tunnels: _tunnels);
        // Without the tunnel in the stages, a town goes there.
        Assert.Contains(Stages(null).PlanTownSites(cells, _settings.Towns, [], TestContext.Current.CancellationToken).SitePlan.Sites, OnIt);
        var plan = _stages.PlanTownSites(cells, _settings.Towns, [], TestContext.Current.CancellationToken);
        Assert.NotEmpty(plan.SitePlan.Sites);
        Assert.DoesNotContain(plan.SitePlan.Sites, OnIt);

        StageRun<TownPlanResult> run = null!;
        RunBothWays(s => run = _stages.ReplanTowns(s, TestContext.Current.CancellationToken));
        Assert.Equal((1, 1), (run.Changes.Features, run.Changes.FeaturesStayed));
        Assert.True(Assert.Single(_settings.PlacedFeatures).Drawn);
        Assert.NotEmpty(_settings.Sites);
        Assert.DoesNotContain(_settings.Sites, OnIt);
        Assert.DoesNotContain(GeneratorStage.Features, _settings.Done);
        Assert.False(_stages.TownsToTakeDown().Others);
    }

    // ---- texts ----

    [Fact]
    public void The_texts_count_what_stayed_beside_the_Keep_areas()
    {
        Assert.Equal("", GenerateSettingsText.FeaturesAtTunnels(new()));
        Assert.Equal(" 2 features stayed, as the approach of a tunnel is on their ground. 3 features you placed by hand still wait, as a tunnel is in their place.",
            GenerateSettingsText.FeaturesAtTunnels(new() { FeaturesStayed = 2, FeaturesWaiting = 3 }));
        var kept = new KeptItems(Features: 1);
        Assert.Equal("The features outside the Keep areas were taken out. Keep areas: 1 feature stamp stayed.", GenerateSettingsText.FeaturesRemoved(new(Features: 4) { Kept = kept }));
        Assert.Equal("2 features stayed, as the approach of a tunnel is on their ground. The others outside the Keep areas were taken out. Keep areas: 1 feature stamp stayed.",
            GenerateSettingsText.FeaturesRemoved(new(Features: 4) { Kept = kept, FeaturesStayed = 2 }));
        Assert.Equal("1 feature stayed, as the approach of a tunnel is on its ground. Keep areas: 1 feature stamp stayed.",
            GenerateSettingsText.FeaturesRemoved(new() { Kept = kept, FeaturesStayed = 1 }));
        Assert.Equal("2 features stay: the approach of a tunnel is on their ground. Delete the tunnel first.", GenerateSettingsText.CannotDrop([new(), new()]));
    }

    [Fact]
    public void The_stage_report_says_what_stayed()
    {
        Place();
        Tunnel();
        string Report(GeneratorStage stage) => Assert.Single(GeneratorRunner.RunAgain(_world, _settings, new(_stamps, Mixer, _library, BiomeTable.Vanilla), [], [stage],
            tunnels: _tunnels)).Summary;
        Assert.Equal("nothing placed (seed 1). 1 feature stayed, as the approach of a tunnel is on its ground.", Report(GeneratorStage.Features));
        _settings.Towns.Rows = [new() { Township = "town", Count = 1, MinTiles = 1, MaxTiles = 1, Distance = 1 }];
        Assert.EndsWith("1 feature stayed, as the approach of a tunnel is on its ground.", Report(GeneratorStage.TownSites));
    }
}
