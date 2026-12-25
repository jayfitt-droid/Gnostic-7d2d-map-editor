using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Tests;

/// <summary>Mountain range and Erode keep the full site of a placed group level, also between its parts (#837).</summary>
public sealed class GroupSiteProtectionTests
{
    private const int Size = 512, Level = 40;
    private static readonly PrefabInfo Shop = new("shop", "", new(40, 10, 60), 0, 0, 0, [], null);
    private static readonly PrefabLibrary Library = PrefabLibrary.Of([Shop]);
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    /// <summary>Two shops 48 m apart on sloping ground, with their site levelled.</summary>
    private static World WithGroup()
    {
        var world = TestWorlds.Blank(Size);
        for (int z = 0; z < Size; z++)
            for (int x = 0; x < Size; x++)
                world.Height[x, z] = TerrainBrush.ToRaw(Level + 25 * MathF.Sin(x / 14f) + 10 * MathF.Sin(z / 11f));
        var group = new PoiGroup(new PoiGroupFile("rwg_group_test.xml", "Test",
            [new(Shop.Name, new(0, Level, 0), 0), new(Shop.Name, new(88, Level, 0), 0)]), Library);
        Edit(world, new(), s => new PoiGroupPlacer(world, Library).Place(group, 256, 256, 0, s));
        return world;
    }

    private static void Edit(World world, UndoStack undo, Action<EditSession> change) =>
        Assert.True(new EditRunner(undo).Run(world, "Edit", change));

    private static MountainRange.HeightPatch Range(World world, int height = 200)
    {
        (int X, int Z)[] trace = [(8, 8), (Size - 9, 8), (Size - 9, Size - 9), (8, Size - 9)];
        var delta = Assert.IsType<MountainRange.Delta>(
            MountainRange.Plan(Size, trace, new(Height: height, SlopeWidth: 100), Cancel));
        // The tool passes copies of the prefabs.
        return MountainRange.Prepare(world, Library, delta, prefabs: [.. world.Prefabs.Select(p => p.Clone())], cancel: Cancel);
    }

    private static GridRect[] SiteOf(World world) => [.. PlacedGroupSites.Read(world, Library).Areas];

    private static void AssertKept(Grid<ushort> before, Grid<ushort> after, IEnumerable<GridRect> areas)
    {
        foreach (var area in areas)
            for (int z = area.Z0; z < area.Z1; z++)
                Assert.True(before.Row(z)[area.X0..area.X1].SequenceEqual(after.Row(z)[area.X0..area.X1]), $"The site changed in row {z}.");
    }

    /// <summary>The largest height step between neighbouring cells from the site outwards, in metres.</summary>
    private static float SteepestChange(Grid<ushort> before, Grid<ushort> after, GridRect rect)
    {
        float most = 0;
        for (int z = rect.Z0; z < rect.Z1 - 1; z++)
            for (int x = rect.X0; x < rect.X1 - 1; x++)
                most = Math.Max(most, Math.Max(Math.Abs(Change(x + 1, z) - Change(x, z)), Math.Abs(Change(x, z + 1) - Change(x, z))));
        return most / 257;

        int Change(int x, int z) => after[x, z] - before[x, z];
    }

    [Theory]
    [InlineData(200)]
    [InlineData(-30)]
    public void Mountain_range_keeps_the_ground_between_the_parts_of_a_group_level(int height)
    {
        var world = WithGroup();
        var before = world.Height.Clone();
        var site = SiteOf(world);
        Assert.Contains(site, area => area.Contains(256, 256));
        var undo = new UndoStack();
        var patch = Range(world, height);
        Edit(world, undo, s => patch.Apply(world, s));

        AssertKept(before, world.Height, site);
        Assert.InRange((world.Height[256, 400] - before[256, 400]) * Math.Sign(height), 10 * 257, 200 * 257);
        // No step at the edge of the site: the range starts gently all round it.
        Assert.InRange(SteepestChange(before, world.Height, new(172, 206, 340, 306)), 0.05f, 1);
        Assert.NotNull(undo.Undo());
        Assert.Equal(before.Data, world.Height.Data);
    }

    [Fact]
    public void Mountain_range_raises_the_ground_between_the_same_prefabs_without_a_group()
    {
        var world = WithGroup();
        var group = world.Prefabs[0].Group!;
        Edit(world, new(), s => PlacedGroupSites.Ungroup(world, Library, group, s, null, null));
        Assert.All(world.Prefabs, p => Assert.Null(p.Group));
        Assert.InRange(Range(world).ReadHeight(world.Height, 256, 256) - world.Height[256, 256], 257, 20 * 257);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Erosion_keeps_every_cell_of_the_site(bool brush)
    {
        var world = WithGroup();
        var site = SiteOf(world);
        // A steep mound between the parts, so that unprotected ground there must move.
        for (int z = 240; z < 272; z++)
            for (int x = 240; x < 272; x++)
                world.Height[x, z] += (ushort)(2 * 257 * Math.Min(Math.Min(x - 239, 272 - x), Math.Min(z - 239, 272 - z)));
        var before = world.Height.Clone();

        var undo = new UndoStack();
        Edit(world, undo, session =>
        {
            if (!brush)
            {
                Erosion.Run(world, Library, new(1), session, cancel: Cancel);
                return;
            }
            var stroke = new Erosion.Stroke(world, Library);
            for (int x = 200; x <= 312; x += 16) stroke.Dab(x, 270, new(60), new(1), session);
        });

        AssertKept(before, world.Height, site);
        Assert.False(before.Row(300)[180..330].SequenceEqual(world.Height.Row(300)[180..330]));
        Assert.NotNull(undo.Undo());
        Assert.Equal(before.Data, world.Height.Data);

        var group = world.Prefabs[0].Group!;
        Edit(world, new(), s => PlacedGroupSites.Ungroup(world, Library, group, s, null, null));
        Edit(world, new(), s => Erosion.Run(world, Library, new(1), s, cancel: Cancel));
        Assert.NotEqual(before[256, 256], world.Height[256, 256]);
    }

    [Fact]
    public void Emptied_areas_of_a_group_stay_level()
    {
        var world = TestWorlds.Flat(Size);
        var emptied = new GridRect(300, 230, 340, 290);
        var group = new PlacedPoiGroup(Guid.NewGuid(), "Test", Level, [], PlacedGroupSites.Facts([Shop])) { EmptiedAreas = [emptied] };
        world.Prefabs.Add(new() { Name = Shop.Name, Position = new(world.GridToWorld(172), Level, world.GridToWorld(230)), Group = group });
        var patch = Range(world);
        Edit(world, new(), s => patch.Apply(world, s));
        for (int z = emptied.Z0; z < emptied.Z1; z++)
            for (int x = emptied.X0; x < emptied.X1; x++) Assert.Equal(Level * 257, world.Height[x, z]);

        // Steep ground in the emptied area: only the protection can keep it.
        for (int z = emptied.Z0; z < emptied.Z1; z++)
            for (int x = emptied.X0; x < emptied.X1; x++) world.Height[x, z] += (ushort)((x - emptied.X0) * 2 * 257);
        var before = world.Height.Clone();
        Edit(world, new(), s => Erosion.Run(world, Library, new(1), s, cancel: Cancel));
        AssertKept(before, world.Height, [emptied]);
    }

    [Fact]
    public void Footprints_near_an_area_hold_the_site_cells_there_and_nothing_else()
    {
        var world = WithGroup();
        var footprints = new ErosionFootprints(world, Library, world.Prefabs, null, Cancel);
        var area = new GridRect(250, 240, 262, 250);
        Assert.All(footprints.In(area), r => Assert.True(GroupGroundEdit.Overlaps(r, area)));
        var site = PlacedGroupSites.Read(world, Library);
        foreach (var part in new[] { area, new GridRect(180, 220, 340, 300) })
        {
            var rects = footprints.In(part).ToArray();
            for (int z = part.Z0; z < part.Z1; z++)
                for (int x = part.X0; x < part.X1; x++)
                    Assert.Equal(site.Contains(x, z), rects.Any(r => r.Contains(x, z)));
        }
        Assert.Empty(footprints.In(new(400, 400, 500, 500)));
        Assert.Empty(new ErosionFootprints(world, Library, world.Prefabs, null, Cancel, groupSites: false).In(area));
    }
}
