using System.Numerics;
using System.Text.Json;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Tests;

/// <summary>Tunnels that reach into a Keep area, and those beside something that stays (#1006).</summary>
public sealed class KeepAreaTunnelTests : KeepAreaBuildBase
{
    /// <summary>The road through the mountain, from south to north.</summary>
    private const float RoadX = 1512.5f;

    /// <summary>Over the road and the south end of the tunnel only.</summary>
    private static readonly GridRect SouthEnd = new(1480, 1400, 1544, 1472);

    /// <summary>A mountain from west to east, on level ground.</summary>
    private void Mountain() => Run(s =>
    {
        s.Touch(_world.Height, new GridRect(0, 0, Size, Size));
        for (int z = 1100; z < 1950; z++)
            for (int x = 1000; x < 2050; x++)
            {
                float share = Math.Clamp(Math.Min(Math.Min(x - 1000, 2050 - x), Math.Min(z - 1100, 1950 - z)) / 100f, 0, 1);
                float height = 47 + Math.Clamp(Math.Min(z - 1440, 1610 - z), 0, 40);
                _world.Height[x, z] = World.MetresToHeight(World.HeightToMetres(_world.Height[x, z]) * (1 - share) + height * share);
            }
    });

    private HighwayRoad Lay(EditSession session, RoadType type, float radius, float fromZ, float toZ)
    {
        List<Vector2> points = [new(RoadX, fromZ), new(RoadX, toZ)];
        var road = new HighwayRoad { Kind = type == RoadType.Asphalt ? HighwayKind.Highway : HighwayKind.Country, Type = type, Radius = radius, Points = [.. points.Select(p => new[] { p.X, p.Y })] };
        return GroundCaptures.Run(captures =>
        {
            var line = RoadOp.Centreline(points, RoadOp.CornerRounding(type));
            new RoadLayer(_world, _library, session, captures, StandingGround.CountFrom(_settings, session)).Lay(road, new RoadPath(points, type, radius), line,
                [.. RoadOp.HeightProfile(_world, line, type)]);
            return road;
        });
    }

    /// <summary>The tunnel of the road that lies there, all the way along it.</summary>
    private void AddTunnel(RoadType type, float width, float fromZ, float toZ)
    {
        var road = new TunnelRoad([.. Enumerable.Range(0, (int)(toZ - fromZ) / 5 + 1).Select(i => new TunnelPoint(RoadX, fromZ + i * 5, 47))], width, 6, type);
        var plan = Assert.Single(TunnelTool.Plan(_world, _library, _tunnels, road, _bridges, GeneratorStages.RoadsOf(_settings, highways: true)));
        Assert.Null(plan.Refusal);
        Run(s => TunnelTool.Add(_world, _library, _tunnels, plan, s, _settings, _bridges));
        IO.TunnelExport.AddPieces(_library, _world, _tunnels);
    }

    private string TunnelNow() => JsonSerializer.Serialize(_tunnels);

    /// <summary>Every edit of the stages, with the ones that build on what an earlier one planned.</summary>
    private (string Name, bool Roads, Action<EditSession> Edit)[] StageEdits() =>
    [
        ("terrain", false, s => _stages.Terrain(s)),
        ("terrain in an area", false, s => _stages.Terrain(s, area: new GridRect(5, 5, 7, 7))),
        ("plan towns", false, s => _stages.ReplanTowns(s)),
        ("towns", false, s => _stages.Towns(s)),
        ("features", false, s => _stages.Features(s)),
        ("highways", true, s => _stages.HighwaysIgnoringPlan(s)),
        ("plan roads", true, s => _stages.PlanRoads(s)),
        ("build roads", true, s => _stages.Highways(s)),
        ("wilderness", true, s => _stages.Wilderness(s)),
        ("spawns", false, s => _stages.Spawns(s)),
        ("biomes", false, s => _stages.RepaintBiomes(s)),
        ("remove spawns", false, s => _stages.Remove(GeneratorStage.Spawns, s)),
        ("remove wilderness", true, s => _stages.Remove(GeneratorStage.Wilderness, s)),
        ("remove highways", true, s => _stages.Remove(GeneratorStage.Highways, s)),
        ("remove features", false, s => _stages.Remove(GeneratorStage.Features, s)),
        ("build world", false, s =>
        {
            _stages.Terrain(s, buildingWorld: true);
            _stages.ReplanTowns(s);
            _stages.Towns(s);
            _stages.Features(s);
            _stages.HighwaysIgnoringPlan(s);
            _stages.Wilderness(s);
            _stages.Spawns(s);
        }),
    ];

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_tunnel_partly_in_an_area_stays_through_every_edit(bool highway)
    {
        _settings.BiomeMode = TerrainBiomeMode.AllBiomes;
        Mountain();
        var bare = Take();
        Run(s =>
        {
            GeneratorEditState.Touch(s, _settings);
            if (highway) _settings.PlacedRoads.Add(Lay(s, RoadType.Asphalt, HighwayStage.HighwayRadius, 1150, 1900));
            else RoadOp.Draw(_world, new RoadPath([new Vector2(RoadX, 1150), new Vector2(RoadX, 1900)], RoadType.Asphalt, HighwayStage.HighwayRadius), s);
        });
        // The road drawn by hand has no record, so what is under it doesn't come back.
        if (!highway) bare = Take();
        AddTunnel(RoadType.Asphalt, 16, 1150, 1900);
        Keep(SouthEnd);
        var tunnel = TunnelNow();
        Assert.Contains(_tunnels[0].Prefabs, p => _world.WorldToGrid(p.Z) > SouthEnd.Z1);

        async Task Check(string name, bool roads, Func<Task> edit)
        {
            var region = Region(roads);
            Assert.True(region.Keeps(_tunnels[0]));
            var before = Take();
            string[] items = ItemsIn(region);
            await edit();
            Assert.Equal((name, (0, 0, 0, 0, 0)), (name, Changes(region, before, items)));
            Assert.True(tunnel == TunnelNow(), $"The tunnel changed: {name}.");
            var after = Take();
            _undo.Undo();
            AssertSame(before, Take());
            Assert.Equal(tunnel, TunnelNow());
            _undo.Redo();
            AssertSame(after, Take());
            Assert.Equal(tunnel, TunnelNow());
        }
        foreach (var (name, roads, edit) in StageEdits())
            await Check(name, roads, () => { Run(edit); return Task.CompletedTask; });
        await Check("erosion", false, async () => Assert.NotNull(await Erosion.RunWholeMapAsync(_edits, _world, _library, new(1), _settings,
            stamps: _data.Stamps, bridges: _bridges, cancel: Cancel, tunnels: _tunnels)));

        // Without the area the tunnel goes with its road, or by hand from the drawn one.
        var kept = Region(forRoads: true);
        Keep();
        Run(s => _stages.Remove(GeneratorStage.Highways, s));
        if (!highway) Run(s => TunnelTakeDown.RemoveToSolidGround(_world, _library, _tunnels, _tunnels[0], s, _bridges, _settings));
        Assert.Empty(_tunnels);
        Assert.Empty(_settings.PlacedRoads);
        Assert.DoesNotContain(_world.Prefabs, p => TunnelPrefabs.IsPiece(p.Name));
        for (int z = 0; z < Size; z++)
            for (int x = 0; x < Size; x++)
                if (kept.Contains(x, z)) Assert.True(bare.Height[x + z * Size] == _world.Height[x, z], $"{x}, {z}: {bare.Height[x + z * Size]} is {_world.Height[x, z]} now.");
        if (highway) Assert.DoesNotContain(kept.Rectangles(new(0, 0, Size, Size)), r => RoadPaint.IsRoad(_world.Roads![r.X0, r.Z0]));
    }

    /// <summary>
    /// A POI in the area has its gravel road through the tunnel to a highway outside. That is cut where the tunnel's ground ends, and the next
    /// runs join it to the highway again from there.
    /// </summary>
    [Fact]
    public void The_road_of_a_kept_poi_goes_on_behind_its_tunnel()
    {
        const int highwayZ = 1850;
        Mountain();
        Run(s => RoadOp.Draw(_world, new RoadPath([new Vector2(1100, highwayZ), new Vector2(1950, highwayZ)], RoadType.Asphalt, 9), s));
        var bare = Take();
        Run(s =>
        {
            GeneratorEditState.Touch(s, _settings);
            s.TouchList(_world.Prefabs, p => p.Clone(), new GridRect(0, 0, Size, Size));
            var cabin = new PrefabInstance { Name = "cabin_01", Position = new Int3(_world.GridToWorld((int)RoadX - 15), 46, _world.GridToWorld(1330)) };
            _world.Prefabs.Add(cabin);
            _settings.PlacedWilderness.Add(new()
            {
                Name = cabin.Name, X = cabin.Position.X, Z = cabin.Position.Z, Drawn = true, Prefabs = [PlacedPrefab.Of(cabin)],
                Road = Lay(s, RoadType.Gravel, 3, 1364, highwayZ),
            });
        });
        AddTunnel(RoadType.Gravel, 5, 1364, highwayZ - 15);
        Keep(new GridRect(1480, 1320, 1544, 1472));
        var region = Region(forRoads: true);
        var poi = _settings.PlacedWilderness[0];
        Assert.True(region.Keeps(poi) && region.Keeps(_tunnels[0]));
        int edge = Enumerable.Range(1472, 400).First(z => !region.Contains((int)RoadX, z));
        Assert.InRange(edge, 1600, highwayZ - 60);
        var before = Take();
        string[] items = ItemsIn(region);
        string tunnel = TunnelNow();
        for (int seed = 20; seed < 23; seed++)
        {
            _settings.Wilderness.Seed = seed;
            Run(s => _stages.Wilderness(s));
            Assert.Equal((0, 0, 0, 0, 0), Changes(region, before, items));
            Assert.Equal(tunnel, TunnelNow());
            Assert.True(LeadsToHighway([RoadX, edge - 5]), $"The road of the POI ends at the tunnel with seed {seed}.");
            Assert.Single(_settings.PlacedWilderness, p => p.Prefabs.Count == 0 && p.Name == poi.Name && p.X == poi.X && p.Z == poi.Z);
            for (int z = edge - 10; z < edge + 10; z++)
                Assert.True(Math.Abs(_world.Height[(int)RoadX, z] - _world.Height[(int)RoadX, z - 1]) < 90, $"A step at {z}.");
        }
        Keep();
        Run(s => _stages.Remove(GeneratorStage.Wilderness, s));
        Assert.Empty(_tunnels);
        Assert.Empty(_settings.PlacedWilderness);
        var now = Take();
        Assert.Equal(bare.Prefabs, now.Prefabs);
        Assert.True(bare.Height.AsSpan().SequenceEqual(now.Height), "The ground is not as it was before the POI.");
        Assert.True(bare.Roads.AsSpan().SequenceEqual(now.Roads), "The road paint is not as it was before the POI.");
    }
}
