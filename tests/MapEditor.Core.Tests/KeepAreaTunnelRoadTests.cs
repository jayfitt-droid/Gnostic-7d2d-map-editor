using System.Numerics;
using System.Text.Json;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Tests;

/// <summary>How new roads go on from the road of a tunnel that stays with a Keep area (#1006).</summary>
public sealed partial class KeepAreaRoadTests
{
    private const float TunnelZ = 975;

    /// <summary>Two towns, a mountain between them, and the road from one to the other in a tunnel.</summary>
    private void TownsWithTunnel(RoadType type = RoadType.Asphalt, Action? beforeRoad = null)
    {
        for (int z = 0; z < Size; z++)
            for (int x = 0; x < Size; x++)
                _world.Height[x, z] = World.MetresToHeight(45 + Math.Clamp(Math.Min(x - 940, 1110 - x), 0, 40));
        Town(1, 6, gateway: type == RoadType.Asphalt);
        Town(11, 6, gateway: type == RoadType.Asphalt);
        // Again, as the ground above is new.
        foreach (var prefab in _world.Prefabs)
        {
            var tile = PrefabPlacer.Footprint(_world, prefab, Library);
            for (int z = tile.Z0; z < tile.Z1; z++) _world.Height.Row(z)[tile.X0..tile.X1].Fill(World.MetresToHeight(45));
        }
        beforeRoad?.Invoke();
        List<Vector2> points = [ExitOf(1, 6, 1), ExitOf(11, 6, 3)];
        if (points[0].X > points[1].X) points.Reverse();
        float radius = type == RoadType.Asphalt ? HighwayStage.HighwayRadius : HighwayStage.CountryRadius;
        var road = new HighwayRoad { Kind = type == RoadType.Asphalt ? HighwayKind.Highway : HighwayKind.Country, Type = type, Radius = radius, Points = [.. points.Select(p => new[] { p.X, p.Y })] };
        Run(s =>
        {
            GeneratorEditState.Touch(s, _settings);
            GroundCaptures.Run(captures =>
            {
                var line = RoadOp.Centreline(points, RoadOp.CornerRounding(type));
                new RoadLayer(_world, Library, s, captures, BuildCounter.None).Lay(road, new RoadPath(points, type, radius), line, [.. RoadOp.HeightProfile(_world, line, type)]);
                return true;
            });
            _settings.PlacedRoads.Add(road);
        });
        int count = (int)(points[1].X - points[0].X) / 5;
        var through = new TunnelRoad([.. Enumerable.Range(0, count).Select(i => new TunnelPoint(points[0].X + i * 5, points[0].Y, 45))], type == RoadType.Asphalt ? 16 : 7, 6, type);
        var plan = Assert.Single(TunnelTool.Plan(_world, Library, _tunnels, through, _bridges, GeneratorStages.RoadsOf(_settings, highways: true)));
        Assert.Null(plan.Refusal);
        Run(s => TunnelTool.Add(_world, Library, _tunnels, plan, s, _settings, _bridges));
    }

    private int EdgeOf(KeptRegion region, bool east) => east
        ? Enumerable.Range(0, Size).Last(x => region.Contains(x, (int)TunnelZ)) + 1 : Enumerable.Range(0, Size).First(x => region.Contains(x, (int)TunnelZ));

    /// <summary>
    /// The area lies over one end of the tunnel, its middle or all of it. The road ends where the tunnel's ground does, which is past the drawn
    /// area, and a new one goes on from there over the ground beside the tunnel that other roads keep off.
    /// </summary>
    [Theory]
    [InlineData(RoadType.Asphalt, 944, 976, "run")]
    [InlineData(RoadType.Asphalt, 1000, 1040, "plan")]
    [InlineData(RoadType.Asphalt, 1000, 1040, "reroll")]
    [InlineData(RoadType.Asphalt, 800, 1240, "run")]
    [InlineData(RoadType.Gravel, 1080, 1104, "run")]
    public void New_roads_join_the_road_of_a_tunnel_that_stays(RoadType type, int x0, int x1, string how)
    {
        // Gravel roads join a highway, not a town.
        Town(1, 2, gateway: true);
        Town(11, 2, gateway: true);
        ushort[]? ground = null;
        TownsWithTunnel(type, () => ground = [.. _world.Height.Data]);
        Keep(new GridRect(x0, 960, x1, 992));
        var region = Region();
        Assert.True(region.Keeps(_tunnels[0]));
        int west = EdgeOf(region, east: false), east = EdgeOf(region, east: true);
        Assert.True(west < TunnelBuffer.GroundOf(_tunnels[0]).Min(r => r.X0) + 1 && east > TunnelBuffer.GroundOf(_tunnels[0]).Max(r => r.X1) - 1);
        var before = Take();
        string tunnel = JsonSerializer.Serialize(_tunnels);
        var notes = new List<string>();
        for (int seed = 31; seed < 33; seed++)
        {
            if (how != "run")
            {
                notes.AddRange(Plan(seed).Notes);
                if (how == "reroll") notes.AddRange(Plan(seed + 10).Notes);
                Run(s => notes.AddRange(_stages.Highways(s, cancel: Cancel).Notes));
            }
            else notes.AddRange(Highways(seed).Notes);
            Assert.Empty(notes);
            Assert.Equal(0, ChangedIn(region, before));
            Assert.Equal(tunnel, JsonSerializer.Serialize(_tunnels));
            AssertJoint(new(west, TunnelZ), new(-1, 0), type == RoadType.Asphalt ? 6 : 2);
            AssertJoint(new(east - 1, TunnelZ), new(1, 0), type == RoadType.Asphalt ? 6 : 2);
            // Each end leads to a town. As the tunnel joins those, no highway does it beside the tunnel. The gravel ends meet at the highway
            // between the other towns.
            var streets = new[] { (1, 6), (11, 6), (1, 2), (11, 2) }.SelectMany(t => Enumerable.Range(0, 4).Select(d => ExitOf(t.Item1, t.Item2, d))).Where(Paved).ToList();
            Vector2 atWest = new(west + 5, TunnelZ), atEast = new(east - 5, TunnelZ);
            Assert.True(streets.Any(p => Joined(atWest, p)) && streets.Any(p => Joined(atEast, p)));
            Assert.Equal(type == RoadType.Gravel, Joined(atWest, atEast));
        }
        Keep();
        Run(s => _stages.Remove(GeneratorStage.Highways, s));
        Assert.Empty(_tunnels);
        Assert.Empty(_settings.PlacedRoads);
        Assert.True(ground.AsSpan().SequenceEqual(_world.Height.Data), "The ground is not as it was before the roads.");
        Assert.DoesNotContain(_world.Roads!.Data, RoadPaint.IsRoad);
    }

    /// <summary>New ground took the rest of a road that was drawn by hand. Its tunnel doesn't go with the highways that join it.</summary>
    [Fact]
    public void New_roads_join_the_tunnel_of_a_road_drawn_by_hand()
    {
        ushort[] ground = [];
        TownsWithTunnel(beforeRoad: () => ground = [.. _world.Height.Data]);
        _settings.PlacedRoads.Clear();
        Keep(new GridRect(1000, 960, 1040, 992));
        var region = Region();
        for (int z = 0; z < Size; z++)
            for (int x = 0; x < Size; x++)
                if (!region.Contains(x, z)) (_world.Height[x, z], _world.Roads![x, z]) = (ground[x + z * Size], 0);
        var before = Take();
        string tunnel = JsonSerializer.Serialize(_tunnels);
        Assert.Empty(Highways(31).Notes);
        Assert.Equal(0, ChangedIn(region, before));
        AssertJoint(new(EdgeOf(region, east: false), TunnelZ), new(-1, 0), 6);
        AssertJoint(new(EdgeOf(region, east: true) - 1, TunnelZ), new(1, 0), 6);
        Keep();
        Run(s => _stages.Remove(GeneratorStage.Highways, s));
        Assert.Equal(tunnel, JsonSerializer.Serialize(_tunnels));
        Assert.True(before.Height.AsSpan().SequenceEqual(_world.Height.Data) && before.Roads.AsSpan().SequenceEqual(_world.Roads!.Data), "The world is not as it was before the highways.");
    }

    /// <summary>
    /// The tunnel's short approaches lower only some of the cells of the road on rolling ground, and there are few metres of paint between
    /// their ends and the openings. New ground took the rest of the road.
    /// </summary>
    [Theory]
    [InlineData(-1, true)]
    [InlineData(10, true)]
    [InlineData(22, true)]
    [InlineData(-19, true)]
    [InlineData(27, true)]
    [InlineData(-33, true)]
    [InlineData(6, false)]
    [InlineData(24, false)]
    public void New_roads_join_a_tunnel_with_short_approaches(int degrees, bool rolling)
    {
        Vector2 middle = new(1024, 1000), way = Vector2.Transform(Vector2.UnitX, Matrix3x2.CreateRotation(degrees * MathF.PI / 180));
        for (int z = 0; z < Size; z++)
            for (int x = 0; x < Size; x++)
            {
                float along = MathF.Abs(Vector2.Dot(new Vector2(x, z) - middle, way));
                _world.Height[x, z] = World.MetresToHeight(45 + (rolling ? 2.5f : 0) * (MathF.Sin(x / 70f) + MathF.Cos(z / 55f)) * Math.Clamp((along - 60) / 80, 0, 1) + Math.Clamp(90 - along, 0, 40));
            }
        foreach (int x in new[] { 1, 11 })
            foreach (int z in new[] { 2, 10 }) Town(x, z, gateway: true);
        ushort[] ground = [.. _world.Height.Data];
        List<Vector2> points = [.. Enumerable.Range(0, 81).Select(i => middle + way * (i * 8.75f - 350))];
        Run(s => RoadOp.Draw(_world, new RoadPath(points, RoadType.Asphalt, HighwayStage.HighwayRadius, Grade: false), s));
        // Level under the mountain, and on the ground as it is outside.
        var through = points.ConvertAll(p => new TunnelPoint(p.X, p.Y, Vector2.Distance(p, middle) > 90 ? World.HeightToMetres(_world.Height[(int)p.X, (int)p.Y]) : 45));
        var plan = Assert.Single(TunnelTool.Plan(_world, Library, _tunnels, new TunnelRoad(through, 16, 6, RoadType.Asphalt), _bridges), p => p.Refusal is null);
        Run(s => TunnelTool.Add(_world, Library, _tunnels, plan, s, _settings, _bridges));
        Keep(new GridRect(1000, 976, 1048, 1024));
        var region = Region();
        for (int z = 0; z < Size; z++)
            for (int x = 0; x < Size; x++)
                if (!region.Contains(x, z)) (_world.Height[x, z], _world.Roads![x, z]) = (ground[x + z * Size], 0);
        var before = Take();
        var ends = HighwayStage.WithKeptRoads(_world, Library, _stages.ReadRoadTowns(), new(region, [], [])).Where(t => t.KeptRoads is not null).ToList();
        Assert.Equal(2, Assert.Single(ends).Exits.Count);
        Assert.Empty(Highways(7).Notes);
        Assert.Equal(0, ChangedIn(region, before));
        Assert.All(ends[0].Exits, e => AssertJoint(e.Point, e.Direction, back: 8));
        // The new roads don't cut into the mountain beside the tunnel.
        float cut = 0;
        for (int z = 0; z < Size; z++)
            for (int x = 0; x < Size; x++)
                if (MathF.Abs(Vector2.Dot(new Vector2(x, z) - middle, way)) < 70)
                    cut = MathF.Max(cut, MathF.Abs(before.Height[x + z * Size] - _world.Height[x, z]) / 257f);
        Assert.True(cut == 0, $"The mountain changed by {cut} m.");
    }

    /// <summary>Only the road out of the tunnel may go over the ground beside it.</summary>
    [Fact]
    public void Other_roads_still_keep_off_a_tunnel_that_stays()
    {
        TownsWithTunnel();
        Keep(new GridRect(1000, 960, 1040, 992));
        var plan = Plan();
        int index = Enumerable.Range(0, plan.Roads.Length).First(i => plan.Roads[i].StartsAtKeptRoad && plan.Roads[i].Line[0].X < 900);
        var road = plan.Roads[index];
        var start = road.Line[0].ToVector();
        var tunnel = _tunnels[0];
        bool Crosses(params Vector2[] line) => TunnelBuffer.CrossesRoad(_tunnels, line, HighwayStage.HighwayRadius, fromKeptRoad: true, toKeptRoad: false);
        Assert.True(TunnelBuffer.CrossesRoad(TunnelBuffer.Of(tunnel), [start, start - new Vector2(100, 0)], HighwayStage.HighwayRadius));
        Assert.False(Crosses(start, start - new Vector2(100, 0)));
        // It comes back beside the tunnel.
        Assert.True(Crosses(start, start - new Vector2(100, 0), start + new Vector2(-100, 100), start + new Vector2(200, 20)));
        // Straight back over the mountain, and from the end of another kept road beside the tunnel: over it or along it.
        Assert.True(Crosses(start, start + new Vector2(400, 0)));
        var other = new Vector2(1024, TunnelZ);
        while (TunnelBuffer.CrossesRoad(TunnelBuffer.Of(tunnel), [other, other - Vector2.UnitY], HighwayStage.HighwayRadius)) other.Y--;
        other.Y++;
        Assert.True(TunnelBuffer.CrossesRoad(TunnelBuffer.Of(tunnel), [other, other - Vector2.UnitY], HighwayStage.HighwayRadius));
        Assert.True(Crosses(other, other + new Vector2(0, 200)));
        Assert.True(Crosses(other, other + new Vector2(-300, 0)));
        Assert.False(Crosses(other, other - new Vector2(0, 200)));
        // Another road passes there.
        Assert.True(Crosses(start + new Vector2(-100, 15), start + new Vector2(300, 15)));

        // Nor over anything else that is kept clear beside the tunnel.
        var grid = new HighwayStage.PathGrid(_world, Library, new HighwayOptions(), kept: Region());
        var beside = new Vector2(1024, TunnelBuffer.GroundOf(tunnel).Max(r => r.Z1) + 28);
        Assert.True(grid.IsFree(beside));
        grid.KeepClear(new GridRect((int)beside.X - 5, (int)beside.Y - 5, (int)beside.X + 5, (int)beside.Y + 5));
        Assert.False(grid.IsFree(beside));

        // The route can be changed by hand as that of any road from an area.
        Run(s => Assert.True(_stages.ChangePlannedRoute(s, index, new(start.X - 150, start.Y + 150), Cancel)));
        var region = Region();
        var before = Take();
        Run(s => _stages.Highways(s, cancel: Cancel));
        Assert.Equal(0, ChangedIn(region, before));
        AssertJoint(new(EdgeOf(region, east: false), TunnelZ), new(-1, 0));
    }

    /// <summary>The route was changed to come back beside the tunnel, near the end the road starts from.</summary>
    [Theory]
    [InlineData(20, 60)]
    [InlineData(100, 55)]
    public void A_road_that_comes_back_beside_its_tunnel_has_no_gap(int dx, int dz)
    {
        Town(1, 2, gateway: true);
        Town(11, 2, gateway: true);
        TownsWithTunnel(RoadType.Gravel);
        Keep(new GridRect(1000, 960, 1040, 992));
        var plan = Plan();
        int index = Enumerable.Range(0, plan.Roads.Length).First(i => plan.Roads[i].StartsAtKeptRoad && plan.Roads[i].Line[0].X < 1000);
        var start = plan.Roads[index].Line[0].ToVector();
        Run(s => Assert.True(_stages.ChangePlannedRoute(s, index, new(start.X + dx, start.Y + dz), Cancel)));
        var line = _settings.RoadPlan!.Roads[index].Line.Select(p => p.ToVector()).ToList();
        Assert.Contains(line, p => p.X > start.X + 10);
        Run(s => _stages.Highways(s, cancel: Cancel));
        Assert.DoesNotContain(TunnelBuffer.Metres(line), p => !Paved(p));
    }
}
