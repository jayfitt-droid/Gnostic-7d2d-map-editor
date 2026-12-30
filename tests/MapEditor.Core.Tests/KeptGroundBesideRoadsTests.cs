using System.IO.Compression;
using System.Numerics;
using System.Xml.Linq;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Tests;

/// <summary>The level ground of a POI that stays when the highway or the bridge beside it goes (#975).</summary>
public sealed class KeptGroundBesideRoadsTests
{
    private const int Size = 512, Middle = 256;

    private static readonly PrefabInfo Shop = new("shop", "POIs", new Int3(30, 12, 30), -1, 0, 0, [], null);
    private static readonly PrefabInfo Barn = new("barn", "POIs", new Int3(24, 12, 44), -1, 0, 0, [], null);
    private static readonly PrefabLibrary Library = PrefabLibrary.Of(
    [
        new PrefabInfo(BridgeOp.Tile, "POIs", new Int3(14, 14, 9), -1, 0, 0, ["rwgonly"], null),
        new PrefabInfo(BridgeOp.End, "POIs", new Int3(14, 14, 9), -1, 0, 0, ["rwgonly"], null),
        Shop, Barn,
    ]);
    private static readonly BridgeKit Kit = BridgeKit.From(Library)!;

    /// <summary>West to east. Its east ramp starts at x = 283.</summary>
    private static readonly BridgeLine Line = new(false, Middle, 220, 7);

    private readonly World _world = TestWorlds.Flat(Size, water: true, roads: true);
    private readonly GeneratorSettings _settings = new();
    private readonly List<PlacedBridge> _bridges = [];
    private readonly UndoStack _undo = new();
    private readonly EditRunner _edits;
    private readonly GeneratorStages _stages;
    private readonly ushort[] _bare;
    /// <summary>The cells that an edit by hand changed last.</summary>
    private readonly HashSet<int> _byHand = [];

    /// <summary>Slopes of up to 0.1 m per metre.</summary>
    public KeptGroundBesideRoadsTests()
    {
        for (int z = 0; z < Size; z++)
            for (int x = 0; x < Size; x++)
                _world.Height[x, z] = World.MetresToHeight(60 + 3 * MathF.Sin(x / 50f) + 3 * MathF.Cos(z / 45f));
        _bare = [.. _world.Height.Data];
        _edits = new EditRunner(_undo);
        _edits.Failed += (_, e) => throw new InvalidOperationException("The edit failed.", e.Error);
        _stages = new(_world, _settings, new(StampLibrary.Empty, RwgMixer.Parse(XDocument.Parse("<rwgmixer/>"), Size), Library, BiomeTable.Vanilla), _bridges);
    }

    private void Run(Action<EditSession> work, bool byHand = false)
    {
        var (height, paint) = Take();
        Assert.True(_edits.Run(_world, "Test", work));
        for (int i = 0; i < height.Length; i++)
        {
            if (height[i] == _world.Height.Data[i] && (!byHand || paint[i] == _world.Roads!.Data[i])) continue;
            if (byHand) _byHand.Add(i);
            else _byHand.Remove(i);
        }
    }

    private (ushort[] Height, byte[] Paint) Take() => ([.. _world.Height.Data], [.. _world.Roads!.Data]);

    /// <summary>A highway this many metres off the ground.</summary>
    private void Highway(float rise, params Vector2[] points) => Run(s =>
    {
        s.TouchList(_settings.PlacedRoads, r => r.Clone(), GridRect.Empty);
        var road = new HighwayRoad { Type = RoadType.Asphalt };
        var path = new RoadPath([.. points], RoadType.Asphalt, 6);
        var line = RoadOp.Centreline(path.Points, RoadOp.CornerRounding(path.Type));
        GroundCaptures.Run(captures =>
        {
            new RoadLayer(_world, Library, s, captures, BuildCounter.None).Lay(road, path, line, [.. RoadOp.HeightProfile(_world, line, path.Type).Select(h => h + rise)]);
            return road;
        });
        _settings.PlacedRoads.Add(road);
    });

    private void AlongHighway(float rise = 5) => Highway(rise, new(20, Middle), new(490, Middle));

    private PlacedBridge Bridge(int lift = 8)
    {
        Run(s => BridgeTool.Add(_world, Kit, _bridges, Line, BridgeTool.AutoY(_world, Line) + lift, s));
        return _bridges[^1];
    }

    private PrefabSpot Spot(PrefabInfo info, float x, float z, int rotation, PrefabInstance? moved = null) =>
        PrefabPlacer.SpotAt(_world, Library, info, x, z, rotation, out _, moved is null ? null : [moved], snapTiles: false);

    private PrefabInstance Place(PrefabInfo info, float x, float z, int rotation = 0)
    {
        PrefabInstance placed = null!;
        Run(s => placed = PrefabPlacer.Place(_world, info, Spot(info, x, z, rotation), true, s, library: Library));
        return placed;
    }

    private void Move(PrefabInstance p, float x, float z, int rotation) =>
        Run(s => PrefabPlacer.Move(_world, Library, p, Spot(Library.Find(p.Name)!, x, z, rotation, p), true, s));

    private GridRect Footprint(PrefabInstance p) => PrefabPlacer.Footprint(_world, p, Library);
    private static GridRect Around(GridRect r, int reach) => new(r.X0 - reach, r.Z0 - reach, r.X1 + reach, r.Z1 + reach);

    private void Remove(GeneratorStage stage) => Run(s => _stages.Remove(stage, s));
    private void Delete(PlacedBridge bridge) => Run(s => BridgeTool.Remove(_world, _bridges, bridge, s, Library, _settings));

    private void AssertLevel(PrefabInstance p, ushort level)
    {
        var f = Footprint(p);
        for (int z = f.Z0; z < f.Z1; z++)
            for (int x = f.X0; x < f.X1; x++) Assert.Equal(level, _world.Height[x, z]);
    }

    /// <summary>The road changed the ground beside it by some metres, so a step would show.</summary>
    private void AssertOnTheBank(PrefabInstance p)
    {
        var f = Footprint(p);
        Assert.Contains(Enumerable.Range(f.X0, f.X1 - f.X0), x => Math.Abs(_world.Height[x, f.Z0 - 3] - _bare[x + (f.Z0 - 3) * Size]) > World.MetresToHeight(1.5f));
    }

    private void AssertNoStep(PrefabInstance p, float most = KeptGroundTests.NoStep)
    {
        var (step, x, z) = KeptGroundTests.SteepestAt(_world, Around(Footprint(p), 80));
        Assert.True(step <= most, $"There is a step of {step:0.00} m at {x}, {z}.");
    }

    /// <summary>No paint is left, and past the slope round the POI the old ground is back.</summary>
    private void AssertNothingLeft(PrefabInstance p)
    {
        Assert.All(_world.Roads!.Data, paint => Assert.Equal(0, paint));
        var slope = Around(Footprint(p), PrefabPlacer.StreetTileBlend);
        for (int i = 0; i < _bare.Length; i++)
            if (!slope.Contains(i % Size, i / Size)) Assert.True(_bare[i] == _world.Height.Data[i], $"The old ground isn't back at {i % Size}, {i / Size}.");
    }

    private void AssertUndoAndRedo((ushort[] Height, byte[] Paint) before)
    {
        var after = Take();
        Assert.NotNull(_undo.Undo());
        Assert.Equal(before.Height, _world.Height.Data);
        Assert.Equal(before.Paint, _world.Roads!.Data);
        Assert.NotNull(_undo.Redo());
        Assert.Equal(after.Height, _world.Height.Data);
        Assert.Equal(after.Paint, _world.Roads!.Data);
    }

    // ---- the POI keeps its level ground ----

    [Theory]
    [InlineData("place", 7)]
    [InlineData("place", -7)]
    [InlineData("turn", 7)]
    [InlineData("turn", -7)]
    [InlineData("move here", 7)]
    public void A_poi_keeps_its_level_ground_when_the_highway_beside_it_goes(string edit, int rise)
    {
        AlongHighway(rise);
        var shop = edit == "move here" ? Place(Shop, 100, 420) : Place(Shop, 300, 281);
        if (edit == "move here") Move(shop, 300, 281, 1);
        if (edit == "turn") Move(shop, 300, 281, 1);
        ushort level = _world.Height[300, 281];
        AssertOnTheBank(shop);
        var before = Take();

        Remove(GeneratorStage.Highways);

        AssertLevel(shop, level);
        AssertNoStep(shop);
        if (edit != "move here") AssertNothingLeft(shop);
        AssertUndoAndRedo(before);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void A_poi_keeps_its_level_ground_when_the_bridge_beside_it_goes(bool turned, bool replaced)
    {
        var bridge = Bridge();
        var shop = Place(Shop, 310, 283);
        if (turned) Move(shop, 310, 283, 1);
        ushort level = _world.Height[310, 283];
        AssertOnTheBank(shop);
        var before = Take();

        if (replaced) Run(s => BridgeTool.Replace(_world, Kit, _bridges, bridge, Line with { Line = 100 }, BridgeTool.AutoY(_world, Line with { Line = 100 }), s, generator: _settings));
        else Delete(bridge);

        AssertLevel(shop, level);
        // The slope ends at the wall that the ramp had under the deck, so it is a little steeper.
        AssertNoStep(shop, 1.5f);
        if (!replaced) AssertNothingLeft(shop);
        AssertUndoAndRedo(before);
    }

    [Fact]
    public void Moving_a_bridge_away_and_back_again_and_again_does_not_change_the_slope()
    {
        Bridge();
        Place(Shop, 310, 283);
        var away = Line with { Line = 100 };
        void To(BridgeLine line) => Run(s => BridgeTool.Replace(_world, Kit, _bridges, _bridges[0], line, BridgeTool.AutoY(_world, line), s, generator: _settings));

        To(away);
        var first = Take();
        for (int i = 0; i < 3; i++)
        {
            To(Line);
            To(away);
        }

        Assert.Equal(first.Height, _world.Height.Data);
        Assert.Equal(first.Paint, _world.Roads!.Data);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Nothing_of_a_bridge_on_a_highway_is_left_in_either_order(bool bridgeFirst)
    {
        AlongHighway(3);
        var bridge = Bridge();
        var shop = Place(Barn, 320, 288);
        ushort level = _world.Height[320, 288];

        if (bridgeFirst) Delete(bridge);
        Remove(GeneratorStage.Highways);
        if (!bridgeFirst) Delete(bridge);

        AssertLevel(shop, level);
        AssertNothingLeft(shop);
    }

    /// <summary>The heights of a record as versions before v2.4.0 wrote them: only what to add to get the old ground.</summary>
    private static byte[] Legacy(byte[] ground)
    {
        using var bytes = new MemoryStream();
        using (var writer = new BinaryWriter(new DeflateStream(bytes, CompressionLevel.Optimal, leaveOpen: true)))
        {
            foreach (var run in GroundRecord.ReadRuns(ground).Where(r => r.Kind == 4))
            {
                writer.Write((byte)1);
                writer.Write(run.Z);
                writer.Write(run.X0);
                writer.Write(run.Count);
                for (int i = 0; i < run.Count; i++) writer.Write((short)(run.Values[2 * i] - run.Values[2 * i + 1]));
            }
            writer.Write((byte)0);
        }
        return bytes.ToArray();
    }

    [Fact]
    public void A_stage_run_keeps_the_level_ground_beside_a_ramp_on_a_highway()
    {
        AlongHighway(3);
        Bridge();
        var shop = Place(Shop, 310, 283);
        ushort level = _world.Height[310, 283];
        var before = Take();

        Run(s => _stages.Highways(s));

        Assert.Empty(_settings.PlacedRoads);
        AssertLevel(shop, level);
        AssertUndoAndRedo(before);
        Delete(Assert.Single(_bridges));
        AssertLevel(shop, level);
        // The bridge and the highway went one after the other, so the slope is not as even as after one of them.
        AssertNoStep(shop, 2.5f);
        AssertNothingLeft(shop);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_bridge_that_is_down_for_a_run_holds_no_ground(bool legacy)
    {
        AlongHighway(3);
        var bridge = Bridge();
        if (legacy) bridge.Grounds = [.. bridge.Grounds.Select(Legacy)];
        Place(Shop, 310, 283);

        Run(s => _stages.Highways(s));
        var run = Take();
        Assert.NotNull(_undo.Undo());
        // The same one by one, without the bridge in the project while the highway goes.
        Run(s =>
        {
            var taken = BridgeTool.TakeDownAll(_world, _bridges, s, Library, _settings);
            new GeneratorStages(_world, _settings, new(StampLibrary.Empty, RwgMixer.Parse(XDocument.Parse("<rwgmixer/>"), Size), Library, BiomeTable.Vanilla), []).Remove(GeneratorStage.Highways, s);
            Assert.Equal(0, BridgeTool.RebuildAll(_world, Kit, _bridges, taken, s));
        });

        Assert.Equal(_world.Height.Data, run.Height);
        Assert.Equal(_world.Roads!.Data, run.Paint);
    }

    /// <summary>The road plan reads the ground without the bridges, so it must be the ground that the run then finds.</summary>
    [Fact]
    public void The_road_plan_sees_the_ground_that_the_run_finds()
    {
        Bridge();
        Place(Shop, 310, 283);
        var before = Take();

        var seen = _stages.OnGroundWithoutToolBridges(_ => Take(), null);

        Assert.Equal(before.Height, _world.Height.Data);
        Run(s => BridgeTool.TakeDownAll(_world, _bridges, s, Library, _settings));
        Assert.Equal(_world.Height.Data, seen.Height);
        Assert.Equal(_world.Roads!.Data, seen.Paint);
        Assert.NotEqual(before.Height, seen.Height);
    }

    // ---- roads that stay and ground shaped by hand ----

    private void Draw(params Vector2[] points) =>
        Run(s => RoadOp.Draw(_world, new RoadPath([.. points], RoadType.Gravel, 4), s, library: Library), byHand: true);

    /// <summary>A mound, or a hollow below 0.</summary>
    private void Brush(float cx, float cz, float radius, float metres) => Run(s =>
    {
        var area = new GridRect((int)(cx - radius), (int)(cz - radius), (int)(cx + radius) + 1, (int)(cz + radius) + 1);
        s.Touch(_world.Height, area);
        for (int z = area.Z0; z < area.Z1; z++)
            for (int x = area.X0; x < area.X1; x++)
            {
                float t = Vector2.Distance(new(x, z), new(cx, cz)) / radius;
                if (t < 1) _world.Height[x, z] = World.MetresToHeight(World.HeightToMetres(_world.Height[x, z]) + metres * (1 - t * t * (3 - 2 * t)));
            }
    }, byHand: true);

    /// <summary>Level ground up to the POI, at its height.</summary>
    private void Yard(GridRect area, ushort level) => Run(s =>
    {
        s.Touch(_world.Height, area);
        for (int z = area.Z0; z < area.Z1; z++) _world.Height.Row(z)[area.X0..area.X1].Fill(level);
    }, byHand: true);

    [Theory]
    [InlineData(true, "road across the ramp before it")]
    [InlineData(true, "road across the ramp")]
    [InlineData(true, "road beside")]
    [InlineData(true, "highway under it")]
    [InlineData(true, "yard")]
    [InlineData(true, "mound")]
    [InlineData(true, "hollow")]
    [InlineData(false, "road across the ramp before it")]
    [InlineData(false, "road across the ramp")]
    [InlineData(false, "road beside")]
    [InlineData(false, "yard")]
    [InlineData(false, "mound")]
    [InlineData(false, "hollow")]
    public void Roads_that_stay_and_ground_shaped_by_hand_never_change(bool bridge, string kept)
    {
        if (kept == "road across the ramp before it") Draw(new(334, 60), new(340, 450));
        if (kept == "highway under it") Highway(2, new(334, 60), new(340, 450));
        if (bridge) Bridge();
        else AlongHighway();
        var shop = Place(Shop, 310, 288);
        var f = Footprint(shop);
        ushort level = _world.Height[310, 288];
        if (kept == "road across the ramp") Draw(new(342, 60), new(338, 450));
        if (kept == "road beside") Draw(new(280, 315), new(450, 310));
        if (kept == "yard") Yard(new(f.X1, f.Z0 - 4, f.X1 + 20, f.Z1 - 6), level);
        if (kept == "mound") Brush(f.X1 + 22, 280, 14, 4);
        if (kept == "hollow") Brush(336, 262, 10, -3);

        // The same take-down with nothing held for the POI.
        Run(s =>
        {
            s.TouchList(_settings.PlacedRoads, r => r.Clone(), GridRect.Empty);
            s.TouchList(_bridges, b => b.Clone(), GridRect.Empty);
            var ground = new GroundTakeDown(_world, Library, s, PlacedGroupSites.Read(_world, Library), _bridges, kept: null, bridge ? _bridges[0] : null);
            if (bridge) BridgeTool.TakeDown(_world, _bridges[0], s, ground);
            else ground.Restore(_settings.PlacedRoads[0].Ground);
        });
        var expected = Take();
        Assert.NotNull(_undo.Undo());

        if (bridge) Delete(_bridges[0]);
        else Remove(GeneratorStage.Highways);

        Assert.Equal(expected.Paint, _world.Roads!.Data);
        int checkedCells = 0;
        for (int i = 0; i < Size * Size; i++)
        {
            if (!_byHand.Contains(i) && !RoadPaint.IsRoad(expected.Paint[i])) continue;
            checkedCells++;
            Assert.True(expected.Height[i] == _world.Height.Data[i],
                $"The ground at {i % Size}, {i / Size} is {World.HeightToMetres(_world.Height.Data[i]):0.00} m and was to stay at {World.HeightToMetres(expected.Height[i]):0.00} m.");
        }
        Assert.True(checkedCells > 200);
        AssertLevel(shop, level);
        // The slope was made all the same.
        Assert.NotEqual(expected.Height, _world.Height.Data);
    }
}
