using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Tests;

/// <summary>The preview of a paste or a Multi-select move lists exactly what the drop removes (#954).</summary>
public sealed class GroupDropPreviewTests
{
    private const int Level = 40;
    private static readonly PrefabInfo Shop = new("shop", "", new(40, 10, 40), 0, 0, 0, [], null);
    private static readonly PrefabInfo Hut = Shop with { Name = "hut", Size = new(10, 10, 10) };
    private static readonly PrefabInfo Part = Shop with { Name = "part", Size = new(2, 2, 2), Tags = ["part"] };
    private static readonly PrefabInfo Tile = Shop with { Name = "rwg_tile_test", Size = new(150, 15, 150), Tags = ["streettile"] };
    private static readonly PrefabInfo Bridge = Hut with { Name = "bridge_test" };
    private static readonly PrefabLibrary Library = PrefabLibrary.Of([Shop, Hut, Part, Tile, Bridge]);

    // The group has one shop, and an emptied area of the same size 60 m east of it.
    private const int EmptiedEast = 60;

    [Theory]
    [InlineData(true, 0)]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    [InlineData(false, 1)]
    public void A_group_replaces_loose_prefabs_on_its_emptied_area(bool paste, int turns)
    {
        var world = TestWorlds.Flat(1024);
        var shop = AddGroup(world, -400, -400);
        var group = Selection(world, paste, [shop], []);
        var emptied = EmptiedAt(group, 200, 200, turns);
        var hut = Add(world, Hut, emptied.X + 5, emptied.Z + 5);
        var rider = Add(world, Part, emptied.X + 7, emptied.Z + 7);
        var clear = Add(world, Hut, 400, 400);

        var preview = DropsAsShown(world, group, paste, group.DeltaTo(200, 200), turns);

        Assert.Null(preview.Problem);
        Assert.Equal(new[] { hut, rider }.ToHashSet(), preview.Replaced.Keys.ToHashSet());
        Assert.Contains(clear, world.Prefabs);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_group_replaces_the_whole_of_a_group_its_emptied_area_touches(bool paste)
    {
        var world = TestWorlds.Flat(1024);
        var shop = AddGroup(world, -400, -400);
        var group = Selection(world, paste, [shop], []);
        var emptied = EmptiedAt(group, 100, 100, 0);
        // Only the first shop of the other group is in the way.
        var other = Identity("Other");
        var near = Add(world, Shop, emptied.X + 30, emptied.Z, other);
        var far = Add(world, Shop, emptied.X + 130, emptied.Z, other);
        var rider = Add(world, Part, emptied.X + 140, emptied.Z + 10);

        var preview = DropsAsShown(world, group, paste, group.DeltaTo(100, 100));

        Assert.Null(preview.Problem);
        Assert.Equal(new[] { near, far, rider }.ToHashSet(), preview.Replaced.Keys.ToHashSet());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_mixed_selection_shows_what_its_group_and_its_loose_prefabs_replace(bool paste)
    {
        var world = TestWorlds.Flat(1024);
        var shop = AddGroup(world, -400, -400);
        var loose = Add(world, Shop, -400, -300);
        var tile = Add(world, Tile, -300, -200);
        var own = Add(world, Part, -390, -290);
        const int dx = 500, dz = 300;
        var underSite = Add(world, Hut, -400 + EmptiedEast + dx, -400 + dz);
        var underLoose = Add(world, Hut, -390 + dx, -290 + dz);
        var onHut = Add(world, Part, -388 + dx, -288 + dz);
        var underTile = Add(world, Tile, -290 + dx, -210 + dz);
        var onTile = Add(world, Hut, -150 + dx, -100 + dz); // Beside the landing tile, but on the one it replaces.
        var group = Selection(world, paste, [shop, loose, tile], []);

        var preview = DropsAsShown(world, group, paste, Move(group, loose, dx, dz));

        Assert.Null(preview.Problem);
        Assert.Equal(new[] { underSite, underLoose, onHut, underTile, onTile }.ToHashSet(), preview.Replaced.Keys.ToHashSet());
        Assert.DoesNotContain(own, preview.Replaced.Keys);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Snapping_moves_the_boxes_with_the_drop(bool paste)
    {
        var world = TestWorlds.Flat(1024);
        var loose = Add(world, Shop, -400, -400);
        Add(world, Tile, 0, 0);
        // Snapped to the tile's east side, the shop covers the first hut. Where the pointer is, it covers the second.
        var first = Add(world, Hut, 146, 60);
        var second = Add(world, Hut, 186, 60);
        var group = Selection(world, paste, [loose], []);
        var delta = Move(group, loose, 556, 450);

        Assert.Equal([second], group.Preview(delta.X, delta.Z, 0).Replaced.Keys);
        var preview = DropsAsShown(world, group, paste, delta, snap: 10);

        Assert.Equal([first], preview.Replaced.Keys);
        Assert.Contains(second, world.Prefabs);
    }

    [Fact]
    public void A_blocked_drop_shows_the_reason_and_replaces_nothing()
    {
        var world = TestWorlds.Flat(1024);
        var shop = AddGroup(world, -400, -400);
        var loose = Add(world, Shop, -400, -300);
        const int dx = 500;
        Add(world, Hut, -400 + EmptiedEast + dx, -400); // The group would replace it.
        var bridge = Add(world, Bridge, -365 + dx, -290);
        var group = Selection(world, paste: false, [shop, loose], []);

        Blocked("The selection would overlap a bridge.", dx, 0);
        Blocked("The selection would move a prefab outside the map.", 2000, 0);
        world.Prefabs.Remove(bridge);
        var tile = Add(world, Tile, -310 + dx, -400); // Its edge is on the emptied area.
        Blocked($"partly overlap {tile.Name}", dx, 0);
        world.Prefabs.Remove(tile);
        // A loose prefab can't take one piece out of a group.
        Add(world, Shop, -400 + dx, -300, Identity("Other"));
        Blocked("Other", dx, 0);

        void Blocked(string reason, int x, int z)
        {
            var preview = group.Preview(x, z, 0);
            Assert.Contains(reason, preview.Problem);
            Assert.Empty(preview.Replaced);
            string? problem = null;
            Assert.True(new EditRunner(new UndoStack()).Run(world, "Move", s => problem = group.Apply(x, z, 0, true, true, s)));
            Assert.Equal(preview.Problem, problem);
        }
    }

    [Fact]
    public void A_group_that_would_go_too_low_shows_the_reason_and_replaces_nothing()
    {
        var world = TestWorlds.Flat(1024);
        var shop = AddGroup(world, -400, -400, y: Level - 20);
        for (int z = 0; z < 1024; z++)
            for (int x = 512; x < 1024; x++) world.Height[x, z] = World.MetresToHeight(10);
        Add(world, Hut, 100, -400);
        var group = Selection(world, paste: false, [shop], []);

        var preview = group.Preview(500, 0, 0);

        Assert.Equal(PoiGroupPlacer.TooLow, preview.Problem);
        Assert.Empty(preview.Replaced);
    }

    [Fact]
    public void The_preview_follows_changes_to_the_world()
    {
        var world = TestWorlds.Flat(1024);
        var loose = Add(world, Shop, -400, -400);
        var hut = Add(world, Hut, 110, -390);
        var group = Selection(world, paste: false, [loose], []);

        Assert.Equal([hut], group.Preview(500, 0, 0).Replaced.Keys);
        Assert.Same(group.Preview(500, 0, 0), group.Preview(500, 0, 0));
        hut.Position = hut.Position with { X = 300 };
        Assert.Empty(group.Preview(500, 0, 0).Replaced);
        var added = Add(world, Hut, 115, -385);
        Assert.Equal([added], group.Preview(500, 0, 0).Replaced.Keys);
        world.Prefabs.Remove(added);
        Assert.Empty(group.Preview(500, 0, 0).Replaced);
    }

    [Fact]
    public void A_drop_where_the_selection_stands_shows_nothing()
    {
        var world = TestWorlds.Flat(1024);
        var tile = Add(world, Tile, 0, 0);
        var rider = Add(world, Hut, 20, 20);
        var group = Selection(world, paste: false, [tile], []);
        foreach (int turns in new[] { 0, 4 })
        {
            var preview = group.Preview(0, 0, turns);
            Assert.Null(preview.Problem);
            Assert.Empty(preview.Replaced);
        }
        Assert.Equal([tile, rider], world.Prefabs);
    }

    [Theory]
    [InlineData(1, 0, 0, "Pasted 1 item")]
    [InlineData(2, 0, 1, "Pasted 2 items. Replaced 1 prefab.")]
    [InlineData(2, 1, 0, "Pasted 2 items; skipped 1 prefab this world can't use")]
    [InlineData(1, 2, 3, "Pasted 1 item; skipped 2 prefabs this world can't use. Replaced 3 prefabs.")]
    public void The_paste_message_counts_what_was_replaced(int items, int skipped, int replaced, string expected)
    {
        var pasted = Enumerable.Range(0, items).Select(_ => new PrefabInstance { Name = Shop.Name }).ToArray();
        Assert.Equal(expected, new GroupPasteResult(null, pasted, []) { Replaced = replaced }.Describe(skipped));
    }

    [Theory]
    [InlineData(false, false, null)]
    [InlineData(false, true, "Moved selection. Replaced 1 prefab.")]
    [InlineData(true, false, "Moved selection. Replaced 0 prefabs.")]
    [InlineData(true, true, "Moved selection. Replaced 1 prefab.")]
    public void The_move_message_counts_what_loose_items_replaced(bool placedGroup, bool covers, string? expected)
    {
        var world = TestWorlds.Flat(1024);
        var shop = placedGroup ? AddGroup(world, -400, -400) : Add(world, Shop, -400, -400);
        if (covers) Add(world, Hut, 110, -390);
        var group = Selection(world, paste: false, [shop], []);
        Assert.True(new EditRunner(new UndoStack()).Run(world, "Move", s => Assert.Null(group.Apply(500, 0, 0, true, true, s))));
        Assert.Equal(expected, group.DescribeMove("selection"));
    }

    /// <summary>Checks that the preview writes nothing, and that the drop removes exactly what the preview lists.</summary>
    private static GroupDropPreview DropsAsShown(World world, PrefabGroup group, bool paste, (int X, int Z) delta,
        int turns = 0, int snap = 0)
    {
        var (dx, dz) = delta;
        (PrefabInstance, Int3, int, PlacedPoiGroup?)[] State() => [.. world.Prefabs.Select(p => (p, p.Position, p.Rotation, p.Group))];
        var before = State();
        var heights = world.Height.Data.ToArray();
        int version = world.Height.Version;
        var footprints = world.Prefabs.ToDictionary(p => p, p => PlacedGroupSites.Footprint(world, p, Library));

        var preview = group.Preview(dx, dz, turns, snap);

        Assert.Equal(before, State());
        Assert.Equal(version, world.Height.Version);
        Assert.True(heights.AsSpan().SequenceEqual(world.Height.Data));
        Assert.All(preview.Replaced, r => Assert.Equal(footprints[r.Key], r.Value));

        string? problem = null;
        int pasted = 0;
        var undo = new UndoStack();
        Assert.True(new EditRunner(undo).Run(world, "Drop", s =>
        {
            if (!paste) problem = group.Apply(dx, dz, turns, true, true, s, snap);
            else
            {
                var result = group.Paste(dx, dz, turns, true, s, snap);
                (problem, pasted) = (result.Problem, result.Replaced);
            }
        }));
        Assert.Equal(preview.Problem, problem);
        Assert.Equal(before.Select(p => p.Item1).Except(world.Prefabs).ToHashSet(), preview.Replaced.Keys.ToHashSet());
        Assert.Equal(preview.Replaced.Count, group.ReplacedCount);
        if (paste) Assert.Equal(preview.Replaced.Count, pasted);
        return preview;
    }

    private static PrefabGroup Selection(World world, bool paste, PrefabInstance[] prefabs, SpawnPoint[] spawns) => paste
        ? PrefabClipboard.Parse(PrefabClipboard.Capture(world, Library, prefabs, spawns, _ => false, out _).Serialize())!
            .PreparePaste(world, Library, _ => false, out _)
        : new PrefabGroup(world, Library, prefabs, spawns);

    /// <summary>The delta that puts the selection, or its copy, <paramref name="dx"/> and <paramref name="dz"/> from where it stands.</summary>
    private static (int X, int Z) Move(PrefabGroup group, PrefabInstance member, int dx, int dz)
    {
        var spot = group.Layout(0, 0, 0).Prefabs.First(t => t.Prefab.Name == member.Name && t.Prefab.Group is null).Spot;
        return (member.Position.X + dx - spot.X, member.Position.Z + dz - spot.Z);
    }

    /// <summary>The south-west corner of the emptied area after a drop, in world metres.</summary>
    private static (int X, int Z) EmptiedAt(PrefabGroup group, int x, int z, int turns)
    {
        var (dx, dz) = group.DeltaTo(x, z);
        var shop = Assert.Single(group.Layout(dx, dz, turns).Prefabs, t => t.Prefab.Group is not null).Spot;
        return turns == 0 ? (shop.X + EmptiedEast, shop.Z) : (shop.X, shop.Z + EmptiedEast);
    }

    private static PrefabInstance AddGroup(World world, int x, int z, int y = Level)
    {
        int gx = world.WorldToGrid(x) + EmptiedEast, gz = world.WorldToGrid(z);
        return Add(world, Shop, x, z, Identity("Test") with { EmptiedAreas = [new(gx, gz, gx + 40, gz + 40)] }, y);
    }

    private static PlacedPoiGroup Identity(string name) => new(Guid.NewGuid(), name, Level, [], PlacedGroupSites.Facts([Shop]));

    private static PrefabInstance Add(World world, PrefabInfo info, int x, int z, PlacedPoiGroup? group = null, int y = Level)
    {
        var prefab = new PrefabInstance { Name = info.Name, Position = new Int3(x, y, z), Group = group };
        world.Prefabs.Add(prefab);
        return prefab;
    }
}
