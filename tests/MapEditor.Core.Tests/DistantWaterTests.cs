using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;
using MapEditor.Core.Validate;

namespace MapEditor.Core.Tests;

public sealed class DistantWaterTests
{
    private const int Ground = 40;
    private const int Level = 38;
    private const int ChannelX = 502;
    private const int HollowX = 505;
    private const int HollowZ = 505;

    private static readonly PrefabInfo Trader = new("trader_test", "POIs", new Int3(20, 10, 20), -1, 0, 1, [], null);
    private static readonly PrefabInfo Post = new("post", "POIs", new Int3(1, 2, 1), -1, 0, 1, [], null);
    private static readonly PrefabInfo Shed = new("shed", "POIs", new Int3(3, 4, 2), -1, 0, 1, [], null);
    private static readonly PrefabLibrary Library = PrefabLibrary.Of([Trader, Post, Shed]);

    private static World WorldWithTraderAndSpawn(int size = 1024)
    {
        var world = TestWorlds.Flat(size, Ground, water: true, roads: true);
        world.Prefabs.Add(new PrefabInstance { Name = Trader.Name, Position = new Int3(world.GridToWorld(900), Ground, world.GridToWorld(900)) });
        world.Spawns.Add(new SpawnPoint { X = world.GridToWorld(880), Y = Ground + 1, Z = world.GridToWorld(880) });
        return world;
    }

    private static void SetGround(World world, int x, int z, float height) => world.Height[x, z] = TerrainBrush.ToRaw(height);

    private static void SetWater(World world, int x, int z, byte level = Level)
    {
        SetGround(world, x, z, level - 3);
        world.Water![x, z] = level;
    }

    private static World ChannelAndHollow(int hollowX = HollowX)
    {
        var world = WorldWithTraderAndSpawn();
        for (int z = 500; z <= 511; z++) SetWater(world, ChannelX, z);
        // Leave two metres of the original 40 m ground between the channel and the hollow.
        for (int z = HollowZ; z <= HollowZ + 4; z++)
            for (int x = hollowX; x <= hollowX + 4; x++)
                SetGround(world, x, z, 36.25f);
        SetGround(world, hollowX, HollowZ, 36);
        return world;
    }

    [Fact]
    public void The_fix_explains_when_the_hollow_belongs_to_a_group()
    {
        var world = ChannelAndHollow();
        var post = Post with { Size = new(3, 2, 6) };
        var library = PrefabLibrary.Of([post, Trader]);
        var definition = new PoiGroup(new PoiGroupFile("rwg_group_test.xml", "Group",
            [new(post.Name, new(0, 37, 0), 0), new(post.Name, new(9, 37, 0), 0)]), library);
        var edits = new EditRunner(new UndoStack());
        Assert.True(edits.Run(world, "Place", s => new PoiGroupPlacer(world, library).Place(definition, 505, 506, 0, s)));
        // A later paint edit adds water back in this chunk. The dry gap is inside the closed site, between the pieces.
        SetWater(world, 498, 506, 48);
        Assert.True(PlacedGroupSites.Read(world, library).Contains(505, 506));
        var edit = new EditSession("Fix", world);
        Assert.Contains("placed POI group", DistantWater.Raise(world, library, 505, 506, edit));
        Assert.False(edit.HasChanges);
    }

    private static bool DistantWaterIssue(ValidationIssue issue) => issue.Fix?.Kind == FixKind.RaiseGround;

    [Fact]
    public void The_hollow_behind_the_ridge_is_listed_even_without_a_prefab_library()
    {
        var world = ChannelAndHollow();
        world.Prefabs.Clear();
        var issue = Assert.Single(WorldValidator.Validate(world, PrefabLibrary.Empty), DistantWaterIssue);
        Assert.Equal(IssueSeverity.Warning, issue.Severity);
        Assert.Equal((HollowX, HollowZ), (issue.X, issue.Z));
        Assert.Equal(("(-7, -7)", "2.8 m", "Depth"), (issue.Subject, issue.Value, issue.ValueName));
        Assert.Equal(new IssueFix(FixKind.RaiseGround, At: (HollowX, HollowZ)), issue.Fix);
        Assert.Equal("Raise ground", issue.Fix!.Label);
    }

    [Fact]
    public void Validate_reports_the_skipped_check_with_prefabs_and_an_empty_library()
    {
        var world = ChannelAndHollow();

        var issues = WorldValidator.Validate(world, PrefabLibrary.Empty);

        Assert.DoesNotContain(issues, DistantWaterIssue);
        Assert.Contains(issues, i => i.Severity == IssueSeverity.Info && i.Message ==
            "The game folder is not set, so prefabs, road steps and dry ground under distant water were not checked.");
    }

    [Fact]
    public void The_same_hollow_in_the_next_chunk_is_not_listed()
    {
        var world = ChannelAndHollow(HollowX + DistantWater.ChunkSize);
        Assert.DoesNotContain(WorldValidator.Validate(world, Library), DistantWaterIssue);
    }

    [Fact]
    public void A_gentle_beach_at_and_above_water_level_is_not_listed()
    {
        var world = WorldWithTraderAndSpawn();
        for (int z = 496; z <= 511; z++)
        {
            for (int x = 496; x <= 503; x++) SetWater(world, x, z);
            for (int x = 504; x <= 511; x++) SetGround(world, x, z, Level + (x - 504) / 10f);
        }
        Assert.DoesNotContain(WorldValidator.Validate(world, Library), DistantWaterIssue);
    }

    [Fact]
    public void A_low_strip_within_two_metres_of_the_water_is_not_listed()
    {
        var world = WorldWithTraderAndSpawn();
        for (int z = 496; z <= 511; z++)
        {
            SetWater(world, ChannelX, z);
            SetGround(world, ChannelX + 1, z, 37);
            SetGround(world, ChannelX + 2, z, 37);
        }
        Assert.DoesNotContain(WorldValidator.Validate(world, Library), DistantWaterIssue);
    }

    [Fact]
    public void The_shore_limit_uses_distance_in_metres()
    {
        var world = WorldWithTraderAndSpawn();
        SetWater(world, 502, 502);
        SetGround(world, 504, 503, 36); // More than two metres away on the diagonal.

        Assert.Single(DistantWater.Find(world, Library));
    }

    [Fact]
    public void Raise_ground_blends_into_dry_ground_and_rolls_back_in_one_edit()
    {
        var world = ChannelAndHollow();
        // These protected cells are close enough to the hollow for the blend to reach them.
        SetGround(world, HollowX, HollowZ - 1, 38.5f);
        SetGround(world, HollowX + 1, HollowZ - 1, 38.5f);
        world.Roads![HollowX + 1, HollowZ - 1] = (byte)RoadType.Asphalt;
        world.Prefabs.Add(new PrefabInstance
        {
            Name = Post.Name, Position = new Int3(world.GridToWorld(HollowX), Level, world.GridToWorld(HollowZ - 1)),
        });
        // The dry ground in the next chunk is below the target and reaches beyond the blend distance.
        for (int x = 512; x < 525; x++) SetGround(world, x, HollowZ, 36);
        var before = (ushort[])world.Height.Data.Clone();
        var fix = Assert.Single(WorldValidator.Validate(world, Library), DistantWaterIssue).Fix!;
        var session = new EditSession(fix.Label, world);

        Assert.NotNull(IssueFixer.Apply(world, Library, fix, session));

        Assert.True(World.HeightToMetres(world.Height[HollowX, HollowZ]) > Level + DistantWater.SurfaceAbove);
        Assert.Equal(before[(HollowZ - 1) * world.Size + HollowX], world.Height[HollowX, HollowZ - 1]);
        Assert.Equal(before[(HollowZ - 1) * world.Size + HollowX + 1], world.Height[HollowX + 1, HollowZ - 1]);
        Assert.Equal(before[HollowZ * world.Size + ChannelX], world.Height[ChannelX, HollowZ]);
        Assert.InRange(World.HeightToMetres(world.Height[512, HollowZ]), 38.50, 38.51); // Three metres from the hollow's edge.
        Assert.Equal(before[HollowZ * world.Size + 521], world.Height[521, HollowZ]); // Exactly 12 m from the hollow.
        for (int i = 0; i < before.Length; i++) Assert.True(world.Height.Data[i] >= before[i]);
        Assert.DoesNotContain(WorldValidator.Validate(world, Library), DistantWaterIssue);

        Assert.True(session.HasChanges);
        session.Rollback();
        Assert.Equal(before, world.Height.Data);
    }

    [Fact]
    public void A_fix_for_a_cell_that_is_no_longer_low_returns_null()
    {
        var world = ChannelAndHollow();
        var fix = Assert.Single(WorldValidator.Validate(world, Library), DistantWaterIssue).Fix!;
        SetGround(world, HollowX, HollowZ, Ground);
        var session = new EditSession(fix.Label, world);

        Assert.Null(IssueFixer.Apply(world, Library, fix, session));
        Assert.False(session.HasChanges);
    }

    [Fact]
    public void Low_road_and_prefab_cells_keep_their_height_without_leaving_a_warning()
    {
        var world = ChannelAndHollow();
        int roadZ = HollowZ + 4;
        int prefabX = HollowX + 2;
        int prefabZ = HollowZ + 2;
        for (int x = HollowX; x <= HollowX + 4; x++)
        {
            SetGround(world, x, roadZ, 36);
            world.Roads![x, roadZ] = (byte)RoadType.Gravel;
        }
        SetGround(world, prefabX, prefabZ, 36);
        world.Prefabs.Add(new PrefabInstance
        {
            Name = Post.Name, Position = new Int3(world.GridToWorld(prefabX), 36, world.GridToWorld(prefabZ)),
        });

        var fix = Assert.Single(WorldValidator.Validate(world, Library), DistantWaterIssue).Fix!;
        Assert.NotNull(IssueFixer.Apply(world, Library, fix, new EditSession(fix.Label, world)));

        for (int x = HollowX; x <= HollowX + 4; x++)
            Assert.Equal(TerrainBrush.ToRaw(36), world.Height[x, roadZ]);
        Assert.Equal(TerrainBrush.ToRaw(36), world.Height[prefabX, prefabZ]);
        Assert.DoesNotContain(WorldValidator.Validate(world, Library), DistantWaterIssue);
    }

    [Fact]
    public void Every_cell_of_a_larger_prefab_in_the_hollow_keeps_its_height()
    {
        var world = ChannelAndHollow();
        // A 3 x 2 m shed on the hollow's far corner, standing on cells (HollowX + 2..4, HollowZ + 3..4).
        world.Prefabs.Add(new PrefabInstance
        {
            Name = Shed.Name, Position = new Int3(world.GridToWorld(HollowX + 2), 36, world.GridToWorld(HollowZ + 3)),
        });
        var before = new Dictionary<(int, int), ushort>();
        for (int z = HollowZ + 3; z <= HollowZ + 4; z++)
            for (int x = HollowX + 2; x <= HollowX + 4; x++)
                before[(x, z)] = world.Height[x, z];

        var fix = Assert.Single(WorldValidator.Validate(world, Library), DistantWaterIssue).Fix!;
        Assert.NotNull(IssueFixer.Apply(world, Library, fix, new EditSession(fix.Label, world)));

        foreach (var ((x, z), height) in before) Assert.Equal(height, world.Height[x, z]);
        Assert.True(World.HeightToMetres(world.Height[HollowX, HollowZ]) > Level + DistantWater.SurfaceAbove);
        Assert.DoesNotContain(WorldValidator.Validate(world, Library), DistantWaterIssue);
    }

    [Fact]
    public void Raising_a_hollow_joined_to_a_beach_leaves_the_beach_beyond_the_blend_unchanged()
    {
        var world = WorldWithTraderAndSpawn();
        for (int z = 480; z < 544; z++)
        {
            for (int x = 496; x <= 502; x++) SetWater(world, x, z);
            for (int x = 503; x <= 510; x++) SetGround(world, x, z, Level + (x - 503) / 10f);
        }
        SetGround(world, HollowX, HollowZ, 36);
        var beach = world.Height[HollowX, 530];

        var fix = Assert.Single(WorldValidator.Validate(world, Library), DistantWaterIssue).Fix!;
        Assert.NotNull(IssueFixer.Apply(world, Library, fix, new EditSession(fix.Label, world)));

        Assert.True(World.HeightToMetres(world.Height[HollowX, HollowZ]) > Level + DistantWater.SurfaceAbove);
        Assert.True(world.Height[HollowX + 1, HollowZ] > TerrainBrush.ToRaw(Level + 0.3f));
        Assert.Equal(beach, world.Height[HollowX, 530]);
    }

    [Fact]
    public void River_paint_does_not_protect_dry_ground_from_the_fix()
    {
        var world = ChannelAndHollow();
        world.Roads![HollowX, HollowZ] = (byte)RoadType.Water;

        var fix = Assert.Single(WorldValidator.Validate(world, Library), DistantWaterIssue).Fix!;
        Assert.NotNull(IssueFixer.Apply(world, Library, fix, new EditSession(fix.Label, world)));

        Assert.True(World.HeightToMetres(world.Height[HollowX, HollowZ]) > Level + DistantWater.SurfaceAbove);
        Assert.Equal((byte)RoadType.Water, world.Roads[HollowX, HollowZ]);
        Assert.DoesNotContain(WorldValidator.Validate(world, Library), DistantWaterIssue);
    }

    [Fact]
    public void Chunk_borders_follow_world_coordinates_on_a_non_aligned_grid()
    {
        var world = WorldWithTraderAndSpawn(1040); // Grid zero is world -520, halfway through a chunk.
        int At(int coord) => world.WorldToGrid(coord);
        SetWater(world, At(-10), At(-10));
        SetGround(world, At(-5), At(-5), 36);
        SetGround(world, At(0), At(-5), 35);
        SetGround(world, At(-5), At(0), 35);

        var spot = Assert.Single(DistantWater.Find(world, Library));
        Assert.Equal((At(-5), At(-5)), (spot.X, spot.Z));
    }

    [Fact]
    public void Diagonal_low_cells_across_chunks_share_an_issue_and_rise_to_their_own_surfaces()
    {
        var world = WorldWithTraderAndSpawn();
        SetWater(world, 502, 502);
        SetWater(world, 518, 518, 39);
        SetWater(world, 519, 519, 41);
        SetGround(world, 511, 511, 34);
        SetGround(world, 512, 512, 36);
        // A higher paint value on dry ground cannot set the surface.
        world.Water![520, 520] = 42;
        SetGround(world, 520, 520, 43);

        var spot = Assert.Single(DistantWater.Find(world, Library));
        Assert.Equal((512, 512), (spot.X, spot.Z));
        Assert.Equal(5.77f, spot.Depth, 2);
        Assert.NotNull(DistantWater.Raise(world, Library, spot.X, spot.Z, new EditSession("Fix", world)));
        Assert.Equal(38.97, World.HeightToMetres(world.Height[511, 511]), 2);
        Assert.Equal(41.97, World.HeightToMetres(world.Height[512, 512]), 2);
    }

    [Fact]
    public void Fixed_issues_match_the_same_cell_only()
    {
        var fix = new IssueFix(FixKind.RaiseGround, At: (HollowX, HollowZ));
        var issue = new ValidationIssue(IssueSeverity.Warning, "Dry ground", HollowX, HollowZ, Fix: fix);
        var fixedIssue = new FixedIssue(issue, "Raised the ground", issue.X, issue.Z);

        Assert.True(fixedIssue.SameFixAs(fix with { At = (HollowX, HollowZ) }));
        Assert.False(fixedIssue.SameFixAs(fix with { At = (HollowX, HollowZ + 1) }));
    }

    [Fact]
    public void Validate_lists_the_deepest_areas_first_and_caps_the_warnings()
    {
        var world = WorldWithTraderAndSpawn();
        for (int i = 0; i <= WorldValidator.MaxIssues; i++)
        {
            int x = i % 64 * DistantWater.ChunkSize, z = i / 64 * DistantWater.ChunkSize;
            SetWater(world, x, z);
            SetGround(world, x + 4, z + 4, i == WorldValidator.MaxIssues ? 35 : 36);
        }

        var issues = WorldValidator.Validate(world, Library);
        var warnings = issues.Where(DistantWaterIssue).ToList();
        Assert.Equal(WorldValidator.MaxIssues, warnings.Count);
        Assert.Equal((836, 116), (warnings[0].X, warnings[0].Z));
        Assert.Contains(issues, i => i.Severity == IssueSeverity.Info && i.Message.Contains("and 1 more distant water issues"));
    }
}
