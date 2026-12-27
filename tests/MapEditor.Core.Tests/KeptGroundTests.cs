using System.IO.Compression;
using System.Numerics;
using System.Xml.Linq;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;
using MapEditor.Core.Outskirts;

namespace MapEditor.Core.Tests;

/// <summary>The level ground of POIs that stay when what they stand on is taken down (#951).</summary>
public sealed class KeptGroundTests
{
    private const int Size = 1024;

    private static readonly PrefabMarker Exit = new(new Int3(12, 0, 0), new Int3(6, 1, 4), MarkerType.RoadExit);
    private static readonly PrefabInfo Cabin = new("cabin", "POIs", new Int3(30, 12, 40), -1, 0, 0, [], null) { Markers = [Exit] };
    private static readonly PrefabInfo Shop = new("shop", "POIs", new Int3(36, 12, 34), -1, 0, 0, [], null);
    private static readonly PrefabInfo Pub = Shop with { Name = "st_bridgets_pub" };
    private static readonly PrefabLibrary Library = PrefabLibrary.Of([Cabin, Shop, Pub,
        Shop with { Name = "bridge_wood1" }, Shop with { Name = "rwg_bridge_tile_01" }]);

    private readonly World _world = TestWorlds.Flat(Size, water: true, roads: true);
    private readonly List<WildernessPoi> _pois = [];
    private readonly UndoStack _undo = new();
    private readonly EditRunner _edits;
    private readonly ushort[] _bare;

    /// <summary>Slopes of up to 0.2 m per metre.</summary>
    public KeptGroundTests()
    {
        _world.Biomes = new IndexedLayer(new Grid<byte>(Size / 4, Size / 4), [BiomeLayout.ForestColor]);
        for (int z = 0; z < Size; z++)
            for (int x = 0; x < Size; x++)
                _world.Height[x, z] = World.MetresToHeight(60 + 12 * MathF.Sin(x / 80f) + 6 * MathF.Cos(z / 60f));
        _bare = [.. _world.Height.Data];
        _edits = new EditRunner(_undo);
        _edits.Failed += (_, e) => throw new InvalidOperationException("The edit failed.", e.Error);
    }

    private void Run(Action<EditSession> work) => Assert.True(_edits.Run(_world, "Test", work));

    private PrefabInstance At(PrefabInfo info, int x, int z, int ground) => new()
    {
        Name = info.Name, Position = new(_world.GridToWorld(x), PrefabPlacer.PrefabY(info, ground), _world.GridToWorld(z)),
    };

    /// <summary>Levels a cabin's ground as the Wilderness stage does, and adds its road if there are points for one.</summary>
    private PrefabInstance Place(int x, int z, int ground, params Vector2[] road)
    {
        var cabin = At(Cabin, x, z, ground);
        var pad = new GridRect(x, z, x + 30, z + 40);
        var poi = new WildernessPoi { Name = Cabin.Name, Drawn = true, Order = 2 * _pois.Count, RoadOrder = 2 * _pois.Count + 1, Prefabs = [PlacedPrefab.Of(cabin)] };
        Run(s =>
        {
            s.TouchList(_pois, p => p.Clone(), GridRect.Empty);
            s.TouchList(_world.Prefabs, p => p.Clone(), GridRect.Empty);
            poi.Ground = GroundRecord.Capture(_world, [Around(pad, 20)], () => PrefabPlacer.Flatten(_world, pad, ground, PrefabPlacer.PoiBlend, s, library: Library));
            _world.Prefabs.Add(cabin);
            if (road.Length > 0)
            {
                var path = new RoadPath([.. road], RoadType.Gravel, 5);
                poi.Road = new HighwayRoad { Type = RoadType.Gravel, Ground = GroundRecord.Capture(_world, path, () => RoadOp.Draw(_world, path, s, library: Library)) };
            }
            _pois.Add(poi);
        });
        return cabin;
    }

    private void TakeDown() => Run(s => WildernessStage.Remove(_world, _pois, _pois, s, Library));

    private static GridRect Around(GridRect r, int reach) => new(r.X0 - reach, r.Z0 - reach, r.X1 + reach, r.Z1 + reach);

    private GridRect Footprint(PrefabInstance p) => PrefabPlacer.Footprint(_world, p, Library);

    /// <summary>The largest height difference between two cells side by side, in metres.</summary>
    internal static float Steepest(World world, GridRect area) => SteepestAt(world, area).Step;

    internal static (float Step, int X, int Z) SteepestAt(World world, GridRect area, IEnumerable<GridRect>? except = null)
    {
        GridRect[] beside = [.. (except ?? []).Select(r => new GridRect(r.X0 - 7, r.Z0 - 7, r.X1 + 6, r.Z1 + 6))];
        int most = 0, atX = 0, atZ = 0;
        for (int z = area.Z0; z < area.Z1; z++)
            for (int x = area.X0; x < area.X1; x++)
            {
                int step = Math.Max(Math.Abs(world.Height[x + 1, z] - world.Height[x, z]), Math.Abs(world.Height[x, z + 1] - world.Height[x, z]));
                if (step > most && !beside.Any(r => r.Contains(x, z))) (most, atX, atZ) = (step, x, z);
            }
        return (World.HeightToMetres((ushort)most), atX, atZ);
    }

    private void AssertLevel(GridRect footprint, int ground)
    {
        for (int z = footprint.Z0; z < footprint.Z1; z++)
            for (int x = footprint.X0; x < footprint.X1; x++) Assert.Equal(World.MetresToHeight(ground), _world.Height[x, z]);
    }

    /// <summary>Past the widest slope round a kept prefab the old ground is back.</summary>
    private void AssertBarePast(GridRect footprint)
    {
        var slope = Around(footprint, PrefabPlacer.StreetTileBlend);
        for (int i = 0; i < _bare.Length; i++)
            if (!slope.Contains(i % Size, i / Size)) Assert.True(_bare[i] == _world.Height.Data[i], $"The old ground isn't back at {i % Size}, {i / Size}.");
    }

    /// <summary>
    /// The most two cells side by side may differ. The slope to what comes back rises by up to 1.5 / 4 = 0.38 m per metre, the
    /// prefab's own blend by 1.5 * 5 / 18 = 0.42 for 5 m, and the land and the banks on it by up to 0.45.
    /// </summary>
    internal const float NoStep = 1.25f;

    [Theory]
    [InlineData("turn", false)]
    [InlineData("move", false)]
    [InlineData("replace", false)]
    [InlineData("turn", true)]
    [InlineData("move", true)]
    [InlineData("replace", true)]
    [InlineData("replace by a pub with bridge in its name", false)]
    [InlineData("raise", false)]
    [InlineData("lower", true)]
    [InlineData("turn, raise", false)]
    public void An_edited_wilderness_poi_keeps_its_level_ground_when_the_stage_goes(string edit, bool road)
    {
        var poi = Place(480, 480, 61, road ? [new(495, 480), new(495, 440), new(620, 300)] : []);
        Assert.True(Math.Abs(World.HeightToMetres(_bare[495 + 500 * Size]) - 61) > 4);
        Run(s =>
        {
            if (edit.StartsWith("replace")) poi = PrefabPlacer.Replace(_world, Library, poi, edit == "replace" ? Shop : Pub, true, s).Prefab;
            else PrefabPlacer.Move(_world, Library, poi, new PrefabSpot(poi.Position.X + (edit == "move" ? 13 : 0), poi.Position.Y, poi.Position.Z, edit.StartsWith("turn") ? 1 : 0), !(edit is "raise" or "lower"), s);
            // Page Up and Page Down leave the ground as it is.
            if (edit.EndsWith("raise") || edit == "lower")
                PrefabPlacer.Move(_world, Library, poi, new PrefabSpot(poi.Position.X, poi.Position.Y + (edit == "lower" ? -1 : 1), poi.Position.Z, poi.Rotation), false, s);
        });
        var built = _world.Height.Data.ToArray();
        var paint = _world.Roads!.Data.ToArray();

        TakeDown();

        Assert.Same(poi, Assert.Single(_world.Prefabs));
        float steepest = Steepest(_world, Around(Footprint(poi), 60));
        Assert.True(steepest < NoStep, $"A step of {steepest} m");
        AssertLevel(Footprint(poi), 61);
        AssertBarePast(Footprint(poi));
        for (int i = 0; i < Size * Size; i++)
            if (RoadPaint.IsRoad(_world.Roads.Data[i])) Assert.True(Footprint(poi).Contains(i % Size, i / Size), $"Paint left at {i % Size}, {i / Size}");

        _undo.Undo();
        Assert.Equal(built, _world.Height.Data);
        Assert.Equal(paint, _world.Roads.Data);
    }

    [Theory]
    [InlineData("st_bridgets_pub", true)]
    [InlineData("bridge_wood1", true)]
    [InlineData("rwg_bridge_tile_01", false)]
    public void Only_a_bridge_section_has_no_level_ground_to_keep(string name, bool keeps)
    {
        Place(480, 480, 61);
        var stays = At(Library.Find(name)!, 480, 480, 61);
        Run(s =>
        {
            s.TouchList(_world.Prefabs, p => p.Clone(), GridRect.Empty);
            _world.Prefabs.Add(stays);
        });

        TakeDown();

        Assert.Same(stays, Assert.Single(_world.Prefabs));
        if (keeps) AssertLevel(new GridRect(480, 480, 510, 514), 61);
        else Assert.Equal(_bare, _world.Height.Data);
    }

    /// <summary>The blend of the second one changes more than half of the first one's level ground.</summary>
    [Fact]
    public void Two_edited_pois_side_by_side_both_keep_their_ground()
    {
        var first = Place(480, 480, 61);
        Turn(first);
        var second = Place(480, Footprint(first).Z1 + 1, 64);
        Turn(second);
        var built = _world.Height.Data.ToArray();
        GridRect a = Footprint(first), b = Footprint(second);
        int level = World.MetresToHeight(61), moved = 0;
        for (int z = a.Z0; z < a.Z1; z++)
            for (int x = a.X0; x < a.X1; x++)
                if (built[x + z * Size] != level) moved++;
        Assert.True(moved * 2 > (a.X1 - a.X0) * (a.Z1 - a.Z0));

        TakeDown();

        AssertLevel(b, 64);
        for (int z = a.Z0; z < a.Z1; z++)
            for (int x = a.X0; x < a.X1; x++) Assert.Equal(built[x + z * Size], _world.Height[x, z]);

        void Turn(PrefabInstance p) => Run(s => PrefabPlacer.Move(_world, Library, p, new PrefabSpot(p.Position.X, p.Position.Y, p.Position.Z, 1), true, s));
    }

    [Fact]
    public void Two_records_on_the_same_ground_put_back_what_both_changed()
    {
        Place(480, 480, 58);
        Place(505, 500, 64);
        var shop = At(Shop, 500, 490, 64);
        Run(s =>
        {
            s.TouchList(_world.Prefabs, p => p.Clone(), GridRect.Empty);
            _world.Prefabs.Add(shop);
            PrefabPlacer.Flatten(_world, Footprint(shop), 64, PrefabPlacer.PoiBlend, s, library: Library);
        });

        TakeDown();

        AssertLevel(Footprint(shop), 64);
        float steepest = Steepest(_world, Around(Footprint(shop), 60));
        Assert.True(steepest < NoStep, $"A step of {steepest} m");
        AssertBarePast(Footprint(shop));
    }

    [Fact]
    public void The_ground_of_an_older_poi_beside_a_generated_one_comes_back_as_it_was()
    {
        var shop = At(Shop, 440, 480, 62);
        Run(s =>
        {
            s.TouchList(_world.Prefabs, p => p.Clone(), GridRect.Empty);
            _world.Prefabs.Add(shop);
            PrefabPlacer.Flatten(_world, Footprint(shop), 62, PrefabPlacer.PoiBlend, s, library: Library);
        });
        var before = _world.Height.Data.ToArray();
        Place(480, 480, 67);
        Assert.NotEqual(before[474 + 500 * Size], _world.Height[474, 500]);

        TakeDown();

        Assert.Equal(before, _world.Height.Data);
    }

    [Fact]
    public void Ground_held_above_the_water_stays_dry()
    {
        var poi = Place(480, 480, 61);
        // As when a placed group that stood here handed its dry cells on to the POI.
        var dry = Enumerable.Range(470, 60).Select(z => new GroundRecord.GroundRun(6, z, 460, 80, [.. Enumerable.Range(0, 80).SelectMany(_ => new[] { 58, 0 })]));
        _pois[0].Ground = GroundRecord.AddWater(_pois[0].Ground, dry);
        Run(s => PrefabPlacer.Move(_world, Library, poi, new PrefabSpot(poi.Position.X, poi.Position.Y, poi.Position.Z, 1), true, s));

        TakeDown();

        int wet = 0;
        for (int z = 470; z < 530; z++)
            for (int x = 460; x < 540; x++)
            {
                if (_world.Water![x, z] == 0) continue;
                wet++;
                Assert.False(Footprint(poi).Contains(x, z));
            }
        Assert.True(wet > 0);
        _undo.Undo();
        Assert.DoesNotContain(_world.Water!.Data, w => w != 0);
    }

    [Fact]
    public void A_legacy_record_leaves_level_ground_and_no_step_either()
    {
        var poi = Place(480, 480, 61);
        using var bytes = new MemoryStream();
        using (var writer = new BinaryWriter(new DeflateStream(bytes, CompressionLevel.Optimal, leaveOpen: true)))
        {
            for (int z = 440; z < 560; z++)
            {
                writer.Write((byte)1);
                writer.Write(z);
                writer.Write(440);
                writer.Write(120);
                for (int x = 440; x < 560; x++) writer.Write((short)(_bare[x + z * Size] - _world.Height[x, z]));
            }
            writer.Write((byte)0);
        }
        _pois[0].Ground = bytes.ToArray();
        _pois[0].Prefabs = [];

        TakeDown();

        AssertLevel(Footprint(poi), 61);
        Assert.True(Steepest(_world, Around(Footprint(poi), 60)) < NoStep);
        AssertBarePast(Footprint(poi));
    }

    [Fact]
    public void Ground_that_a_newer_poi_was_built_on_stays_as_that_poi_left_it()
    {
        Place(480, 480, 61);
        var old = new TownOutskirts { Area = new(440, 440, 560, 560), Prefabs = _pois[0].Prefabs, Ground = _pois[0].Ground };
        var shop = At(Shop, 480, 484, 61);
        Run(s =>
        {
            s.TouchList(_world.Prefabs, p => p.Clone(), GridRect.Empty);
            _world.Prefabs.Add(shop);
        });
        Place(530, 484, 58);
        var newer = GroundRecord.ChangedHeights(_pois[1].Ground).ToList();
        Assert.Contains(newer, c => _bare[c.X + c.Z * Size] != _world.Height[c.X, c.Z] && c.X < 516 + PrefabPlacer.PoiBlend);
        // The new town stands far from both.
        var plan = new TownPlan { Township = Mixer.Townships.First(), Ground = 60, Replaced = [old] };
        plan.Tiles.Add(new TownTile(0, 0));
        plan.Removed.Add(_world.Prefabs[0]);
        _pois.RemoveAt(0);

        Run(s => TownGenerator.Apply(_world, Library, plan, s, wilderness: _pois));

        Assert.All(newer, c => Assert.Equal(c.After, _world.Height[c.X, c.Z]));
        AssertLevel(new GridRect(480, 484, 510, 518), 61);
    }

    [Fact]
    public void A_poi_that_only_the_edge_of_a_blend_reached_leaves_no_mound()
    {
        // The blend of the cabin changes one column of the shop's ground, to one height.
        var shop = At(Shop, 480 - 16 - 36, 482, 62);
        Run(s =>
        {
            s.TouchList(_world.Prefabs, p => p.Clone(), GridRect.Empty);
            _world.Prefabs.Add(shop);
            PrefabPlacer.Flatten(_world, Footprint(shop), 62, PrefabPlacer.PoiBlend, s, library: Library);
        });
        var before = _world.Height.Data.ToArray();
        Place(480, 480, 72);
        Assert.NotEqual(before[463 + 500 * Size], _world.Height[463, 500]);
        Assert.Equal(before[462 + 500 * Size], _world.Height[462, 500]);

        TakeDown();

        Assert.Equal(before, _world.Height.Data);
    }

    [Fact]
    public void An_older_poi_under_a_replaced_town_can_still_come_down_after_it()
    {
        // The wilderness POI stood first, then the outskirts of a town were built over it.
        Place(490, 470, 58);
        Place(480, 480, 61);
        var old = new TownOutskirts { Area = new(440, 440, 560, 560), Prefabs = _pois[1].Prefabs, Ground = _pois[1].Ground };
        var poi = _world.Prefabs[1];
        _pois.RemoveAt(1);
        Run(s => PrefabPlacer.Move(_world, Library, poi, new PrefabSpot(poi.Position.X, poi.Position.Y, poi.Position.Z, 1), true, s));
        var plan = new TownPlan { Township = Mixer.Townships.First(), Ground = 60, Replaced = [old] };
        plan.Tiles.Add(new TownTile(0, 0));

        Run(s => TownGenerator.Apply(_world, Library, plan, s, wilderness: _pois));

        AssertLevel(Footprint(poi), 61);
        float steepest = Steepest(_world, Around(Footprint(poi), 60));
        Assert.True(steepest < NoStep, $"A step of {steepest} m");

        TakeDown();

        AssertLevel(Footprint(poi), 61);
        steepest = Steepest(_world, Around(Footprint(poi), 110));
        Assert.True(steepest < NoStep, $"A step of {steepest} m after the older POI");
        Assert.Equal(poi, Assert.Single(_world.Prefabs));
    }

    private static readonly RwgMixer Mixer = RwgMixer.Parse(XDocument.Parse("<rwgmixer><township name=\"town\"/></rwgmixer>"), Size);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_prefab_that_goes_later_in_the_same_run_leaves_no_level_ground(bool otherTown)
    {
        Place(480, 480, 61);
        var (ground, cabin) = (_pois[0].Ground, _pois[0].Prefabs);
        var shop = At(Shop, 484, 484, 61);
        _world.Prefabs.Add(shop);
        TownSite Town(int cell, List<PlacedPrefab> prefabs, byte[] record) => new()
        {
            Township = "town", Cells = [[cell, 0]], Built = true, Outskirts = new() { Area = new(440, 440, 560, 560), Prefabs = prefabs, Ground = record },
        };
        // The shop is in the outskirts of the last town to go. The ground under it belongs to a wilderness POI or to another town.
        var settings = new GeneratorSettings();
        if (otherTown) settings.Sites.Add(Town(0, cabin, ground));
        else settings.PlacedWilderness.AddRange(_pois);
        settings.Sites.Add(Town(1, [PlacedPrefab.Of(shop)], []));
        var stages = new GeneratorStages(_world, settings, new(StampLibrary.Empty, Mixer, Library, BiomeTable.Vanilla));

        Run(s => stages.ReplanTowns(s));

        Assert.Empty(_world.Prefabs);
        Assert.Equal(_bare, _world.Height.Data);
    }

    [Fact]
    public void A_prefab_that_new_terrain_removes_leaves_no_level_ground_beside_the_area()
    {
        // New terrain in the first tile reaches to 384 m, over the edge of the shop.
        Place(390, 200, 61);
        _world.Prefabs.Add(At(Shop, 380, 203, 61));
        var settings = new GeneratorSettings();
        settings.PlacedWilderness.AddRange(_pois);
        var stages = new GeneratorStages(_world, settings, new(StampLibrary.Empty, Mixer, Library, BiomeTable.Vanilla));
        Assert.Equal(384, TerrainStage.RunRegion(new GridRect(0, 0, 1, 1), Size).X1);

        Run(s => stages.Terrain(s, area: new GridRect(0, 0, 1, 1)));

        Assert.Empty(_world.Prefabs);
        for (int z = 0; z < Size; z++)
            for (int x = 384; x < Size; x++) Assert.Equal(_bare[x + z * Size], _world.Height[x, z]);
    }
}
