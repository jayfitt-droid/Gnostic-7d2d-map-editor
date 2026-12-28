using System.Numerics;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.IO;
using MapEditor.Core.Localization;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;
using MapEditor.Core.Rendering;

namespace MapEditor.Core.Tests;

/// <summary>Tunnels on the map: where they lie, what a click hits, and that their pieces are left alone.</summary>
public sealed class TunnelMapTests
{
    private const int Size = 512;

    private static readonly PrefabInfo House = new("house", "", new(60, 8, 60), -1, 0, 0, [], null);
    private static readonly PrefabInfo Tile = House with { Name = "rwg_tile_test", Size = new(150, 10, 150) };
    private static readonly PrefabInfo Car = House with { Name = "part_car", Size = new(4, 2, 4), Tags = ["part"] };

    /// <summary>A record on a line of points, with openings on the planes at <paramref name="start"/> and <paramref name="end"/> on z.</summary>
    private static PlacedTunnel Record(IEnumerable<(double X, double Z, double Floor)> points, int start, int end, float width = 9)
    {
        List<TunnelPoint> line = [.. points.Select(p => new TunnelPoint((float)p.X, (float)p.Z, (float)p.Floor))];
        var measured = new TunnelLine(line);
        return new() { Line = line, Width = width, InsideHeight = 6, Surface = RoadType.Asphalt, Start = new(true, start, 1, Along(start)), End = new(true, end, -1, Along(end)) };

        float Along(int z)
        {
            int i = Enumerable.Range(1, line.Count - 1).First(i => line[i].Z >= z);
            float t = (z - line[i - 1].Z) / (line[i].Z - line[i - 1].Z);
            return (float)(measured.Along(i - 1) + t * (measured.Along(i) - measured.Along(i - 1)));
        }
    }

    private static PlacedTunnel Straight(float x = 100.5f) => Record([(x, 60, 40), (x, 200, 40)], 90, 170);

    /// <summary>From (56, 56) to the north-east.</summary>
    private static PlacedTunnel Diagonal(float width = 9) => Record([(56, 56, 40), (256, 256, 40)], 100, 200, width);

    private static TunnelOwners Owners(params PlacedTunnel[] tunnels) => TunnelOwners.Of(TestWorlds.Flat(Size), tunnels);

    private static void AssertNear(Vector2 expected, Vector2 actual) => Assert.True(Vector2.Distance(expected, actual) < 0.02, $"{expected} and {actual}");

    // ---- where it lies ----

    [Fact]
    public void A_straight_tunnel_is_the_road_between_its_openings()
    {
        var outline = new TunnelOutline(Straight());
        Assert.Equal([new(100.5f, 90), new(100.5f, 170)], outline.Middle);
        Assert.Equal([new(96, 90), new(96, 170)], outline.Left);
        Assert.Equal([new(105, 90), new(105, 170)], outline.Right);
        // The wall reaches two blocks past the road on both sides.
        Assert.Equal((new Vector2(94, 90), new Vector2(107, 90)), outline.StartPortal);
        Assert.Equal((new Vector2(94, 170), new Vector2(107, 170)), outline.EndPortal);
        Assert.Equal(new GridRect(94, 90, 107, 170), outline.Bounds);
        Assert.Equal(0, outline.MaxSlope);
    }

    [Fact]
    public void An_opening_on_x_has_its_portal_along_z()
    {
        var tunnel = new PlacedTunnel { Line = [new(200, 50, 40), new(60, 50, 40)], Width = 6, InsideHeight = 6, Surface = RoadType.Gravel,
            Start = new(false, 180, -1, 20), End = new(false, 80, 1, 120) };
        var outline = new TunnelOutline(tunnel);
        // Going west, left is south.
        Assert.Equal([new(180, 47), new(80, 47)], outline.Left);
        Assert.Equal((new Vector2(180, 45), new Vector2(180, 55)), outline.StartPortal);
        Assert.Equal((new Vector2(80, 45), new Vector2(80, 55)), outline.EndPortal);
    }

    [Fact]
    public void The_edges_of_a_curve_keep_their_distance_and_end_at_the_portals()
    {
        // A bend of 100 m radius round (200, 100), going west to north.
        const double radius = 100;
        var tunnel = Record(Enumerable.Range(0, 61).Select(i => (i - 10) * Math.PI / 180)
            .Select(a => (200 - radius * Math.Cos(a), 100 + radius * Math.Sin(a), 40.0)), 100, 160);
        var outline = new TunnelOutline(tunnel);
        var centre = new Vector2(200, 100);
        Assert.True(outline.Left.Count > 30);
        Assert.All(outline.Left, p => Assert.InRange(Vector2.Distance(centre, p), 104.4f, 104.6f));
        Assert.All(outline.Right, p => Assert.InRange(Vector2.Distance(centre, p), 95.4f, 95.6f));
        foreach (var edge in new[] { outline.Left, outline.Right })
        {
            Assert.Equal((100, 160), (edge[0].Y, edge[^1].Y), (a, b) => Math.Abs(a.Item1 - b.Item1) < 0.01 && Math.Abs(a.Item2 - b.Item2) < 0.01);
            Assert.All(edge.Zip(edge.Skip(1)), p => Assert.True(p.Second.Y > p.First.Y));
        }
    }

    [Theory]
    [InlineData(9)]
    [InlineData(18)]
    public void The_edges_of_a_road_at_45_degrees_end_at_the_portals_too(float width)
    {
        var outline = new TunnelOutline(Diagonal(width));
        float aside = width / 2 * MathF.Sqrt(2);
        AssertNear(new(100, 100), outline.Middle[0]);
        AssertNear(new(100 - aside, 100), outline.Left[0]);
        AssertNear(new(100 + aside, 100), outline.Right[0]);
        AssertNear(new(200 - aside, 200), outline.Left[^1]);
        AssertNear(new(200 + aside, 200), outline.Right[^1]);
        AssertNear(new(98 - aside, 100), outline.StartPortal.From);
        AssertNear(new(102 + aside, 100), outline.StartPortal.To);
    }

    [Fact]
    public void An_edge_goes_on_past_a_line_that_stops_at_the_opening()
    {
        var tunnel = Diagonal();
        tunnel.Line = [new(100, 100, 40), new(200, 200, 40)];
        (tunnel.Start, tunnel.End) = (tunnel.Start with { Along = 0 }, tunnel.End with { Along = 141.42f });
        var (full, cut) = (new TunnelOutline(Diagonal()), new TunnelOutline(tunnel));
        AssertNear(full.Left[0], cut.Left[0]);
        AssertNear(full.Right[^1], cut.Right[^1]);
    }

    [Fact]
    public void The_steepest_part_counts_only_between_the_openings()
    {
        var tunnel = Record([(100, 60, 60), (100, 80, 40), (100, 120, 42), (100, 150, 38), (100, 200, 38)], 90, 170);
        Assert.Equal(4 / 30f, new TunnelOutline(tunnel).MaxSlope, 0.0001f);
    }

    /// <summary>The marks on the map agree with the walls that are built.</summary>
    [Theory]
    [InlineData(9)]
    [InlineData(18)]
    public void The_portals_lie_where_the_walls_are_built(float width)
    {
        foreach (var tunnel in new[] { Straight(), Diagonal(width) })
        {
            var outline = new TunnelOutline(tunnel);
            var walls = new TunnelLayout(tunnel).Portals;
            foreach (var (wall, portal) in walls.Zip([outline.StartPortal, outline.EndPortal]))
            {
                Assert.InRange(portal.From.X - (wall.From - TunnelPortal.Jamb), -0.01, 2);
                Assert.InRange(wall.To + 1 + TunnelPortal.Jamb - portal.To.X, -0.01, 2);
            }
        }
    }

    // ---- clicks ----

    [Fact]
    public void A_click_hits_the_road_and_the_portals_and_nothing_beside_them()
    {
        var straight = Straight();
        var owners = Owners(straight);
        bool Hits(float x, float z) => ReferenceEquals(owners.HitTest(new(x, z), 1)?.Tunnel, straight);
        Assert.True(Hits(100, 130));
        Assert.True(Hits(96.2f, 91));
        Assert.True(Hits(104.8f, 169));
        Assert.True(Hits(94.5f, 90.5f)); // The wall beside the road.
        Assert.False(Hits(94.5f, 95));
        Assert.False(Hits(107, 130));
        Assert.False(Hits(100, 85));
        Assert.False(Hits(100, 175));

        // At 45 degrees the road's corner at the opening is a hit, although the middle of the road there is still outside.
        var slanted = new TunnelOutline(Diagonal());
        Assert.True(slanted.Contains(new(105.5f, 101.5f)));
        Assert.False(slanted.Contains(new(97, 95)));
        Assert.False(slanted.Contains(new(150, 160)));
    }

    [Fact]
    public void A_near_miss_counts_when_the_road_is_narrow_on_screen()
    {
        var owners = Owners(Straight());
        var beside = new Vector2(115, 130);
        Assert.Null(owners.HitTest(beside, 1));
        Assert.NotNull(owners.HitTest(beside, 0.2)); // 4 DIPs are 20 m.
        Assert.Null(owners.HitTest(new(125, 130), 0.2));
        Assert.NotNull(owners.HitTest(new(100, 75), 0.2));

        // One that is really hit wins, also when it is earlier in the list.
        var (near, hit) = (Straight(115), Straight());
        Assert.Same(hit, Owners(hit, near).HitTest(new(101, 130), 0.2)!.Tunnel);
    }

    [Fact]
    public void Where_two_tunnels_cross_the_last_one_wins()
    {
        var (first, second) = (Straight(150), Diagonal());
        Assert.Same(second, Owners(first, second).HitTest(new(150, 150), 1)!.Tunnel);
        Assert.Same(first, Owners(second, first).HitTest(new(150, 150), 1)!.Tunnel);
        Assert.Same(first, Owners(first, second).HitTest(new(150, 110), 1)!.Tunnel);
    }

    // ---- the pieces ----

    /// <summary>A road north through a mountain with its tunnel built, at x 256 from z 200 to 300.</summary>
    private static (World World, List<PlacedTunnel> Tunnels, PrefabLibrary Library, EditRunner Edits, UndoStack Undo) Built()
    {
        var (world, road) = TunnelTests.Blocks((200, 300, 70));
        var (tunnels, undo) = (new List<PlacedTunnel>(), new UndoStack());
        var edits = new EditRunner(undo);
        var plan = Assert.Single(TunnelTool.Plan(world, PrefabLibrary.Empty, [], road));
        Assert.True(edits.Run(world, "Tunnel", s => TunnelTool.Add(world, PrefabLibrary.Empty, tunnels, plan, s)));
        var library = PrefabLibrary.Of([House, Tile, Car]);
        TunnelExport.AddPieces(library, world, tunnels);
        return (world, tunnels, library, edits, undo);
    }

    private static PrefabInstance Add(World world, PrefabInfo info, int gridX, int gridZ, int y = 109)
    {
        var prefab = new PrefabInstance { Name = info.Name, Position = new(gridX - Size / 2, y, gridZ - Size / 2) };
        world.Prefabs.Add(prefab);
        return prefab;
    }

    private static PrefabInstance[] Pieces(World world) => [.. world.Prefabs.Where(p => TunnelPrefabs.IsPiece(p.Name))];

    [Fact]
    public void The_owners_follow_edits_undo_and_redo()
    {
        var (world, tunnels, library, edits, undo) = Built();
        var car = Add(world, Car, 20, 20);
        var stray = Add(world, House with { Name = "gnostic_tunnel_stray" }, 40, 40);
        var owners = TunnelOwners.Of(world, tunnels);
        Assert.Equal((tunnels[0].Prefabs.Count, 1), (owners.PieceCount, owners.Outlines.Count));
        Assert.All(Pieces(world).Where(p => p != stray), p => Assert.Same(tunnels[0], owners.OwnerOf(p)));
        Assert.False(owners.Owns(car));
        Assert.False(owners.Owns(stray)); // Without a record it is an ordinary part.

        // An undo puts other objects in the world.
        Assert.True(edits.Run(world, "Delete", s => PrefabPlacer.Delete(world, library, car, s)));
        Assert.NotNull(undo.Undo());
        owners = TunnelOwners.Of(world, tunnels);
        Assert.Equal(tunnels[0].Prefabs.Count, Pieces(world).Count(owners.Owns));

        world.Prefabs.RemoveAll(p => p.Name is "gnostic_tunnel_stray" or "part_car");
        Assert.NotNull(undo.Undo()); // The tunnel itself.
        Assert.Same(TunnelOwners.None, TunnelOwners.Of(world, tunnels));
        Assert.NotNull(undo.Redo());
        owners = TunnelOwners.Of(world, tunnels);
        Assert.All(Pieces(world), p => Assert.Same(tunnels[0], owners.OwnerOf(p)));
        Assert.Equal(tunnels[0].Prefabs.Count, owners.PieceCount);
    }

    [Fact]
    public void A_background_edit_leaves_the_shown_pieces_owned()
    {
        var (world, tunnels, _, _, _) = Built();
        var owners = TunnelOwners.Of(world, tunnels);
        world.HoldShownPrefabs();
        world.Prefabs.Clear();
        tunnels.Clear();
        Assert.All(world.ShownPrefabs, p => Assert.True(owners.Owns(p)));
        Assert.Single(owners.Outlines);
    }

    [Fact]
    public void A_click_goes_through_the_pieces_to_the_prefab_on_the_mountain()
    {
        var (world, tunnels, library, _, _) = Built();
        var owners = TunnelOwners.Of(world, tunnels);
        Assert.True(TunnelPrefabs.IsPiece(WorldQuery.PrefabAt(world, 0, 0, library)?.Name));
        Assert.Null(WorldQuery.PrefabAt(world, 0, 0, library, tunnels: owners));
        Assert.Null(WorldQuery.At(world, 256, 256, BiomeTable.Vanilla, library, owners)!.Prefab);
        // Also when no game folder is set, so that nothing says that they are parts.
        Assert.Null(WorldQuery.PrefabAt(world, tunnels[0].Prefabs[0].X, tunnels[0].Prefabs[0].Z, PrefabLibrary.Empty, info => info is not { IsPart: true }, tunnels: owners));

        var house = Add(world, House, 226, 226);
        Assert.Same(house, WorldQuery.PrefabAt(world, 0, 0, library, tunnels: owners));
    }

    [Fact]
    public void A_box_leaves_the_pieces_out()
    {
        var (world, tunnels, library, _, _) = Built();
        var owners = TunnelOwners.Of(world, tunnels);
        var car = Add(world, Car, 256, 250);
        Assert.Equal(tunnels[0].Prefabs.Count + 1, PrefabGroup.InBox(world, library, 0, 0, Size, Size).Prefabs.Count());
        Assert.Equal([car], PrefabGroup.InBox(world, library, 0, 0, Size, Size, owners.Owns).Prefabs);
    }

    [Theory]
    [InlineData("rwg_tile_test")]
    [InlineData("house")]
    public void What_stands_on_the_mountain_moves_copies_and_goes_without_the_pieces(string name)
    {
        var (world, tunnels, library, edits, undo) = Built();
        var info = library.Find(name)!;
        var top = Add(world, info, 256 - info.Size.X / 2, 250 - info.Size.Z / 2);
        var car = Add(world, Car, 256, 250);
        var before = Pieces(world).Select(p => (p.Name, p.Position)).ToArray();
        // Pieces lie wholly under it, as the parts of a POI do.
        var area = PrefabPlacer.Footprint(world, top, library);
        Assert.Contains(Pieces(world), p => PrefabPlacer.Footprint(world, p, library) is var r && r.Union(area) == area);

        Assert.Equal([car], PrefabPlacer.Contents(world, library, top));
        var capture = PoiGroupCapture.Capture(world, library, [top], [], _ => false);
        Assert.Equal([info.Name, Car.Name], capture.Pieces.Select(p => p.Name));
        Assert.Equal(2, PrefabClipboard.Capture(world, library, [top], [], _ => false, out _).Count);

        Assert.True(edits.Run(world, "Move", s => PrefabPlacer.Move(world, library, top, new(top.Position.X + 40, 109, top.Position.Z, 0), false, s)));
        Assert.Equal(before, Pieces(world).Select(p => (p.Name, p.Position)));
        Assert.True(edits.Run(world, "Move selection", s => Assert.Null(new PrefabGroup(world, library, [top], []).Apply(-40, 0, 0, false, true, s))));
        Assert.Equal(before, Pieces(world).Select(p => (p.Name, p.Position)));
        // Turning on the spot isn't stopped by what lies under the ground.
        Assert.True(edits.Run(world, "Turn", s => Assert.Null(new PrefabGroup(world, library, [top], []).Apply(0, 0, 1, false, false, s))));
        Assert.Equal(before, Pieces(world).Select(p => (p.Name, p.Position)));

        Assert.True(edits.Run(world, "Delete", s => Assert.Equal(2, PrefabPlacer.Delete(world, library, top, s))));
        Assert.Equal(before, world.Prefabs.Select(p => (p.Name, p.Position)));
        Assert.NotNull(undo.Undo());
        var again = world.Prefabs.Single(p => p.Name == name);
        Assert.True(edits.Run(world, "Delete selection", s => Assert.Null(new PrefabGroup(world, library, [again], []).Delete(s))));
        Assert.Equal(before, world.Prefabs.Select(p => (p.Name, p.Position)));
    }

    [Fact]
    public void Replacing_a_missing_prefab_leaves_the_pieces()
    {
        var (world, tunnels, library, edits, _) = Built();
        Add(world, House with { Name = "lost" }, 226, 220); // One piece lies wholly under it.
        var original = PoiCompatibility.FactsFor(House with { Name = "lost" });
        Assert.True(PoiCompatibility.Replace(world, library, edits, [new("lost", 1, original, House, false)]));
        Assert.Equal(tunnels[0].Prefabs.Count, Pieces(world).Length);
        Assert.Single(world.Prefabs, p => p.Name == "house");
    }

    [Fact]
    public void A_poi_group_cannot_be_placed_over_a_tunnel()
    {
        var (world, _, library, _, _) = Built();
        var group = new PoiGroup(new PoiGroupFile("two.xml", "Test", [new("house", new(0, 40, 0), 0), new("house", new(60, 40, 0), 0)]), library);
        var placer = new PoiGroupPlacer(world, library);
        Assert.Equal("The group would overlap a tunnel.", placer.Plan(group, 256, 250, 0).Blocked);
        Assert.Null(placer.Plan(group, 100, 100, 0).Blocked);
    }

    // ---- the exported picture ----

    [Theory]
    [InlineData(RoadType.Asphalt)]
    [InlineData(RoadType.Gravel)]
    public void The_map_picture_shows_the_faded_road_and_not_the_pieces(RoadType surface)
    {
        var (world, tunnels, library, _, _) = Built();
        tunnels[0].Surface = surface;
        var owners = TunnelOwners.Of(world, tunnels);
        uint[] Draw(bool pois, TunnelOwners? tunnels)
        {
            var image = new MapImage(world, BiomeTable.Vanilla, library, new(0, MapLayers.None, pois), tunnels);
            var all = new uint[Size * Size];
            for (int y = 0; y < Size; y++) image.ReadRow(y, all.AsSpan(y * Size, Size));
            return all;
        }
        var (plain, pieces, shown) = (Draw(false, owners), Draw(true, null), Draw(true, owners));
        int At(int x, int z) => (Size - 1 - z) * Size + x;

        // The road at x 252 to 261: its middle is halfway between the ground and the colour of the road.
        uint ground = plain[At(256, 250)], road = MapRenderer.RoadColour(surface);
        for (int shift = 0; shift < 24; shift += 8)
            Assert.InRange((int)(shown[At(256, 250)] >> shift & 0xFF), (int)((ground >> shift & 0xFF) + (road >> shift & 0xFF)) / 2 - 2, (int)((ground >> shift & 0xFF) + (road >> shift & 0xFF)) / 2 + 2);
        // Dashes along both edges.
        uint line = TunnelLook.Line;
        foreach (int edge in new[] { 252, 261 })
        {
            int dashes = Enumerable.Range(210, 80).Count(z => shown[At(edge, z)] == line || shown[At(edge - 1, z)] == line);
            Assert.InRange(dashes, 40, 60);
        }
        // Bars across the road and the walls.
        for (int x = 251; x <= 261; x++) Assert.Equal((line, line), (shown[At(x, 200)], shown[At(x, 299)]));
        // Inside the opening the bar's dark halo lies over the road, and doesn't replace it.
        double halo = 1 - (TunnelLook.BarHaloColour >> 24) / 255.0;
        for (int shift = 0; shift < 24; shift += 8)
        {
            double under = ((plain[At(256, 202)] >> shift & 0xFF) + (road >> shift & 0xFF)) / 2.0;
            Assert.InRange((shown[At(256, 202)] >> shift & 0xFF) - under * halo, -2.5, 2.5);
        }

        // Without a record the pieces keep their outline; with one, nothing is drawn away from the road.
        var piece = tunnels[0].Prefabs[0];
        int corner = At(world.WorldToGrid(piece.X), world.WorldToGrid(piece.Z));
        Assert.NotEqual(plain[corner], pieces[corner]);
        for (int z = 0; z < Size; z++)
            for (int x = 0; x < Size; x++)
                if (x is < 246 or > 266 || z is < 195 or > 304) Assert.Equal(plain[At(x, z)], shown[At(x, z)]);
        Assert.Equal(plain, Draw(false, owners));
    }

    [Fact]
    public void A_small_map_picture_still_shows_a_tunnel()
    {
        var world = TestWorlds.Flat(4096);
        var owners = TunnelOwners.Of(world, [Straight()]);
        var image = new MapImage(world, BiomeTable.Vanilla, PrefabLibrary.Empty, new(256, MapLayers.None, true), owners);
        var row = new uint[256];
        int marked = 0;
        for (int y = 0; y < 256; y++)
        {
            image.ReadRow(y, row);
            marked += row.Count(p => p == TunnelLook.Line);
        }
        Assert.True(marked >= 12);
    }

    // ---- text ----

    [Fact]
    public void The_label_and_the_facts_give_the_numbers()
    {
        var tunnel = Record([(100, 60, 40), (100, 200, 51.2)], 90, 216 - 40, 4.5f);
        tunnel.Surface = RoadType.Gravel;
        string half = 4.5.ToString();
        Assert.Equal($"Tunnel, 86 m long, {half} m wide", TunnelText.Label(tunnel));
        Assert.Equal($"86 m long · {half} m wide · 6 m high inside\ngravel · steepest slope 8%", ToolCardText.Plain(TunnelText.Facts(new(tunnel))));
        Assert.Equal("Tunnels can't be deleted yet.", TunnelText.CannotDelete);
    }
}
