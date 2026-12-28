using System.IO.Compression;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.GameLink;
using MapEditor.Core.IO;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;
using MapEditor.Core.Validate;

namespace MapEditor.Core.Tests;

/// <summary>The tunnels' prefab files: what the library knows, the export, packaging and the checks before an export.</summary>
public sealed class TunnelExportTests : IDisposable
{
    private const int Size = 512, Middle = Size / 2;

    private readonly string _dir = Directory.CreateTempSubdirectory("mapeditor-tunnel-export-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string LocalPrefabs => Path.Combine(_dir, "user", "LocalPrefabs");
    private string TunnelFolder => Path.Combine(LocalPrefabs, "GnosticTunnels");
    private string Folder => Path.Combine(_dir, "user", "GeneratedWorlds", "Test World");
    private GameLinkRebuildPending Pending => new(Path.Combine(_dir, "pending"));

    /// <summary>A game folder with one house, and user data beside it.</summary>
    private GameInstall Install()
    {
        string root = Path.Combine(_dir, "game"), config = Path.Combine(root, "Data", "Config");
        Directory.CreateDirectory(config);
        File.WriteAllText(Path.Combine(config, "biomes.xml"), "<biomes />");
        File.WriteAllText(Path.Combine(config, "rwgmixer.xml"), "<rwgmixer />");
        new PrefabFile(new Int3(20, 8, 10), -1, ["air"]).Write(Path.Combine(root, "Data", "Prefabs"), "house");
        return GameInstall.Open(root, Path.Combine(_dir, "user"));
    }

    /// <summary>A road north through one mountain, or two close together, with their tunnels built.</summary>
    private static (World World, List<PlacedTunnel> Tunnels) Built(int count = 1, float inside = 6)
    {
        var (world, road) = TunnelTests.Blocks(count == 1 ? [(200, 300, 70)] : [(140, 230, 70), (250, 340, 70)]);
        var tunnels = new List<PlacedTunnel>();
        var session = new EditSession("Tunnels", world);
        foreach (var plan in TunnelTool.Plan(world, PrefabLibrary.Empty, [], road with { InsideHeight = inside }))
            TunnelTool.Add(world, PrefabLibrary.Empty, tunnels, plan, session);
        Assert.Equal(count, tunnels.Count);
        TestWorlds.AddLevelFile(world);
        world.Spawns.Add(new SpawnPoint { X = 100, Y = 41, Z = 100 });
        return (world, tunnels);
    }

    /// <summary>Makes a tunnel look as if another version of the editor built it: the same boxes with other names.</summary>
    private static void Outdate(World world, PlacedTunnel tunnel)
    {
        int i = 0;
        foreach (var record in tunnel.Prefabs)
        {
            var prefab = world.Prefabs.Single(record.Matches);
            record.Name = prefab.Name = $"gnostic_tunnel_old{i++}";
        }
    }

    private static PrefabLibrary Library(params PrefabInfo[] others) => PrefabLibrary.Of([new("house", "", new(20, 8, 10), -1, 0, 0, [], null), .. others]);

    // ---- the library ----

    [Fact]
    public void The_library_knows_a_tunnels_pieces_from_its_record_and_offers_them_nowhere()
    {
        var (world, tunnels) = Built();
        var library = PrefabLibrary.Load(Install());
        var copy = library.ForGenerator(PrefabSources.Game);
        Assert.All(world.Prefabs, p => Assert.Null(library.Find(p.Name)));

        TunnelExport.AddPieces(library, world, tunnels);

        foreach (var piece in TunnelShape.Pieces(tunnels[0]))
        {
            var info = Assert.IsType<PrefabInfo>(library.Find(piece.Name));
            Assert.Equal((piece.File.Size, -1, true, TunnelFolder), (info.Size, info.YOffset, info.IsPart, info.Folder));
            Assert.Same(info, copy.Find(piece.Name));
            // The same as from the files.
            piece.File.Write(TunnelFolder, piece.Name);
            var read = PrefabLibrary.TryRead(Path.Combine(TunnelFolder, piece.Name + ".xml"))!;
            Assert.Equal((read.Folder, read.Size, read.YOffset, read.RotationToFaceNorth, read.HasDifficultyTier), (info.Folder, info.Size, info.YOffset, info.RotationToFaceNorth, info.HasDifficultyTier));
            Assert.Equal((read.Tags, read.Zoning), (info.Tags, info.Zoning), (a, b) => a.Tags.SequenceEqual(b.Tags) && a.Zoning.SequenceEqual(b.Zoning));
        }
        // From the records and, after loading again, from the files.
        foreach (var known in new[] { library, copy, PrefabLibrary.Load(Install()), PrefabLibrary.Load(Install()).ForGenerator(PrefabSources.Local | PrefabSources.Game) })
        {
            Assert.All(world.Prefabs, p => Assert.NotNull(known.Find(p.Name)));
            Assert.Equal("house", Assert.Single(known.All).Name);
            Assert.Equal(1, known.Count);
            Assert.Equal((0, 0), known.OptionalSourceCounts());
            Assert.Equal("house", Assert.Single(known.BrowserResults(_ => true)).Name);
            Assert.Null(known.FindCandidate(world.Prefabs[0].Name));
            Assert.Equal(PrefabSources.Local, known.PlacedSectionFor(world.Prefabs[0].Name).Source);
        }
        Assert.Empty(PoiCompatibility.FindMissing(world, library, []));
        Assert.Empty(GroundLevel.KeptInBoxForm(world.Prefabs, library));
    }

    [Fact]
    public void Without_a_game_folder_the_empty_library_stays_empty()
    {
        var (world, tunnels) = Built();
        TunnelExport.AddPieces(PrefabLibrary.Empty, world, tunnels, readFolder: true);
        Assert.Null(PrefabLibrary.Empty.Find(world.Prefabs[0].Name));
    }

    [Fact]
    public void Pieces_with_the_names_of_another_version_are_known_by_their_place()
    {
        var (world, tunnels) = Built();
        var sizes = TunnelShape.Pieces(tunnels[0]).Select(p => p.File.Size).ToArray();
        Outdate(world, tunnels[0]);
        var library = Library();
        TunnelExport.AddPieces(library, world, tunnels);
        Assert.Equal(sizes, tunnels[0].Prefabs.Select(p => library.Find(p.Name)!.Size));
    }

    [Fact]
    public void Files_written_after_the_library_was_loaded_are_found_for_a_world_without_records()
    {
        var (world, tunnels) = Built();
        var library = PrefabLibrary.Load(Install());
        TunnelExport.WriteFiles(tunnels, LocalPrefabs);
        TunnelExport.AddPieces(library, world, []);
        Assert.Null(library.Find(world.Prefabs[0].Name));
        TunnelExport.AddPieces(library, world, [], readFolder: true);
        Assert.All(world.Prefabs, p => Assert.NotNull(library.Find(p.Name)));
    }

    // ---- writing the files ----

    [Fact]
    public void Files_are_written_once_and_damaged_ones_are_replaced()
    {
        var (_, tunnels) = Built(2);
        TunnelExport.WriteFiles(tunnels, LocalPrefabs + Path.DirectorySeparatorChar);
        var names = tunnels.SelectMany(t => t.Prefabs).Select(p => p.Name).ToHashSet();
        var files = Directory.GetFiles(TunnelFolder);
        Assert.Equal(names.SelectMany(n => new[] { n + ".blocks.nim", n + ".tts", n + ".xml" }).Order(StringComparer.Ordinal),
            files.Select(f => Path.GetFileName(f)!).Order(StringComparer.Ordinal));

        var content = files.ToDictionary(f => f, File.ReadAllBytes);
        var old = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        foreach (string file in files) File.SetLastWriteTimeUtc(file, old);
        string other = Path.Combine(TunnelFolder, "gnostic_tunnel_other.tts"), damaged = files.First(f => f.EndsWith(".tts", StringComparison.Ordinal));
        File.WriteAllText(other, "of another world");
        byte[] wrong = [.. content[damaged]];
        wrong[^1] ^= 1; // The same length.
        File.WriteAllBytes(damaged, wrong);
        string cut = files.First(f => f.EndsWith(".xml", StringComparison.Ordinal)), gone = files.Last(f => f.EndsWith(".blocks.nim", StringComparison.Ordinal));
        File.WriteAllText(cut, "");
        File.Delete(gone);

        TunnelExport.WriteFiles(tunnels, LocalPrefabs);

        Assert.All(content, c => Assert.Equal(c.Value, File.ReadAllBytes(c.Key)));
        Assert.Equal(new[] { cut, damaged, gone }.Order(), files.Where(f => File.GetLastWriteTimeUtc(f) != old).Order());
        Assert.Equal("of another world", File.ReadAllText(other));
        Assert.Equal(files.Length + 1, Directory.GetFileSystemEntries(TunnelFolder).Length);
    }

    [Fact]
    public void A_world_without_tunnels_makes_no_folder_and_no_edit()
    {
        var world = TestWorlds.Flat(Size);
        world.Spawns.Add(new SpawnPoint { X = 1, Y = 41, Z = 1 });
        TunnelExport.WriteFiles([], LocalPrefabs);
        Assert.False(Directory.Exists(LocalPrefabs));
        var undo = new UndoStack();
        var result = ExportPreparation.Prepare(world, new EditRunner(undo), null, tunnels: []);
        Assert.Equal((ExportPreparation.Status.Ready, false, null), (result.Outcome, undo.CanUndo, result.TunnelMessage));
        Assert.Null(TunnelExport.ShareNote([], LocalPrefabs));
    }

    [Fact]
    public async Task When_the_files_cannot_be_written_the_world_folder_and_the_rebuild_list_stay_as_they_were()
    {
        var install = Install();
        var (world, tunnels) = Built();
        WorldWriter.Write(world, Folder);
        var before = Directory.GetFiles(Folder).ToDictionary(f => f, File.ReadAllBytes);
        world.Height.Row(40)[40] += 257;
        Directory.CreateDirectory(LocalPrefabs);
        File.WriteAllText(TunnelFolder, "a file where the folder should be");

        var error = await Assert.ThrowsAsync<IOException>(() => GameLinkWorldExport.WriteAsync(Folder, world,
            new() { Overwrite = true }, install, Pending, null, tunnels: tunnels));

        Assert.Contains(TunnelFolder, error.Message);
        Assert.True(FileErrors.IsWriteError(error));
        Assert.Equal(before.Keys.Order(), Directory.GetFiles(Folder).Order());
        Assert.All(before, f => Assert.Equal(f.Value, File.ReadAllBytes(f.Key)));
        Assert.Empty(Pending.Read(Folder).Chunks);

        File.Delete(TunnelFolder);
        Assert.Null(await GameLinkWorldExport.WriteAsync(Folder, world, new() { Overwrite = true }, install, Pending, null, tunnels: tunnels));
        Assert.Equal((-14, -14), Assert.Single(Pending.Read(Folder).Chunks));
        Assert.All(tunnels[0].Prefabs, p => Assert.True(File.Exists(Path.Combine(TunnelFolder, p.Name + ".tts"))));
    }

    // ---- pieces of another version ----

    [Fact]
    public void An_export_gives_outdated_tunnels_new_pieces_in_one_edit_that_undo_takes_back()
    {
        var (world, tunnels) = Built(2);
        string[] current = [.. tunnels[0].Prefabs.Select(p => p.Name)];
        Outdate(world, tunnels[0]);
        // A piece that somebody deleted doesn't come back.
        var gone = tunnels[0].Prefabs[1];
        world.Prefabs.RemoveAll(gone.Matches);
        var house = new PrefabInstance { Name = "house", Position = new(100, 40, 100) };
        world.Prefabs.Add(house);
        var second = tunnels[1].Prefabs.Select(p => p.Name).ToArray();
        string[] before = [.. world.Prefabs.Select(p => p.Name).Order()], records = [.. tunnels[0].Prefabs.Select(p => p.Name)];
        var undo = new UndoStack();
        undo.MarkSaved(undo.Position);

        var result = ExportPreparation.Prepare(world, new EditRunner(undo), null, tunnels: tunnels);

        Assert.Equal((ExportPreparation.Status.Ready, 1), (result.Outcome, result.RenewedTunnels));
        Assert.Contains("1 tunnel ", result.TunnelMessage);
        Assert.False(undo.AtSavePoint);
        Assert.Equal(current, tunnels[0].Prefabs.Select(p => p.Name));
        Assert.True(TunnelShape.IsCurrent(tunnels[0], Size));
        Assert.Equal(second, tunnels[1].Prefabs.Select(p => p.Name));
        Assert.Equal([.. current.Where((_, i) => i != 1), .. second, "house"], world.Prefabs.Select(p => p.Name), Same);
        // The second time there is nothing to do.
        object position = undo.Position;
        Assert.Equal(0, ExportPreparation.Prepare(world, new EditRunner(undo), null, tunnels: tunnels).RenewedTunnels);
        Assert.Same(position, undo.Position);

        undo.Undo();
        Assert.True(undo.AtSavePoint);
        Assert.False(undo.CanUndo);
        Assert.Equal(before, world.Prefabs.Select(p => p.Name).Order());
        Assert.Equal(records, tunnels[0].Prefabs.Select(p => p.Name));
        undo.Redo();
        Assert.Equal(current, tunnels[0].Prefabs.Select(p => p.Name));

        static bool Same(IEnumerable<string> a, IEnumerable<string> b) => a.Order().SequenceEqual(b.Order());
    }

    [Fact]
    public void A_tunnel_with_no_pieces_left_in_the_world_is_not_built_again()
    {
        var (world, tunnels) = Built();
        Outdate(world, tunnels[0]);
        world.Prefabs.Clear();
        var undo = new UndoStack();
        Assert.Equal(0, TunnelExport.Renew(world, tunnels, new EditRunner(undo)));
        Assert.Empty(world.Prefabs);
        Assert.False(undo.CanUndo);
    }

    // ---- changed chunks ----

    [Fact]
    public void A_changed_tunnel_marks_the_chunks_of_its_old_and_new_boxes()
    {
        var install = Install();
        // Loaded before the old files exist, as when another window exports.
        var library = PrefabLibrary.Load(install);
        var (old, oldTunnels) = Built();
        WorldWriter.Write(old, Folder);
        TunnelExport.WriteFiles(oldTunnels, LocalPrefabs);
        var (world, tunnels) = Built();
        // The same ground, but higher inside, so that every piece has a new name.
        tunnels[0].InsideHeight = 7;
        world.Prefabs.Clear();
        world.Prefabs.AddRange(TunnelTool.InstancesOf(world, TunnelShape.Pieces(tunnels[0])));
        tunnels[0].Prefabs = [.. world.Prefabs.Select(Generate.PlacedPrefab.Of)];
        TunnelExport.AddPieces(library, world, tunnels);

        var changed = GameLinkMapChanges.Find(Folder, world, library, () => false, cancel: TestContext.Current.CancellationToken);

        Assert.DoesNotContain(old.Prefabs, p => world.Prefabs.Any(n => n.Name == p.Name));
        var expected = TunnelShape.Pieces(oldTunnels[0]).Concat(TunnelShape.Pieces(tunnels[0])).SelectMany(p =>
            from z in Enumerable.Range(p.Z - Middle, p.File.Size.Z)
            from x in Enumerable.Range(p.X - Middle, p.File.Size.X)
            select (x >> 4, z >> 4)).ToHashSet();
        Assert.Equal(expected.Order(), changed.Order());

        // With the old tunnel gone, only its files say how big it was.
        world.Prefabs.Clear();
        expected = [.. TunnelShape.Pieces(oldTunnels[0]).SelectMany(p => from z in Enumerable.Range(p.Z - Middle, p.File.Size.Z)
            from x in Enumerable.Range(p.X - Middle, p.File.Size.X) select (x >> 4, z >> 4))];
        Assert.Equal(expected.Order(), GameLinkMapChanges.Find(Folder, world, library, () => false, cancel: TestContext.Current.CancellationToken).Order());
    }

    [Fact]
    public void A_rebuild_covers_the_whole_boxes_of_pieces_that_only_the_last_export_had()
    {
        var install = Install();
        var library = PrefabLibrary.Load(install);
        var (world, tunnels) = Built();
        WorldWriter.Write(world, Folder);
        TunnelExport.WriteFiles(tunnels, LocalPrefabs);
        var piece = TunnelShape.Pieces(tunnels[0])[0];
        world.Prefabs.Clear();
        var corner = (GameLinkRebuildArea.ChunkOf(piece.X - Middle), GameLinkRebuildArea.ChunkOf(piece.Z - Middle));
        var area = GameLinkRebuild.ExportArea(Folder, world, library, new(0, 0, 0), [corner]);
        Assert.Contains((GameLinkRebuildArea.ChunkOf(piece.X - Middle + piece.File.Size.X - 1), GameLinkRebuildArea.ChunkOf(piece.Z - Middle + piece.File.Size.Z - 1)), area.Chunks);
        Assert.True(area.Chunks.Count > 1);
    }

    // ---- Package Maps ----

    [Fact]
    public void A_package_has_the_tunnel_files_of_a_world_of_another_project()
    {
        var install = Install();
        var library = PrefabLibrary.Load(install);
        var (world, tunnels) = Built(2);
        WorldWriter.Write(world, Folder);
        TunnelExport.WriteFiles(tunnels, LocalPrefabs);
        string[] names = [.. world.Prefabs.Select(p => p.Name).Distinct().Order(StringComparer.OrdinalIgnoreCase)];
        BundlePlan Plan() => MapBundle.Plan([Folder], library, install.PrefabsDir, install.UserData.LocalPrefabsDir, install.ModFolders());

        var plan = Plan();
        Assert.Empty(plan.Missing);
        Assert.Empty(plan.LeftOut);
        Assert.Equal(names, plan.Prefabs.Select(p => p.Name));
        string zip = Path.Combine(_dir, "maps.zip");
        MapBundle.Write(zip, new("Maps", "Maps", "", "", "1.0", "", false), [Folder], plan, null, null, TestContext.Current.CancellationToken);
        using (var archive = ZipFile.OpenRead(zip))
            foreach (string name in names)
                foreach (string extension in new[] { ".tts", ".xml", ".blocks.nim" })
                    Assert.Contains(archive.Entries, e => e.FullName == $"Maps/Prefabs/POIs/{name}{extension}" && e.Length > 0);

        // A piece without all its files is missing, also when the library knows it from an open project's record.
        TunnelExport.AddPieces(library, world, tunnels);
        File.Delete(Path.Combine(TunnelFolder, names[0] + ".tts"));
        plan = Plan();
        Assert.Equal([names[0]], plan.Missing);
        Assert.Equal(names.Skip(1), plan.Prefabs.Select(p => p.Name));
        Directory.Delete(TunnelFolder, recursive: true);
        Assert.Equal(names, Plan().Missing);
    }

    // ---- Validate ----

    /// <summary>What Validate finds in a world made only for its tunnels.</summary>
    internal static List<ValidationIssue> ProblemsWith(World world, IReadOnlyList<PlacedTunnel> tunnels)
    {
        var library = Library();
        TunnelExport.AddPieces(library, world, tunnels);
        return [.. WorldValidator.Validate(world, library, tunnels: tunnels)
            .Where(i => i.CheckHeading is not ("Biome map" or "Spawn points" or "Traders" or "Level file"))];
    }

    private static ValidationIssue TheProblem(World world, IReadOnlyList<PlacedTunnel> tunnels, string check, string text)
    {
        var issue = Assert.Single(ProblemsWith(world, tunnels));
        Assert.Equal(check, issue.CheckHeading);
        Assert.Contains(text, issue.Message);
        Assert.StartsWith("Tunnel at (", issue.Subject);
        Assert.StartsWith("Tunnel at (", issue.Message);
        Assert.True(issue.HasLocation && issue.X is >= 0 and < Size && issue.Z is >= 0 and < Size);
        return issue;
    }

    [Fact]
    public void Two_tunnels_close_together_have_no_problems()
    {
        var (world, tunnels) = Built(2);
        Assert.Empty(ProblemsWith(world, tunnels));
        // As a project of another version, before the export gives it new pieces.
        Outdate(world, tunnels[0]);
        Assert.Empty(ProblemsWith(world, tunnels));
    }

    [Fact]
    public void Ground_lowered_over_a_tunnel_is_one_problem()
    {
        var (world, tunnels) = Built();
        // The road is at 40 m, the inside 6 m high and the rock over it 2 m thick.
        SetGround(world, new(250, 240, 262, 260), 48);
        Assert.Empty(ProblemsWith(world, tunnels));
        SetGround(world, new(250, 240, 262, 260), 46.5f);
        var issue = TheProblem(world, tunnels, "Ground at tunnels", "above it is up to 1.5 m too low");
        Assert.Equal((IssueSeverity.Warning, "1.5 m", "Too low by"), (issue.Severity, issue.Value, issue.ValueName));
        Assert.InRange(issue.X!.Value, 250, 261);
        Assert.InRange(issue.Z!.Value, 240, 259);
    }

    [Fact]
    public void Ground_lowered_beside_a_tunnel_shows_its_concrete_base()
    {
        var (world, road) = TunnelTests.Blocks((150, 350, 70));
        // Slanted, so that the boxes reach far beside the road.
        road = road with { Points = [.. road.Points.Select(p => p with { X = p.X + (p.Z - Middle) * 0.3f })] };
        var tunnels = new List<PlacedTunnel>();
        TunnelTool.Add(world, PrefabLibrary.Empty, tunnels, Assert.Single(TunnelTool.Plan(world, PrefabLibrary.Empty, [], road)), new EditSession("Tunnel", world));
        var layout = new TunnelLayout(tunnels[0]);
        var (box, x, z) = (from b in layout.Boxes
            from cz in Enumerable.Range(b.Cells.Z0, b.Cells.Z1 - b.Cells.Z0)
            from cx in Enumerable.Range(b.Cells.X0, b.Cells.X1 - b.Cells.X0)
            where layout.At(cx, cz).Part == TunnelPart.None && Math.Abs(cz - Middle) < 40
            select (b, cx, cz)).First();
        Assert.Empty(ProblemsWith(world, tunnels));
        // The base's top layer is block 37, so ground at 37.5 m covers it.
        Assert.Equal(35, box.Bottom);
        SetGround(world, new(x, z, x + 1, z + 1), 37.5f);
        Assert.Empty(ProblemsWith(world, tunnels));
        SetGround(world, new(x, z, x + 1, z + 1), 34.5f);
        var issue = TheProblem(world, tunnels, "Ground at tunnels", "the concrete under the tunnel shows");
        Assert.Equal(("3.0 m", x, z), (issue.Value, issue.X, issue.Z));
    }

    [Theory]
    [InlineData(true, 0.4f, null, "")]
    [InlineData(true, 1, IssueSeverity.Warning, "1.0 m above")]
    [InlineData(true, -1, IssueSeverity.Warning, "1.0 m below")]
    [InlineData(false, 3, IssueSeverity.Error, "3.0 m above")]
    public void Ground_in_front_of_an_opening_must_be_level_with_the_road(bool start, float step, IssueSeverity? severity, string text)
    {
        var (world, tunnels) = Built();
        var opening = start ? tunnels[0].Start : tunnels[0].End;
        int row = opening.OuterRow - opening.Inward;
        SetGround(world, new(254, row, 255, row + 1), 40 + step);
        if (severity is null)
        {
            Assert.Empty(ProblemsWith(world, tunnels));
            return;
        }
        var issue = TheProblem(world, tunnels, "Ground at tunnel openings", $"in front of the {(start ? "south" : "north")} opening is up to {text}");
        Assert.Equal((severity.Value, 254, row, "Step"), (issue.Severity, issue.X!.Value, issue.Z!.Value, issue.ValueName));
        // Beside the road it doesn't matter.
        SetGround(world, new(254, row, 255, row + 1), 40);
        SetGround(world, new(245, row, 249, row + 1), 40 + step);
        Assert.Empty(ProblemsWith(world, tunnels));
    }

    [Fact]
    public void Prefabs_and_parts_over_a_tunnel_are_one_problem()
    {
        var (world, tunnels) = Built();
        var part = new PrefabInfo("part_shed", "", new(4, 4, 4), 0, 0, 0, ["part"], null);
        world.Prefabs.Add(new PrefabInstance { Name = "part_shed", Position = new(0, 71, 0) });
        var library = Library(part);
        TunnelExport.AddPieces(library, world, tunnels);
        List<ValidationIssue> Overlaps() => [.. WorldValidator.Validate(world, library, tunnels: tunnels).Where(i => i.CheckHeading == "Tunnel overlaps")];
        var issue = Assert.Single(Overlaps());
        Assert.Equal(("part_shed", IssueSeverity.Warning), (issue.Value, issue.Severity));
        world.Prefabs.Add(new PrefabInstance { Name = "house", Position = new(-10, 71, 10) });
        Assert.Contains("part_shed and 1 more", Assert.Single(Overlaps()).Message);
        world.Prefabs[^2].Position = world.Prefabs[^1].Position = new(60, 71, 60);
        Assert.Empty(Overlaps());
    }

    [Fact]
    public void Two_tunnels_in_one_place_are_one_problem()
    {
        var (world, tunnels) = Built();
        var again = tunnels[0].Clone();
        world.Prefabs.AddRange(world.Prefabs.Select(p => p.CloneAsNew()).ToArray());
        tunnels.Add(again);
        TheProblem(world, tunnels, "Tunnel overlaps", "it overlaps another tunnel.");
        // Pieces that stay behind without a record count too, once.
        tunnels.Remove(again);
        TheProblem(world, tunnels, "Tunnel overlaps", "it overlaps a piece of another tunnel and ");
    }

    [Fact]
    public void A_tunnel_that_lies_partly_outside_the_map_is_one_problem()
    {
        var (world, tunnels) = Built();
        // The same place on the grid, but the map is narrower there.
        int cut = Size - 8 - (int)tunnels[0].Line[0].X;
        tunnels[0].Line = [.. tunnels[0].Line.Select(p => p with { X = p.X + cut })];
        for (int z = 200; z < 300; z++) world.Height.Row(z)[(Size - 40)..].Fill(TerrainBrush.ToRaw(70));
        world.Prefabs.Clear();
        world.Prefabs.AddRange(TunnelTool.InstancesOf(world, TunnelShape.Pieces(tunnels[0])));
        tunnels[0].Prefabs = [.. world.Prefabs.Select(Generate.PlacedPrefab.Of)];
        world.Prefabs.Insert(0, new PrefabInstance { Name = "house", Position = new(100, 40, 100) });
        var issue = TheProblem(world, tunnels, "Tunnel bounds", "partly outside the world");
        Assert.Equal(IssueSeverity.Error, issue.Severity);
    }

    [Fact]
    public void Pieces_gone_from_the_world_are_one_problem()
    {
        var (world, tunnels) = Built();
        int count = tunnels[0].Prefabs.Count;
        world.Prefabs.RemoveRange(0, 2);
        var issue = TheProblem(world, tunnels, "Missing tunnel pieces", $"2 of its {count} pieces");
        Assert.Equal(($"2 of {count}", "Missing"), (issue.Value, issue.ValueName));
    }

    [Fact]
    public void Tunnel_pieces_without_a_record_and_files_are_one_missing_prefab_line()
    {
        var (world, _) = Built(2);
        world.Prefabs.Add(new PrefabInstance { Name = "gone_house", Position = new(100, 40, 100) });
        var issues = WorldValidator.Validate(world, Library()).Where(i => i.CheckHeading == "Missing prefabs").ToArray();
        Assert.Equal(["Tunnel pieces", "gone_house"], issues.Select(i => i.Subject));
        Assert.Contains($"{world.Prefabs.Count - 1} tunnel pieces", issues[0].Message);
    }

    [Fact]
    public void A_piece_that_the_library_knows_only_from_a_record_that_is_gone_is_missing()
    {
        var (world, tunnels) = Built();
        var library = PrefabLibrary.Load(Install());
        TunnelExport.AddPieces(library, world, tunnels);
        var kept = tunnels.ToList();
        ValidationIssue[] Missing() => [.. WorldValidator.Validate(world, library, tunnels: tunnels).Where(i => i.CheckHeading == "Missing prefabs")];
        var moved = world.Prefabs[0];
        moved.Position = moved.Position with { X = moved.Position.X + 100 };
        Assert.Empty(Missing()); // The export writes the files of all pieces in the record.
        // It builds an old tunnel's pieces with new names, and then nothing writes the file of the moved piece.
        string name = moved.Name;
        moved.Name = tunnels[0].Prefabs[0].Name = "gnostic_tunnel_old";
        TunnelExport.AddPieces(library, world, tunnels);
        Assert.StartsWith("1 tunnel piece has no files", Assert.Single(Missing()).Message);
        moved.Name = tunnels[0].Prefabs[0].Name = name;
        tunnels.Clear();
        Assert.StartsWith($"{world.Prefabs.Count} tunnel pieces have no files", Assert.Single(Missing()).Message);
        // The box before the export offers replacements for POIs, and there are none for these.
        Assert.Empty(PoiCompatibility.FindMissing(world, Library(), []));

        TunnelExport.WriteFiles(kept, LocalPrefabs);
        Assert.Empty(Missing());
    }

    [Fact]
    public void Only_an_empty_folder_takes_an_export_that_may_not_overwrite()
    {
        string folder = Path.Combine(_dir, "taken");
        WorldWriter.CheckEmpty(folder);
        Directory.CreateDirectory(Path.Combine(folder, WorldWriter.StagingDir));
        WorldWriter.CheckEmpty(folder);
        File.WriteAllText(Path.Combine(folder, "notes.txt"), "mine");
        Assert.Throws<IOException>(() => WorldWriter.CheckEmpty(folder));
    }

    [Fact]
    public void Tunnels_are_checked_without_a_game_folder_too()
    {
        var (world, tunnels) = Built();
        Assert.DoesNotContain(WorldValidator.Validate(world, PrefabLibrary.Empty, tunnels: tunnels), i => i.Title.StartsWith("Tunnel", StringComparison.Ordinal));
        SetGround(world, new(250, 240, 262, 260), 44);
        Assert.Contains(WorldValidator.Validate(world, PrefabLibrary.Empty, tunnels: tunnels), i => i.CheckHeading == "Ground at tunnels");
    }

    private static void SetGround(World world, GridRect cells, float height)
    {
        for (int z = cells.Z0; z < cells.Z1; z++) world.Height.Row(z)[cells.X0..cells.X1].Fill(TerrainBrush.ToRaw(height));
    }
}
