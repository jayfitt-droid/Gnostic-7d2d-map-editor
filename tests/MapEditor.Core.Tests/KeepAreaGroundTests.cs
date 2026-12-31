using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;
using MapEditor.Core.Outskirts;

namespace MapEditor.Core.Tests;

/// <summary>New ground, erosion and biomes round the Keep areas, and that nothing of it goes into them (#1006).</summary>
/// <remarks>The world is smaller than the one of <see cref="KeepAreaBuildTests"/>, as erosion of the whole map takes most of the time here (#1079).</remarks>
public sealed class KeepAreaGroundTests() : KeepAreaBuildBase(1536)
{
    /// <summary>Over the coast, the biome border and open ground.</summary>
    private static readonly GridRect[] Three = [new(200, 1100, 640, 1400), new(850, 800, 1250, 1250), new(1000, 200, 1300, 550)];

    [Theory]
    [InlineData(TerrainBiomeMode.AllBiomes, false)]
    [InlineData(TerrainBiomeMode.OneBiome, false)]
    [InlineData(TerrainBiomeMode.ByHeight, false)]
    [InlineData(TerrainBiomeMode.CurrentLayout, false)]
    [InlineData(TerrainBiomeMode.AllBiomes, true)]
    [InlineData(TerrainBiomeMode.ByHeight, true)]
    public void New_ground_and_its_biomes_stay_out(TerrainBiomeMode mode, bool inArea)
    {
        _settings.BiomeMode = mode;
        _settings.OneBiomeColor = BiomeLayout.SnowColor;
        _settings.BiomeBlendWidth = 48;
        _settings.Terrain.Erosion = new(Enabled: true, Strength: 1);
        // Only the mountains paint their biome then, over the edge of their tile.
        bool byStamp = mode == TerrainBiomeMode.CurrentLayout || mode == TerrainBiomeMode.AllBiomes && inArea;
        if (byStamp) _settings.Terrain.Weights = new(0, 0, 1);
        AssertKeepsOut(Three, s => _stages.Terrain(s, area: inArea ? new GridRect(2, 1, 5, 5) : null), c => c.Height > 100_000 && c.Biomes > (byStamp ? 50 : 1000));
    }

    [Theory]
    [InlineData(0.1)]
    [InlineData(0.6)]
    [InlineData(0.95)]
    public void New_ground_cancelled_partway_puts_everything_back(double share)
    {
        _settings.Terrain.Erosion = new(Enabled: true);
        Keep(Three);
        var before = Take();
        using var cancel = new CancellationTokenSource();
        Assert.False(_edits.Run(_world, "Test", s => _stages.Terrain(s, progress: new StopAt(share, cancel), cancel: cancel.Token)));
        Assert.IsAssignableFrom<OperationCanceledException>(_error);
        AssertSame(before, Take());
    }

    /// <summary>The mountains of the first run painted their biome. A run with the area leaves it there, and one without puts the old biome back.</summary>
    [Fact]
    public void The_mountain_paint_in_an_area_can_still_be_put_back_later()
    {
        _settings.BiomeMode = TerrainBiomeMode.CurrentLayout;
        _settings.BiomeBlendWidth = 0;
        byte[] layout = [.. _world.Biomes!.Indices.Data];
        // The forest tiles have mountains only.
        _settings.Terrain.Weights = new(0, 0, 1);
        Run(s => _stages.Terrain(s));
        var painted = _settings.BiomeMask!.Entries.ToDictionary(e => e.Key, e => e.Value);
        Keep(new GridRect(500, 700, 1400, 1400));
        var kept = Region().BiomeCells(_world.Biomes.Indices);
        var inside = painted.Keys.Where(i => kept[i] && layout[i] != _world.Biomes.Indices.Data[i]).ToList();
        Assert.True(inside.Count > 20, $"{inside.Count} painted cells inside.");

        _settings.Terrain.Weights = new(1, 0, 0);
        _settings.Terrain.Seed = 6;
        Run(s => _stages.Terrain(s));
        Assert.All(inside, i => Assert.Equal(painted[i].Set, _world.Biomes.Indices.Data[i]));
        Assert.All(inside, i => Assert.Equal(painted[i], _settings.BiomeMask!.Entries.Single(e => e.Key == i).Value));

        Keep();
        Run(s => _stages.Terrain(s));
        Assert.Equal(layout, _world.Biomes.Indices.Data);
    }

    [Fact]
    public void A_terrain_tile_mostly_in_an_area_keeps_its_plan()
    {
        int tiles = Size / TerrainStage.TileSize;
        _settings.TerrainPlan = [.. Enumerable.Repeat(TerrainType.Mountains, tiles * tiles)];
        _settings.Terrain.Weights = new(1, 0, 0);
        // Tile 2, 4 whole, tile 3, 4 for more than half, and tile 4, 4 for less.
        Keep(new GridRect(512, 1024, 968, 1280), new GridRect(1024, 1024, 1128, 1280));
        Run(s => _stages.Terrain(s));
        Assert.Equal([2 + 4 * tiles, 3 + 4 * tiles], Enumerable.Range(0, tiles * tiles).Where(i => _settings.TerrainPlan![i] == TerrainType.Mountains));
    }

    /// <summary>
    /// The game folder no longer has this POI. Only its east half lies in the area, so without the size saved in the project it is one
    /// cell outside.
    /// </summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public void New_ground_keeps_a_missing_poi_that_reaches_into_an_area(bool saved, bool ofStage)
    {
        var poi = new PrefabInstance { Name = "mod_cabin", Position = new(_world.GridToWorld(818), 47, _world.GridToWorld(1000)) };
        _world.Prefabs.Add(poi);
        if (ofStage) _settings.PlacedWilderness.Add(new() { Name = poi.Name, X = poi.Position.X, Z = poi.Position.Z, Drawn = true, Prefabs = [PlacedPrefab.Of(poi)] });
        StoredPrefabInfo[] facts = saved ? [new(poi.Name, new(64, 20, 64), -1, 0, [], 1, true, false, false)] : [];
        var stages = new GeneratorStages(_world, _settings, _data with { StoredPrefabs = facts }, _bridges, tunnels: _tunnels);
        Keep(new GridRect(848, 800, 1248, 1248));
        ushort[] before = [.. _world.Height.Data];
        var asked = stages.WhatTerrainClears(_library, null);
        Assert.Equal(!saved, ofStage ? asked.HasWild : asked.HasOther);

        Run(s => stages.Terrain(s));
        Assert.Equal(saved, _world.Prefabs.Contains(poi));
        int changed = Enumerable.Range(1000, 64).Sum(z => Enumerable.Range(818, 64).Count(x => before[x + z * Size] != _world.Height[x, z]));
        Assert.Equal(saved, changed == 0);
    }

    /// <summary>Erosion that stopped dead at the edge would leave a step there on this steep ground.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Erosion_stays_out_and_leaves_no_step_at_the_edge(bool wholeMap)
    {
        for (int z = 0; z < Size; z++)
            for (int x = 600; x < Size; x++) _world.Height[x, z] = World.MetresToHeight(60 + 1.1f * Math.Abs(x % 80 - 40) + z % 3 * 0.3f);
        Keep(new GridRect(750, 750, 1350, 1350));
        var region = Region();
        var before = Take();
        async Task Erode() => Assert.True(wholeMap
            ? await Erosion.RunWholeMapAsync(_edits, _world, _library, new(1), _settings, stamps: _data.Stamps, bridges: _bridges, cancel: Cancel) is { IsEmpty: false }
            : _edits.Run(_world, "Test", s => Erosion.Run(_world, _library, new(1), s, -1, groupSites: false, kept: region, cancel: Cancel)), _error?.ToString());

        Keep();
        if (wholeMap) await Erode();
        else Run(s => Erosion.Run(_world, _library, new(1), s, cancel: Cancel));
        Assert.True(Changes(region, before, []).Height > 100_000);
        var free = Take();
        _undo.Undo();
        _undo.Undo();

        await Erode();
        Assert.Equal((0, 0, 0, 0, 0), Changes(region, before, []));
        // The share of the old ground changes by this much a metre at most, where it is halfway.
        float steepest = 1.6f / (TerrainStage.Feather - (wholeMap ? StandingGround.TailLength : 0));
        for (int z = 550; z < 1500; z++)
            for (int x = 550; x < 1500; x++)
            {
                int i = x + z * Size;
                float share = region.ShareNear(x, z, TerrainStage.Feather, wholeMap ? StandingGround.TailLength : 0);
                if (share == 1) Assert.True(before.Height[i] == _world.Height.Data[i], $"The ground changed at {x}, {z}.");
                else if (share == 0) Assert.True(free.Height[i] == _world.Height.Data[i], $"The ground is not as without the area at {x}, {z}.");
                foreach (int j in new[] { i + 1, i + Size })
                    Assert.True(Math.Abs(_world.Height.Data[i] - _world.Height.Data[j])
                        <= Math.Max(Math.Abs(before.Height[i] - before.Height[j]), Math.Abs(free.Height[i] - free.Height[j])) + 4 + Math.Abs(free.Height[i] - before.Height[i]) * steepest, $"There is a step at {x}, {z}: {before.Height[i]} {before.Height[j]} without {free.Height[i]} {free.Height[j]} now {_world.Height.Data[i]} {_world.Height.Data[j]}.");
            }
        var after = Take();
        _undo.Undo();
        AssertSame(before, Take());
        _undo.Redo();
        AssertSame(after, Take());
    }

    [Fact]
    public async Task Whole_map_erosion_leaves_the_tails_of_cut_roads_and_a_cancelled_one_puts_everything_back()
    {
        Run(s => _stages.ReplanTowns(s));
        Run(s => _stages.Towns(s));
        Run(s => _stages.Highways(s));
        // On a road, away from the towns.
        var road = _settings.PlacedRoads.SelectMany(r => r.Points).First(p => _world.Prefabs.All(q => Geometry.Distance(PrefabPlacer.Footprint(_world, q, _library), new(p[0], p[1])) > 120));
        Keep(new GridRect((int)road[0] - 60, (int)road[1] - 60, (int)road[0] + 60, (int)road[1] + 60));
        Run(s => _stages.Remove(GeneratorStage.Highways, s));
        var tails = _settings.PlacedRoads.Where(r => r.Tail is { Length: > 0 }).SelectMany(r => GroundRecord.ChangedCells(r.Tail!)).ToList();
        Assert.NotEmpty(tails);
        var before = Take();

        using var cancel = new CancellationTokenSource();
        Assert.Null(await Erosion.RunWholeMapAsync(_edits, _world, _library, new(1), _settings, new StopAt(0.9, cancel), cancel.Token));
        AssertSame(before, Take());

        Assert.False(Assert.IsType<GridRect>(await Erosion.RunWholeMapAsync(_edits, _world, _library, new(1), _settings, cancel: Cancel)).IsEmpty);
        Assert.All(tails, r =>
        {
            for (int z = r.Z0; z < r.Z1; z++)
                Assert.True(before.Height.AsSpan(r.X0 + z * Size, r.X1 - r.X0).SequenceEqual(_world.Height.Row(z)[r.X0..r.X1]));
        });
    }

    [Theory]
    [InlineData(TerrainBiomeMode.AllBiomes, false)]
    [InlineData(TerrainBiomeMode.AllBiomes, true)]
    [InlineData(TerrainBiomeMode.OneBiome, false)]
    [InlineData(TerrainBiomeMode.OneBiome, true)]
    [InlineData(TerrainBiomeMode.ByHeight, false)]
    [InlineData(TerrainBiomeMode.ByHeight, true)]
    public void Repainted_biomes_stay_out(TerrainBiomeMode mode, bool underTowns)
    {
        Run(s => _stages.ReplanTowns(s));
        Run(s => _stages.Towns(s));
        _settings.BiomeMode = mode;
        _settings.OneBiomeColor = BiomeLayout.SnowColor;
        _settings.BiomeBlendWidth = 48;
        _settings.RepaintUnderTowns = underTowns;
        // The working copy of the caller, with a cell in an area and one outside.
        var mask = new BiomeMaskRecord();
        int across = Size / Biome;
        int inside = 1100 / Biome + 900 / Biome * across, outside = 1480 / Biome + 700 / Biome * across;
        mask.AddEntry(inside, 1, 0);
        mask.AddEntry(outside, 1, 0);

        AssertKeepsOut(Three, s =>
        {
            var copy = mask.Clone();
            _stages.RepaintBiomes(s, copy);
            if (_settings.KeepAreas.Count > 0) Assert.Contains(inside, copy.Cells);
            Assert.DoesNotContain(outside, copy.Cells);
        }, c => c.Biomes > 1000);
    }

    /// <summary>The new biome comes up to the area in patches and not in a straight line, also when it is the only one.</summary>
    [Theory]
    [InlineData(TerrainBiomeMode.OneBiome, true)]
    [InlineData(TerrainBiomeMode.OneBiome, false)]
    [InlineData(TerrainBiomeMode.AllBiomes, false)]
    public void The_biome_blend_mixes_up_to_the_edge(TerrainBiomeMode mode, bool terrain)
    {
        _settings.BiomeMode = mode;
        _settings.OneBiomeColor = BiomeLayout.SnowColor;
        _settings.EnsureBiomeLayout(BiomeTable.Vanilla).Shares = [new("snow", BiomeLayout.SnowColor, 1)];
        _settings.BiomeBlendWidth = 64;
        Keep(new GridRect(704, 704, 1304, 1304));
        Run(s =>
        {
            if (terrain) _stages.Terrain(s);
            else _stages.RepaintBiomes(s);
        });
        byte snow = (byte)_world.Biomes!.Palette.IndexOf(BiomeLayout.SnowColor);
        int old = 0, rows = 0;
        for (int z = 704 / Biome; z < 1304 / Biome; z++, rows++)
            for (int x = 1304 / Biome; x < 1368 / Biome; x++)
                if (_world.Biomes.Indices[x, z] != snow) old++;
        Assert.InRange(old, rows / 2, rows * 6);
    }

    /// <summary>A world from an old project or another tool can lack any of these maps, and the plans of the stages.</summary>
    [Fact]
    public async Task A_world_without_water_biomes_roads_or_radiation_keeps_its_areas_too()
    {
        var biomes = _world.Biomes;
        (_world.Water, _world.Biomes, _world.Roads, _world.Radiation) = (null, null, null, null);
        (_settings.TerrainPlan, _settings.GeneratedLand, _settings.Biomes) = (null, null, null);
        _settings.BiomeMode = TerrainBiomeMode.CurrentLayout;
        Keep(Three);
        var region = Region();
        ushort[] before = [.. _world.Height.Data];
        void Same()
        {
            for (int z = 0; z < Size; z++)
                for (int x = 0; x < Size; x++)
                    if (region.Contains(x, z) && before[x + z * Size] != _world.Height[x, z]) Assert.Fail($"The ground changed at {x}, {z}.");
        }
        foreach (Action<EditSession> stage in new Action<EditSession>[] { s => _stages.Towns(s), s => _stages.Features(s), s => _stages.Wilderness(s), s => _stages.Spawns(s) })
        {
            Run(stage);
            Same();
        }
        Assert.NotNull(await Erosion.RunWholeMapAsync(_edits, _world, _library, new(1), _settings, stamps: _data.Stamps, bridges: _bridges, cancel: Cancel));
        Same();
        // New terrain needs the biome map.
        _world.Biomes = biomes;
        (_world.Water, _settings.TerrainPlan) = (null, null);
        Run(s => _stages.Terrain(s));
        Same();
        Assert.False(before.AsSpan().SequenceEqual(_world.Height.Data));
    }
}
