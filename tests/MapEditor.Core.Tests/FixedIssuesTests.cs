using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;
using MapEditor.Core.Validate;

namespace MapEditor.Core.Tests;

public sealed class FixedIssuesTests
{
    private static readonly PrefabInfo HouseInfo = new("house", "POIs", new Int3(20, 10, 20), -1, 0, 1, [], null);
    private static readonly PrefabLibrary Library = PrefabLibrary.Of([HouseInfo]);
    private readonly World _world = TestWorlds.Flat(256, 30, water: true, roads: true);
    private readonly UndoStack _undo = new();
    private readonly EditRunner _edits;
    private readonly FixedIssues _fixed = new();

    public FixedIssuesTests() => _edits = new EditRunner(_undo);

    [Theory]
    [InlineData(FixKind.MoveSpawn)]
    [InlineData(FixKind.LevelRoad)]
    public void A_fixed_row_survives_an_unrelated_undo_and_redo(FixKind kind)
    {
        AddHouseBelowRoad();
        AddOutOfBoundsSpawn();
        var otherPrefab = new PrefabInstance { Name = HouseInfo.Name, Position = new Int3(50, 30, 50) };
        var otherSpawn = new SpawnPoint { X = 60, Y = 31, Z = 60 };
        _world.Prefabs.Add(otherPrefab);
        _world.Spawns.Add(otherSpawn);
        var done = Fix(Issue(kind));
        Assert.Equal(done, Assert.Single(FixedRows()));

        Assert.True(_edits.Run(_world, "Edit another POI and spawn", session =>
        {
            PrefabPlacer.Delete(_world, Library, otherPrefab, session);
            SpawnHelper.Rotate(_world, otherSpawn, 90, session);
        }));
        Assert.NotNull(_undo.Undo());
        Assert.Equal(done, Assert.Single(FixedRows()));
        Assert.NotNull(_undo.Redo());
        Assert.Equal(done, Assert.Single(FixedRows()));

        Assert.NotNull(_undo.Undo());
        Assert.NotNull(_undo.Undo());
        Assert.Empty(FixedRows());
        Assert.Empty(_fixed.Records);
        Assert.NotNull(_undo.Redo());
        Assert.Equal(done, Assert.Single(FixedRows()));
    }

    [Fact]
    public void Undo_keeps_the_first_fix_when_two_spawns_move_to_the_same_cell()
    {
        var first = AddOutOfBoundsSpawn();
        var second = AddOutOfBoundsSpawn();
        var fixes = Validate().Where(i => i.Fix?.Kind == FixKind.MoveSpawn).ToArray();
        Assert.Equal(2, fixes.Length);
        var firstDone = Fix(fixes[0]);
        Fix(fixes[1]);
        Assert.Equal((first.X, first.Y, first.Z), (second.X, second.Y, second.Z));
        Assert.Equal(2, FixedRows().Length);

        Assert.NotNull(_undo.Undo());

        Assert.Equal(firstDone, Assert.Single(FixedRows()));
        var open = Assert.Single(Spots().SelectMany(s => s.Issues), i => i.Fix?.Kind == FixKind.MoveSpawn);
        Assert.Same(_world.Spawns[1], IssueFixer.FindTarget(_world, open.Fix!)!.Spawn);
        Assert.True(_world.Spawns[1].X > _world.Spawns[0].X);
    }

    /// <summary>The Issues list keeps its selected row through a new Validate, which checks a new copy of the world.</summary>
    [Fact]
    public void Issues_with_a_fix_are_equal_when_validate_checks_a_new_copy()
    {
        AddHouseBelowRoad();
        AddOutOfBoundsSpawn();
        AddOutOfBoundsSpawn();
        ValidationIssue[] Fixable() => WorldValidator.Validate(_world.Clone(), Library).Where(i => i.Fix is not null).ToArray();

        var before = Fixable();
        Assert.Equal(3, before.Length);
        Assert.Equal(before, Fixable());
        // Two spawns at the same place are still two issues.
        Assert.Equal(3, before.Distinct().Count());
    }

    [Fact]
    public void Undo_removes_the_record_even_if_validate_cannot_offer_the_fix()
    {
        AddHouseBelowRoad();
        var done = Fix(Issue(FixKind.LevelRoad));
        var libraryWithoutHouse = PrefabLibrary.Of([]);
        Assert.Equal(done, Assert.Single(FixedRows(libraryWithoutHouse)));

        Assert.NotNull(_undo.Undo());

        Assert.DoesNotContain(Validate(libraryWithoutHouse), i => i.Fix?.Kind == FixKind.LevelRoad);
        Assert.Empty(FixedRows(libraryWithoutHouse));
    }

    [Theory]
    [InlineData(FixKind.MoveSpawn)]
    [InlineData(FixKind.LevelRoad)]
    public void Deleting_the_target_hides_the_record_until_the_delete_is_undone(FixKind kind)
    {
        var prefab = AddHouseBelowRoad();
        var spawn = AddOutOfBoundsSpawn();
        var done = Fix(Issue(kind));

        Assert.True(_edits.Run(_world, "Delete target", session =>
        {
            if (kind == FixKind.LevelRoad) PrefabPlacer.Delete(_world, Library, prefab, session);
            else SpawnHelper.Delete(_world, spawn, session);
        }));
        Assert.Empty(FixedRows());
        Assert.NotNull(_undo.Undo());
        Assert.Equal(done, Assert.Single(FixedRows()));
    }

    [Fact]
    public void A_pasted_copy_does_not_inherit_the_original_pois_fix()
    {
        var prefab = AddHouseBelowRoad();
        var done = Fix(Issue(FixKind.LevelRoad));
        // Use the original as the paste template to exercise the identity assigned by Paste itself.
        var group = new PrefabGroup(_world, Library, [prefab], [], null,
            new Dictionary<PrefabInstance, PrefabInstance>(), new Dictionary<PrefabInstance, int> { [prefab] = 0 },
            new Dictionary<SpawnPoint, float>());
        Assert.True(_edits.Run(_world, "Paste POI", session =>
        {
            var result = group.Paste(0, 80, 0, false, session);
            Assert.Null(result.Problem);
            Assert.Single(result.Prefabs);
        }));
        Assert.Equal(done, Assert.Single(FixedRows()));

        Assert.True(_edits.Run(_world, "Delete original", session => PrefabPlacer.Delete(_world, Library, prefab, session)));

        Assert.Single(_world.Prefabs);
        Assert.Null(IssueFixer.FindTarget(_world, done.Issue.Fix!));
        Assert.Empty(FixedRows());
    }

    [Fact]
    public void A_replacement_does_not_inherit_the_missing_pois_fix()
    {
        AddHouseBelowRoad();
        var done = Fix(Issue(FixKind.LevelRoad));
        var replacement = new PrefabInfo("new_house", "POIs", HouseInfo.Size, -1, 0, 1, [], null);
        var replacementLibrary = PrefabLibrary.Of([replacement]);
        var stored = PoiCompatibility.Capture(_world, Library, []);
        var missing = PoiCompatibility.FindMissing(_world, replacementLibrary, stored);
        Assert.NotNull(Assert.Single(missing).Replacement);

        Assert.True(PoiCompatibility.Replace(_world, replacementLibrary, _edits, missing));

        Assert.Equal(replacement.Name, Assert.Single(_world.Prefabs).Name);
        Assert.Null(IssueFixer.FindTarget(_world, done.Issue.Fix!));
        Assert.Empty(FixedRows(replacementLibrary));
        Assert.NotNull(_undo.Undo());
        Assert.Equal(done, Assert.Single(FixedRows()));
    }

    [Fact]
    public void A_failed_fix_rolls_back_the_edit_and_its_record()
    {
        AddOutOfBoundsSpawn();
        var issue = Issue(FixKind.MoveSpawn);
        List<int> counts = [];
        _fixed.Changed += () => counts.Add(_fixed.Records.Length);

        Assert.False(_edits.Run(_world, "Fix then fail", session =>
        {
            ApplyAndRecord(issue, session);
            throw new InvalidOperationException("Test failure after recording a fix.");
        }));

        Assert.Null(_undo.Undo());
        Assert.Empty(FixedRows());
        Assert.Empty(_fixed.Records);
        Assert.Equal([1, 0], counts);
        Assert.NotNull(Issue(FixKind.MoveSpawn));
    }

    private PrefabInstance AddHouseBelowRoad()
    {
        var house = new PrefabInstance { Name = HouseInfo.Name, Position = new Int3(-40, 30, -40) };
        _world.Prefabs.Add(house);
        for (int z = 60; z < 130; z++)
            for (int x = 108; x < 118; x++)
            {
                _world.Roads![x, z] = (byte)RoadType.Asphalt;
                _world.Height[x, z] = TerrainBrush.ToRaw(33);
            }
        return house;
    }

    private SpawnPoint AddOutOfBoundsSpawn()
    {
        var spawn = new SpawnPoint { X = 150, Y = 30, Z = -60 };
        _world.Spawns.Add(spawn);
        return spawn;
    }

    private IReadOnlyList<ValidationIssue> Validate(PrefabLibrary? library = null) =>
        WorldValidator.Validate(_world, library ?? Library);

    private ValidationIssue Issue(FixKind kind) => Assert.Single(Validate(), i => i.Fix?.Kind == kind);

    private IReadOnlyList<TeleportSpot> Spots(PrefabLibrary? library = null) =>
        TeleportList.Build(_world, Validate(library), library ?? Library, _fixed.Records);

    private FixedIssue[] FixedRows(PrefabLibrary? library = null) => Spots(library).SelectMany(s => s.Fixed).ToArray();

    private FixedIssue Fix(ValidationIssue issue)
    {
        Assert.True(_edits.Run(_world, issue.Fix!.Label, session => ApplyAndRecord(issue, session)));
        return _fixed.Records[^1];
    }

    private void ApplyAndRecord(ValidationIssue issue, EditSession session)
    {
        var target = IssueFixer.FindTarget(_world, issue.Fix!);
        Assert.NotNull(target);
        var status = IssueFixer.Apply(_world, Library, target, session);
        Assert.NotNull(status);
        _fixed.Record(FixedIssue.Of(_world, issue with { Fix = target }, status), session);
    }
}
