using System.Numerics;
using System.Text.Json;
using System.Xml.Linq;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
using MapEditor.Core.IO;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Tests;

/// <summary>
/// A tunnel's line lies some centimetres off the highway on hilly ground. The highway still takes all of its paint away, also at the
/// approaches (#1085).
/// </summary>
public sealed class TunnelRoadPaintTests
{
    private const int Size = 512;

    private static readonly RwgMixer Mixer = RwgMixer.Parse(XDocument.Parse("""
        <rwgmixer><world name="t"><property name="world_size" value="0,99000"/></world></rwgmixer>
        """), Size);

    private readonly World _world = TestWorlds.Flat(Size, 40, water: true, roads: true);
    private readonly PrefabLibrary _library = PrefabLibrary.Of([]);
    private readonly List<PlacedTunnel> _tunnels = [];
    private readonly GeneratorSettings _settings = new();
    private readonly UndoStack _undo = new();
    private readonly EditRunner _edits;
    private Exception? _error;

    public TunnelRoadPaintTests()
    {
        _edits = new(_undo);
        _edits.Failed += (_, e) => _error = e.Error;
        _world.Biomes = new IndexedLayer(new Grid<byte>(Size / 8, Size / 8), [BiomeLayout.ForestColor]);
    }

    private void Run(Action<EditSession> change) => Assert.True(_edits.Run(_world, "Edit", change), _error?.ToString());

    /// <summary>Hills, a highway from south to north, and a mountain range over it with a tunnel. Returns the ground from before the range.</summary>
    /// <param name="raised">How much the road was raised by hand before the range, in metres.</param>
    private Grid<ushort> Scene(int seed = 13, float raised = 0)
    {
        var cancel = TestContext.Current.CancellationToken;
        var hills = MountainRange.Plan(MountainRange.MeasureOutline(Size, [(10, 10), (505, 10), (505, 505), (10, 505)], cancel)!,
            new(MountainRangeType.Hills, Height: 20, SlopeWidth: 95, RidgeSpacing: 185, Seed: seed), cancel);
        Run(s => MountainRange.Prepare(_world, _library, hills, cancel: cancel).Apply(_world, s));

        List<Vector2> points = [new(256.5f, 20), new(256.5f, 490)];
        var plan = new RoadPlan(1, true, [new(HighwayKind.Highway, [.. points.Select(p => new RoadPlanPoint(p))],
            [.. RoadOp.Centreline(points).Select(p => new RoadPlanPoint(p))], false, false)], [], []);
        Run(s => HighwayStage.Build(_world, plan, _settings.PlacedRoads, _library, Mixer, [], s));
        Assert.Single(_settings.PlacedRoads);
        _settings.Done.Add(GeneratorStage.Highways);
        if (raised > 0) Run(s =>
        {
            s.Touch(_world.Height, new(0, 0, Size, Size));
            for (int z = 0; z < Size; z++)
                for (int x = 236; x < 278; x++) _world.Height[x, z] += (ushort)(raised * 257);
        });
        var before = _world.Height.Clone();

        var outline = MountainRange.MeasureOutline(Size, [(90, 100), (420, 100), (420, 412), (90, 412)], cancel)!;
        var range = new MountainRangeTunnels(_world, _library, MountainRange.Protect(_world, _library, outline, cancel: cancel), CrossingRoads.Find(_world, outline, cancel),
            _tunnels, [], _settings.PlacedRoads).Plan(MountainRange.Plan(outline, new(MountainRangeType.Highland, Height: 65, SlopeWidth: 60), cancel), cancel);
        Run(s => range.Apply(_world, _tunnels, s));
        Assert.Single(_tunnels);
        TunnelExport.AddPieces(_library, _world, _tunnels);
        return before;
    }

    private void Open() => Run(s => TunnelTakeDown.RemoveToOpenCutting(_world, _library, _tunnels, _tunnels[0], s, [], _settings));

    private void Close() => Run(s => TunnelTakeDown.RemoveToSolidGround(_world, _library, _tunnels, _tunnels[0], s, [], _settings));

    private void RemoveHighways() => Run(s =>
        new GeneratorStages(_world, _settings, new(StampLibrary.Empty, Mixer, _library, BiomeTable.Vanilla), [], tunnels: _tunnels).Remove(GeneratorStage.Highways, s));

    private (ushort[], byte[], string) State() => ([.. _world.Height.Data], [.. _world.Roads!.Data], JsonSerializer.Serialize(new { _settings.PlacedRoads, _tunnels }));

    private void AssertUndoes((ushort[] Height, byte[] Roads, string Records) before)
    {
        _undo.Undo();
        var now = State();
        Assert.True(before.Height.AsSpan().SequenceEqual(now.Item1));
        Assert.True(before.Roads.AsSpan().SequenceEqual(now.Item2));
        Assert.Equal(before.Records, now.Item3);
        _undo.Redo();
    }

    /// <summary>The cells (x + z * size) that the tunnel's approaches lowered, with the heights they got.</summary>
    private static Dictionary<int, int> Approaches(PlacedTunnel tunnel) =>
        tunnel.Grounds.Take(2).SelectMany(GroundRecord.ChangedHeights).GroupBy(c => c.X + c.Z * Size).ToDictionary(g => g.Key, g => g.Last().After);

    // ---- the paint ----

    /// <summary>In the first hills the range raises the road a little at the foot of both approaches, in the second at one of them.</summary>
    [Theory]
    [InlineData("stands", 13)]
    [InlineData("stands", 16)]
    [InlineData("solid ground", 13)]
    [InlineData("open cutting", 13)]
    [InlineData("open cutting", 16)]
    public void The_highway_takes_all_of_its_paint_away_in_hills(string tunnel, int seed)
    {
        Scene(seed);
        var before = State();
        if (tunnel != "stands")
        {
            if (tunnel == "solid ground") Close();
            else Open();
            AssertUndoes(before);
            before = State();
        }
        RemoveHighways();
        Assert.Equal(0, _world.Roads!.Data.Count(RoadPaint.IsRoad));
        AssertUndoes(before);
    }

    [Fact]
    public void An_open_cutting_leaves_the_road_at_the_height_from_before_the_tunnel()
    {
        var was = Scene();
        var paint = GroundRecord.RoadRuns(_settings.PlacedRoads[0].Ground).SelectMany(r => Enumerable.Range(r.X0 + r.Z * Size, r.Count)).ToList();
        var ground = _world.Height.Clone();
        var approaches = Approaches(_tunnels[0]);
        var layout = new TunnelLayout(_tunnels[0]);
        Assert.Contains(paint, key => approaches.ContainsKey(key) && ground.Data[key] != was.Data[key]);
        Open();
        Assert.Equal(0, paint.Count(key => Math.Abs(_world.Height.Data[key] - was.Data[key]) > 13));
        Assert.Equal(0, paint.Count(key => approaches.ContainsKey(key) && _world.Height.Data[key] != was.Data[key]));
        // On and beside the approaches, where the valley didn't cut, the road and its level strips stay as even as they were. On the banks a
        // step can grow where the valley's bank meets the approach's, but not past their slope.
        double worst = 0, steepest = 0;
        foreach (int key in approaches.Keys)
            foreach (int next in new[] { key - 1, key + 1, key - Size, key + Size })
            {
                if (Math.Abs(_world.Height.Data[key] - ground.Data[key]) >= 128 || Math.Abs(_world.Height.Data[next] - ground.Data[next]) >= 128) continue;
                double now = Math.Abs(_world.Height.Data[key] - _world.Height.Data[next]) / 257.0, grown = now - Math.Abs(ground.Data[key] - ground.Data[next]) / 257.0;
                if (IsBed(key) && IsBed(next)) worst = Math.Max(worst, grown);
                else if (grown > 0.15) steepest = Math.Max(steepest, now);
            }
        Assert.InRange(worst, 0.0, 0.15);
        Assert.InRange(steepest, 0.0, OpenCutting.Slope + 0.05);

        bool IsBed(int key) => layout.Field.TryGet(key % Size, key / Size, out var cell) && cell.Offset <= layout.Half + TunnelCutting.Verge;
    }

    // ---- what stays ----

    [Fact]
    public void Later_edits_on_the_approaches_stay_after_an_open_cutting()
    {
        var was = Scene();
        var road = _settings.PlacedRoads[0];
        int[] cells = [.. Approaches(_tunnels[0]).Where(c => _world.Height.Data[c.Key] == c.Value && _world.Roads!.Data[c.Key] == (byte)road.Type && was.Data[c.Key] != c.Value)
            .Select(c => c.Key).Order()];
        int up = cells[0], down = cells[^1];
        ushort raised = (ushort)(_world.Height.Data[up] + 60), lowered = (ushort)(_world.Height.Data[down] - 60);
        Run(s =>
        {
            s.Touch(_world.Height, new(0, 0, Size, Size));
            (_world.Height.Data[up], _world.Height.Data[down]) = (raised, lowered);
        });
        var before = State();
        Open();
        Assert.Equal((raised, lowered), (_world.Height.Data[up], _world.Height.Data[down]));
        Assert.Equal(0, cells[1..^1].Count(key => _world.Height.Data[key] != was.Data[key]));
        AssertUndoes(before);
    }

    /// <summary>The road was raised by hand from the foot of the approach on. The tunnel has nothing to do with that.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Paint_on_a_road_raised_by_hand_stays(bool open)
    {
        Scene();
        int first = Approaches(_tunnels[0]).Keys.Where(key => RoadPaint.IsRoad(_world.Roads!.Data[key])).Min() / Size;
        Run(s =>
        {
            s.Touch(_world.Height, new(0, 0, Size, Size));
            for (int z = first - 40; z < first; z++)
                for (int x = 240; x < 274; x++) _world.Height[x, z] += 50;
        });
        var (height, roads) = (_world.Height.Clone(), _world.Roads!.Clone());
        if (open) Open();
        else Close();
        for (int z = 0; z < first; z++)
        {
            Assert.True(height.Row(z).SequenceEqual(_world.Height.Row(z)), $"The ground changed in row {z}.");
            Assert.True(roads.Row(z).SequenceEqual(_world.Roads.Row(z)), $"The paint changed in row {z}.");
        }
    }

    /// <summary>The tunnel's line lies on the raised road, so only the road's record knows that the ground is higher than the road left it.</summary>
    [Theory]
    [InlineData(true, 0.3f)]
    [InlineData(false, 0.3f)]
    [InlineData(true, 3)]
    [InlineData(false, 3)]
    public void A_road_raised_by_hand_before_the_tunnel_stays_in_front_of_the_approaches(bool open, float raised)
    {
        Scene(raised: raised);
        var (height, roads) = (_world.Height.Clone(), _world.Roads!.Clone());
        var approaches = _tunnels[0].Grounds.Take(2).SelectMany(g => GroundRecord.HeightsIn(g, [new(0, 0, Size, Size)], Size)).Select(c => c.Key).ToHashSet();
        int portal = Math.Min(_tunnels[0].Start.At, _tunnels[0].End.At);
        int[] road = [.. Enumerable.Range(0, portal * Size).Where(key => RoadPaint.IsRoad(roads.Data[key]) && !approaches.Contains(key))];
        Assert.True(road.Length > 500);
        if (open) Open();
        else Close();
        Assert.Equal(0, road.Count(key => _world.Height.Data[key] != height.Data[key] || _world.Roads.Data[key] != roads.Data[key]));
    }
}
