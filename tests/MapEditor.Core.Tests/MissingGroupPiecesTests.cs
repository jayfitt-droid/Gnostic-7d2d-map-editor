using System.IO.Compression;
using System.Text.Json.Nodes;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
using MapEditor.Core.IO;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;
using MapEditor.Core.Validate;

namespace MapEditor.Core.Tests;

/// <summary>Removing and replacing the pieces of a placed group that the game folder lacks (#859).</summary>
public sealed class MissingGroupPiecesTests
{
    private static readonly PrefabInfo Shop = new("shop", "", new(40, 10, 60), 0, 0, 1, [], null);
    private static readonly PrefabInfo Lost = Shop with { Name = "lost", Size = new(50, 12, 30) };
    private static readonly PrefabInfo Small = Shop with { Name = "small", Size = new(20, 12, 20) };
    private static readonly PrefabInfo Part = Shop with { Name = "part", Size = new(2, 2, 2), Tags = ["part"] };
    private static readonly PrefabInfo Tile = Shop with { Name = "rwg_tile_lost", Size = new(150, 15, 150) };
    private static readonly PrefabLibrary Full = PrefabLibrary.Of([Shop, Lost, Small, Part, Tile]);
    private static readonly PrefabLibrary Lacking = PrefabLibrary.Of([Shop, Small, Part]);

    private readonly UndoStack _undo = new();

    private void Edit(World world, Action<EditSession> change) => Assert.True(new EditRunner(_undo).Run(world, "Edit", change));

    /// <summary>A world on a slope with a shop and two lost pieces, the second far from the shop.</summary>
    private World Placed(params PoiGroupPiece[] pieces)
    {
        var world = TestWorlds.Flat(512);
        for (int z = 0; z < world.Size; z++)
            for (int x = 0; x < world.Size; x++) world.Height[x, z] = (ushort)(40 * 257 + x * 21 + z * 5);
        if (pieces.Length == 0)
            pieces = [new(Lost.Name, new(0, 41, 0), 0), new(Shop.Name, new(60, 41, 0), 0), new(Lost.Name, new(110, 41, 70), 1)];
        var group = new PoiGroup(new PoiGroupFile("rwg_group_mall.xml", "Mod", pieces), Full);
        Edit(world, s => new PoiGroupPlacer(world, Full).Place(group, 250, 250, 0, s));
        return world;
    }

    private static PlacedPoiGroup GroupOf(World world) => world.Prefabs.First(p => p.Group is not null).Group!;

    // The group again without the cached site, as after a load.
    private static GridRect[] FreshSite(World world, PrefabLibrary? library)
    {
        var copy = GroupOf(world) with { };
        var members = world.Prefabs.Where(p => p.Group == GroupOf(world)).Select(p => p.Clone()).ToList();
        foreach (var member in members) member.Group = copy;
        var other = new World { Name = "Copy", Size = world.Size, Height = world.Height };
        other.Prefabs.AddRange(members);
        return [.. PlacedGroupSites.Read(other, library).Areas];
    }

    private static GridRect[] SiteOf(World world) => [.. PlacedGroupSites.Read(world, Lacking).Areas];

    private int Remove(World world)
    {
        int count = 0;
        Edit(world, s => count = MissingGroupPieces.Remove(world, Lacking, GroupOf(world), [], s)?.Count ?? 0);
        return count;
    }

    private int Replace(World world, PrefabInfo with)
    {
        var group = GroupOf(world);
        var missing = MissingGroupPieces.Find(group, world.Prefabs.Where(p => p.Group == group), Lacking, Lacking, []);
        int count = 0;
        Edit(world, s => count = MissingGroupPieces.Replace(world, Lacking, group,
            [.. missing.Select(m => m with { Replacement = with })], [], s)?.Count ?? 0);
        return count;
    }

    private static (string, Int3, int, PlacedPoiGroup?)[] State(World world) =>
        [.. world.Prefabs.Select(p => (p.Name, p.Position, p.Rotation, p.Group))];

    private static PrefabInstance Loose(string name, int gridX, int gridZ) =>
        new() { Name = name, Position = new(gridX - 256, 41, gridZ - 256) };

    [Fact]
    public void Remove_deletes_only_this_groups_missing_pieces_and_keeps_its_site_in_one_undo_step()
    {
        var world = Placed();
        var at = world.Prefabs[0].Position;
        world.Prefabs.Insert(1, new PrefabInstance { Name = Part.Name, Position = at with { X = at.X + 5 } });
        world.Prefabs.Add(new PrefabInstance { Name = Part.Name, Position = world.Prefabs[2].Position });
        world.Prefabs.Add(Loose(Lost.Name, 10, 10));
        var otherGroup = new PlacedPoiGroup(Guid.NewGuid(), "Other", 41, []);
        world.Prefabs.Add(new PrefabInstance { Name = Lost.Name, Position = new(-250, 41, 150), Group = otherGroup });
        var site = FreshSite(world, Full);
        var before = State(world);
        var heights = world.Height.Data.ToArray();

        Assert.Equal(2, Remove(world));

        Assert.Equal([Shop.Name, Part.Name, Lost.Name, Lost.Name], world.Prefabs.Select(p => p.Name));
        Assert.Same(otherGroup, world.Prefabs[^1].Group);
        Assert.Equal(heights, world.Height.Data);
        world.Prefabs.RemoveAt(world.Prefabs.Count - 1);
        Assert.Equal(site, SiteOf(world));
        Assert.Equal(site, FreshSite(world, Lacking));
        Assert.Equal(site, FreshSite(world, null));
        world.Prefabs.Add(new PrefabInstance { Name = Lost.Name, Position = new(-250, 41, 150), Group = otherGroup });
        var after = State(world);

        Assert.NotNull(_undo.Undo());
        Assert.Equal(before, State(world));
        Assert.NotNull(_undo.Redo());
        Assert.Equal(after, State(world));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void A_group_with_emptied_areas_turns_and_moves_as_the_whole_group_does(int turns)
    {
        var whole = Placed();
        var emptied = Placed();
        Remove(emptied);

        foreach (var (world, library) in new[] { (whole, Full), (emptied, Lacking) })
        {
            Edit(world, s => Assert.Null(new PrefabGroup(world, library, [world.Prefabs.First(p => p.Group is not null)], [])
                .Apply(15, -9, turns, false, true, s)));
        }

        Assert.Equal(whole.Height.Data, emptied.Height.Data);
        Assert.Equal(PlacedGroupSites.Read(whole, Full).Areas.ToArray(), SiteOf(emptied));
        Assert.Equal(SiteOf(emptied), FreshSite(emptied, Lacking));
        var shop = whole.Prefabs.Single(p => p.Name == Shop.Name);
        Assert.Equal((shop.Position, shop.Rotation), (emptied.Prefabs[0].Position, emptied.Prefabs[0].Rotation));
    }

    [Fact]
    public void Deleting_or_raising_the_group_after_a_removal_treats_the_whole_site()
    {
        var world = Placed();
        var group = GroupOf(world);
        var site = SiteOf(world);
        Remove(world);
        foreach (var member in world.Prefabs) member.Group = member.Group! with { }; // As after a load.

        Edit(world, s => new PrefabGroup(world, Lacking, [world.Prefabs[0]], []).NudgeHeight(3, s));
        Assert.Equal(site, FreshSite(world, Lacking));
        Assert.All(site, r => Assert.Equal((group.Ground + 3) * 257, world.Height[r.X0, r.Z0]));

        Edit(world, s => Assert.Null(new PrefabGroup(world, Lacking, [world.Prefabs[0]], []).Delete(s)));
        Assert.Empty(world.Prefabs);
        for (int z = 0; z < world.Size; z++)
            for (int x = 0; x < world.Size; x++) Assert.Equal(40 * 257 + x * 21 + z * 5, world.Height[x, z]);
    }

    [Fact]
    public void Replacing_with_a_smaller_prefab_keeps_the_site_and_one_undo_restores_the_group()
    {
        var world = Placed();
        world.Prefabs.Add(Loose(Lost.Name, 10, 10));
        var site = FreshSite(world, Full);
        var before = State(world);

        Assert.Equal(2, Replace(world, Small));

        Assert.Equal([Small.Name, Shop.Name, Small.Name, Lost.Name], world.Prefabs.Select(p => p.Name));
        Assert.Equal(before[0].Item2 with { X = before[0].Item2.X + 15, Z = before[0].Item2.Z + 5 }, world.Prefabs[0].Position);
        Assert.Equal(site, SiteOf(world));
        Assert.Equal(site, FreshSite(world, Lacking));
        Assert.Equal([Shop.Name, Small.Name], GroupOf(world).Facts!.Keys.Order());
        Assert.NotNull(_undo.Undo());
        Assert.Equal(before, State(world));
    }

    [Fact]
    public void The_replacement_before_an_export_keeps_the_site_too()
    {
        var world = Placed();
        var site = FreshSite(world, Full);
        var stored = PoiCompatibility.Capture(world, Full, []);
        var library = PrefabLibrary.Of([Shop, Small]);

        var missing = PoiCompatibility.FindMissing(world, library, stored);
        Assert.Equal(Small, Assert.Single(missing).Replacement);
        Assert.True(PoiCompatibility.Replace(world, library, new EditRunner(_undo), missing));

        Assert.DoesNotContain(world.Prefabs, p => p.Name == Lost.Name);
        Assert.Equal(site, FreshSite(world, library));
    }

    [Fact]
    public void A_removed_street_tile_takes_its_own_parts_but_not_the_POIs_on_it()
    {
        var world = Placed(new PoiGroupPiece(Tile.Name, new(0, 41, 0), 0), new PoiGroupPiece(Shop.Name, new(160, 41, 0), 0));
        var tile = PlacedGroupSites.Footprint(world, world.Prefabs[0], Full);
        world.Prefabs.Add(Loose(Small.Name, tile.X0 + 20, tile.Z0 + 20));
        world.Prefabs.Add(Loose(Part.Name, tile.X0 + 25, tile.Z0 + 25)); // Belongs to the loose POI.
        world.Prefabs.Add(Loose(Part.Name, tile.X0 + 100, tile.Z0 + 100)); // Belongs to the tile.

        Assert.Equal(1, Remove(world));

        Assert.Equal([Shop.Name, Small.Name, Part.Name], world.Prefabs.Select(p => p.Name));
        Assert.Equal(tile.X0 + 25 - 256, world.Prefabs[2].Position.X);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Parts_of_a_missing_loose_POI_stay_when_its_street_tile_goes(bool replace)
    {
        var world = Placed(new PoiGroupPiece(Tile.Name, new(0, 41, 0), 0), new PoiGroupPiece(Shop.Name, new(160, 41, 0), 0));
        var tile = PlacedGroupSites.Footprint(world, world.Prefabs[0], Full);
        world.Prefabs.Add(Loose(Lost.Name, tile.X0 + 20, tile.Z0 + 20));
        world.Prefabs.Add(Loose(Part.Name, tile.X0 + 25, tile.Z0 + 25)); // Belongs to the loose POI.
        var group = GroupOf(world);
        var newTile = Tile with { Name = "rwg_tile_new" };
        var library = PrefabLibrary.Of([Shop, Part, newTile]);
        StoredPrefabInfo[] stored = [PoiCompatibility.FactsFor(Lost)];

        Edit(world, s =>
        {
            if (!replace)
            {
                Assert.NotNull(MissingGroupPieces.Remove(world, library, group, stored, s));
                return;
            }
            var missing = Assert.Single(MissingGroupPieces.Find(group, world.Prefabs.Where(p => p.Group == group), library, library, stored));
            Assert.NotNull(MissingGroupPieces.Replace(world, library, group, [missing with { Replacement = newTile }], stored, s));
        });

        Assert.Contains(world.Prefabs, p => p.Name == Lost.Name);
        Assert.Contains(world.Prefabs, p => p.Name == Part.Name);
    }

    [Theory]
    [InlineData(4, 5, "4 of 5 pieces are not in the game folder.")]
    [InlineData(1, 5, "1 of 5 pieces is not in the game folder.")]
    [InlineData(1, 1, "1 of 1 piece is not in the game folder.")]
    public void The_card_says_how_many_pieces_are_missing(int missing, int pieces, string expected) =>
        Assert.Equal(expected, MissingGroupPieces.CardWarning(missing, pieces));

    [Fact]
    public void Nothing_is_removed_when_every_piece_is_missing_or_there_is_no_library()
    {
        var world = Placed(new PoiGroupPiece(Lost.Name, new(0, 41, 0), 0), new PoiGroupPiece(Lost.Name, new(60, 41, 0), 0));
        var before = State(world);
        var group = GroupOf(world);

        Assert.Equal(0, Remove(world));
        Edit(world, s => Assert.Null(MissingGroupPieces.Remove(world, PrefabLibrary.Empty, group, [], s)));

        Assert.Equal(before, State(world));
        Assert.Empty(MissingGroupPieces.Find(group, world.Prefabs, PrefabLibrary.Empty, PrefabLibrary.Empty, []));
        Assert.Equal(2, Assert.Single(MissingGroupPieces.Find(group, world.Prefabs, Lacking, Lacking, [])).Count);
        Assert.NotNull(_undo.Undo()); // Only the placement is in the history.
        Assert.Empty(world.Prefabs);
        Assert.Equal(2, Redone(world));

        int Redone(World w)
        {
            _undo.Redo();
            return Replace(w, Small);
        }
    }

    [Fact]
    public void A_copy_keeps_the_emptied_areas_and_bad_areas_are_refused()
    {
        var world = Placed();
        Remove(world);
        var site = SiteOf(world);
        string text = PrefabClipboard.Capture(world, Lacking, [world.Prefabs[0]], [], _ => false, out _).Serialize()!;

        var target = TestWorlds.Flat(1024);
        var paste = PrefabClipboard.Parse(text)!.PreparePaste(target, Lacking, _ => false, out _);
        Edit(target, s => Assert.Null(paste.Paste(0, 0, 0, false, s).Problem));

        var pasted = PlacedGroupSites.Read(target, Lacking).Areas.ToArray();
        Assert.Equal(site.Length, pasted.Length);
        Assert.Equal(site.Select(r => (r.X0 - site[0].X0, r.Z0 - site[0].Z0, r.X1 - r.X0)),
            pasted.Select(r => (r.X0 - pasted[0].X0, r.Z0 - pasted[0].Z0, r.X1 - r.X0)));

        int at = text.IndexOf("\"Emptied\":[[", StringComparison.Ordinal) + 12;
        Assert.True(at > 12);
        Assert.Null(PrefabClipboard.Parse(text.Insert(at, "99999999,0,0,0],[")));
        Assert.Null(PrefabClipboard.Parse(text.Insert(at, "5,5,5,9],[")));
        Assert.Null(PrefabClipboard.Parse(text.Insert(at, "1],[")));
    }

    [Fact]
    public void The_site_survives_a_save_and_bad_areas_do_not_stop_a_load()
    {
        var world = Placed();
        Remove(world);
        var site = SiteOf(world);
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            string path = Path.Combine(dir.FullName, "group.7dmap");
            ProjectStore.Save(world, path);
            Assert.Equal(site, PlacedGroupSites.Read(ProjectStore.Load(path)).Areas.ToArray());

            foreach (var (json, expected) in new (string, GridRect[]?)[]
                     {
                         ("null", null), ("7", null), ("{}", null), ("[]", null), ("[null,\"x\",[1,2,3],[1,2,3,\"4\"],[1,2,3,1e40]]", null),
                         ("[[50,50,10,10],[600,600,700,700]]", null), ("[[1,2,3,4],[-5,-5,2147483647,9]]", [new(1, 2, 3, 4), new(0, 0, 512, 9)]),
                     })
            {
                using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
                {
                    var entry = zip.GetEntry("project.json")!;
                    JsonNode manifest;
                    using (var input = entry.Open()) manifest = JsonNode.Parse(input)!;
                    manifest["Groups"]![0]!["EmptiedAreas"] = JsonNode.Parse(json);
                    entry.Delete();
                    using var output = new StreamWriter(zip.CreateEntry("project.json").Open());
                    output.Write(manifest.ToJsonString());
                }
                Assert.Equal(expected, GroupOf(ProjectStore.Load(path)).EmptiedAreas);
            }
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void An_imported_heightmap_keeps_the_emptied_areas()
    {
        var world = Placed();
        Remove(world);
        var site = SiteOf(world);
        Edit(world, s => GroundRecord.ForgetPlacedHeights(world, null, null, s, new GridRect(0, 0, 512, 512)));
        Assert.Empty(GroupOf(world).GroundRecord);
        Assert.Equal(site, SiteOf(world));
    }

    [Fact]
    public void The_choices_are_of_the_same_kind_fit_and_start_with_the_most_similar()
    {
        var lost = Shop with { Name = "lost", Size = new(40, 10, 60), Zoning = ["rural"] };
        var similar = lost with { Name = "similar", Size = new(20, 10, 20) };
        var otherTier = lost with { Name = "other_tier", DifficultyTier = 4 };
        var otherZone = lost with { Name = "other_zone", Zoning = ["downtown"] };
        var otherZoneSmall = otherZone with { Name = "a_other_zone", Size = new(30, 10, 60) };
        var otherBoth = otherZone with { Name = "a_other_both", DifficultyTier = 4 };
        var turned = lost with { Name = "turned", Size = new(60, 10, 40), RotationToFaceNorth = 1, DifficultyTier = 4 };
        var library = PrefabLibrary.Of([otherBoth, otherZoneSmall, otherZone, otherTier, similar, turned,
            lost with { Name = "too_deep", Size = new(40, 10, 61) }, lost with { Name = "trader_x" }, lost with { Name = "old_bridge" },
            lost with { Name = "test", Tags = ["testonly"] }, lost with { Name = "part_x", Tags = ["part"] }, lost with { Name = "rwg_tile_x" }]);

        var row = Row(lost, library);
        Assert.Equal(["Leave as it is", "similar", "other_tier", "turned", "other_zone", "a_other_zone", "a_other_both"], row.Choices.Select(c => c.Name));
        Assert.Same(similar, row.Selected.Prefab);
        Assert.Equal("", row.Note);
        Assert.Equal("20 × 20 m", row.Selected.SizeText);

        var unlike = Row(lost with { Zoning = ["wilderness"] }, library);
        Assert.Null(unlike.Selected.Prefab);
        Assert.True(unlike.HasChoices);
        Assert.Equal("No similar POI. You can pick one that fits.", unlike.Note);
    }

    [Fact]
    public void Traders_tiles_parts_and_bridges_only_get_their_own_kind()
    {
        var tile = Tile with { Name = "rwg_tile_a" };
        var library = PrefabLibrary.Of([Shop, Small, Part, tile, tile with { Name = "rwg_tile_small", Size = new(100, 15, 150) },
            Shop with { Name = "trader_a" }, Shop with { Name = "bridge_a", Size = new(1, 1, 1) }]);
        string[] Names(PrefabInfo lost) => [.. Row(lost, library).Choices.Skip(1).Select(c => c.Name)];

        Assert.Equal(["trader_a"], Names(Shop with { Name = "trader_lost" }));
        Assert.Equal(["rwg_tile_a"], Names(Tile));
        Assert.Equal(["part"], Names(Part with { Name = "part_lost", Size = new(9, 9, 9) }));
        Assert.Empty(Names(Shop with { Name = "bridge_lost" }));
        Assert.Equal("No POI fits in its space.", Row(Shop with { Size = new(3, 3, 3), Name = "lost" }, library).Note);
        Assert.Equal("No similar street tile. You can pick one that fits.", Row(Tile, library).Note);
    }

    [Fact]
    public void The_groups_own_facts_come_before_the_projects_and_no_facts_give_no_choices()
    {
        var member = new PrefabInstance { Name = "LOST" };
        var stored = new[] { PoiCompatibility.FactsFor(Lost with { Size = new(5, 5, 5) }) };
        var group = new PlacedPoiGroup(Guid.NewGuid(), "Mall", 41, [], PlacedGroupSites.Facts([Lost]));

        Assert.Equal(Lost.Size, MissingGroupPieces.Find(group, [member], Lacking, Lacking, stored)[0].Original!.Size);
        Assert.Equal(new Int3(5, 5, 5), MissingGroupPieces.Find(group with { Facts = null }, [member], Lacking, Lacking, stored)[0].Original!.Size);
        var unknown = MissingGroupPieces.Rows(MissingGroupPieces.Find(group with { Facts = null }, [member], Lacking, Lacking, []), Lacking)[0];
        Assert.False(unknown.HasChoices);
        Assert.Equal("The size of this prefab is unknown.", unknown.Note);
    }

    [Fact]
    public void Validate_names_the_group_of_a_missing_prefab()
    {
        var world = Placed();
        world.Prefabs.Add(Loose(Lost.Name, 10, 10));
        var missing = WorldValidator.Validate(world, Lacking).Where(i => i.Check == "Missing prefabs").ToArray();
        Assert.Equal(3, missing.Length);
        Assert.Equal(2, missing.Count(i => i.Message.Contains("in the POI group Mall is not in the game folder")));
        Assert.All(missing, i => Assert.Equal(Lost.Name, i.Subject));
    }

    private static MissingPieceRow Row(PrefabInfo lost, PrefabLibrary library)
    {
        var group = new PlacedPoiGroup(Guid.NewGuid(), "Mall", 41, [], PlacedGroupSites.Facts([lost]));
        var missing = MissingGroupPieces.Find(group, [new PrefabInstance { Name = lost.Name }], library, library, []);
        return Assert.Single(MissingGroupPieces.Rows(missing, library));
    }
}
