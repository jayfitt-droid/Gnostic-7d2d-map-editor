using System.Numerics;
using System.Xml.Linq;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
using MapEditor.Core.IO;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Tests;

/// <summary>An older highway goes from under the approach of a tunnel on another road, with a mountain between the two (#1089).</summary>
public sealed class TunnelOlderRoadTests
{
    private const int Size = 512;

    private static readonly RwgMixer Mixer = RwgMixer.Parse(XDocument.Parse("<rwgmixer/>"), Size);
    private static readonly PrefabLibrary Library = PrefabLibrary.Of([]);

    private readonly World _world = TestWorlds.Flat(Size, 40, water: true, roads: true);
    private readonly List<PlacedTunnel> _tunnels = [];
    private readonly GeneratorSettings _settings = new();
    private readonly UndoStack _undo = new();
    private readonly EditRunner _edits;
    private Exception? _error;

    public TunnelOlderRoadTests()
    {
        _edits = new(_undo);
        _edits.Failed += (_, e) => _error = e.Error;
        _world.Biomes = new IndexedLayer(new Grid<byte>(Size / 8, Size / 8), [BiomeLayout.ForestColor]);
    }

    private void Run(Action<EditSession> change) => Assert.True(_edits.Run(_world, "Edit", change), _error?.ToString());

    /// <summary>
    /// A gravel street from south to north on a slope that falls to the west, a highway along its southern part, a mountain over the end of the highway, and
    /// a tunnel for the street. The highway ends in front of the tunnel, so the tunnel isn't the highway's.
    /// </summary>
    /// <param name="width">How wide the gravel street is. The highway is 10 wide.</param>
    /// <param name="raised">How much the ground was raised over the highway, in metres, with an asphalt street on it instead of the gravel one.</param>
    private void Scene(bool oldRecord, float raised = 0, int width = 9)
    {
        for (int z = 0; z < Size; z++)
            for (int x = 0; x < Size; x++) _world.Height[x, z] = TerrainBrush.ToRaw(40 + 0.08f * (x - 256));
        if (raised == 0) Paint(RoadType.Gravel);
        List<Vector2> points = [new(256.5f, 30), new(256.5f, 205)];
        var road = new HighwayRoad { Type = RoadType.Asphalt, Radius = 5, Points = [.. points.Select(p => new[] { p.X, p.Y })] };
        Run(s =>
        {
            s.TouchList(_settings.PlacedRoads, r => r.Clone(), GridRect.Empty);
            GroundCaptures.Run(captures =>
            {
                var line = RoadOp.Centreline(points, RoadOp.CornerRounding(road.Type));
                new RoadLayer(_world, Library, s, captures, BuildCounter.None).Lay(road, new RoadPath(points, road.Type, road.Radius), line, [.. RoadOp.HeightProfile(_world, line, road.Type)]);
                return road;
            });
            _settings.PlacedRoads.Add(road);
        });
        // As projects from before format 7 have it: only the change of the height, and the paint from before.
        if (oldRecord)
            road.Ground = GroundRecord.WriteRuns(GroundRecord.ReadRuns(road.Ground).Select(r => r with
            {
                Kind = (byte)(r.Kind == 4 ? 3 : 2),
                Values = [.. Enumerable.Range(0, r.Count).Select(i => r.Kind == 4 ? r.Values[2 * i] - r.Values[2 * i + 1] : r.Values[2 * i])],
            }));
        _settings.Done.Add(GeneratorStage.Highways);

        if (raised > 0)
        {
            foreach (ref ushort cell in _world.Height.Data.AsSpan()) cell += (ushort)(raised * 257);
            Paint(RoadType.Asphalt);
        }

        var line = Enumerable.Range(0, 91).Select(i => 30 + i * 5).Select(z => new TunnelPoint(256.5f, z, World.HeightToMetres(_world.Height[256, z]))).ToList();
        for (int z = 180; z < 330; z++)
            for (int x = 0; x < Size; x++)
                _world.Height[x, z] = TerrainBrush.ToRaw(World.HeightToMetres(_world.Height[x, z]) + Math.Clamp(Math.Min(z - 180, 330 - z) * 0.7f, 0, 40));
        var plan = Assert.Single(TunnelTool.Plan(_world, Library, _tunnels, new(line, 9, 6, raised == 0 ? RoadType.Gravel : RoadType.Asphalt), [], _settings.PlacedRoads));
        Assert.Null(plan.Refusal);
        Run(s => TunnelTool.Add(_world, Library, _tunnels, plan, s, _settings, []));
        TunnelExport.AddPieces(Library, _world, _tunnels);

        void Paint(RoadType type)
        {
            for (int z = 20; z < 490; z++)
                for (int x = 256 - width / 2; x < 257 + width / 2; x++) _world.Roads![x, z] = (byte)type;
        }
    }

    private void RemoveHighways() => Run(s =>
        new GeneratorStages(_world, _settings, new(StampLibrary.Empty, Mixer, Library, BiomeTable.Vanilla), [], tunnels: _tunnels).Remove(GeneratorStage.Highways, s));

    /// <summary>The highway's paint reaches past the street on both sides, but not past the tunnel's width.</summary>
    [Theory]
    [InlineData(9)]
    [InlineData(5)]
    public void No_paint_stays_beside_a_narrower_street_when_the_highway_goes(int width)
    {
        Scene(oldRecord: false, width: width);
        RemoveHighways();
        Assert.Single(_tunnels);
        Assert.DoesNotContain((byte)RoadType.Asphalt, _world.Roads!.Data);
    }

    /// <summary>Both roads are asphalt, so only the height tells them apart.</summary>
    [Fact]
    public void The_paint_of_a_newer_road_far_above_the_highway_stays()
    {
        Scene(oldRecord: false, raised: 10);
        var approach = _tunnels[0].Grounds.Take(2).SelectMany(g => GroundRecord.HeightsIn(g, [new(252, 0, 261, 205)], Size)).Select(c => c.Key)
            .Where(key => _world.Roads!.Data[key] == (byte)RoadType.Asphalt).ToHashSet();
        Assert.True(approach.Count > 50);
        var height = _world.Height.Clone();
        RemoveHighways();
        Assert.Single(_tunnels);
        Assert.Equal(0, approach.Count(key => _world.Roads!.Data[key] != (byte)RoadType.Asphalt || _world.Height.Data[key] != height.Data[key]));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_mountain_closes_where_an_older_highway_went_from_under_the_approach(bool oldRecord)
    {
        Scene(oldRecord);
        var (height, roads) = (_world.Height.Clone(), _world.Roads!.Clone());
        // The ground that the tunnel found, where the mountain lay on it.
        var mountain = _tunnels[0].Grounds.Take(2).SelectMany(g => GroundRecord.HeightsIn(g, [new(0, 0, Size, Size)], Size))
            .Where(c => c.Value.Before - c.Value.After > 257 && c.Key / Size > 180).ToList();
        Assert.True(mountain.Count > 200);

        RemoveHighways();
        Assert.Single(_tunnels);
        Assert.Empty(_settings.PlacedRoads);
        Assert.Equal(0, mountain.Count(c => _world.Height.Data[c.Key] != c.Value.After));
        Assert.DoesNotContain((byte)RoadType.Asphalt, _world.Roads.Data);

        Run(s => TunnelTakeDown.RemoveToSolidGround(_world, Library, _tunnels, _tunnels[0], s, [], _settings));
        Assert.Equal(0, mountain.Count(c => _world.Height.Data[c.Key] != c.Value.Before));

        _undo.Undo();
        _undo.Undo();
        Assert.True(height.Data.AsSpan().SequenceEqual(_world.Height.Data));
        Assert.True(roads.Data.AsSpan().SequenceEqual(_world.Roads.Data));
        Assert.Single(_tunnels);
    }
}
