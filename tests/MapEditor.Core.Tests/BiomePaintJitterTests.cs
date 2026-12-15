using MapEditor.Core.Edit;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Tests;

public sealed class BiomePaintJitterTests
{
    private const int CellSize = 8;
    private const int Centre = 512;
    private const int Seed = 42;
    private const uint Snow = 0xFFFFFF;

    [Theory]
    [InlineData(0f)]
    [InlineData(0.4f)]
    public void Zero_jitter_matches_the_original_brush(float blend)
    {
        var tip = new BrushTip(224, BrushShape.Square, RotationDegrees: 30);
        var plain = Paint(tip, jitter: 0, blend).Grid;
        for (int z = 0; z < plain.Height; z++)
            for (int x = 0; x < plain.Width; x++)
            {
                float distance = tip.Distance(Metres(x) - Centre, Metres(z) - Centre);
                float innerEdge = 1 - blend;
                bool expected = distance <= 1 && (distance <= innerEdge ||
                    TerrainBrush.Falloff((distance - innerEdge) / blend) > BiomeBlend.PatchValue(x, z, Seed));
                Assert.Equal(expected, plain[x, z] == 1);
            }

        Assert.NotEqual(plain.Data, Paint(tip, jitter: 1, blend).Grid.Data);
    }

    [Theory]
    [InlineData(BrushShape.Circle, 0f)]
    [InlineData(BrushShape.Square, 30f)]
    public void Jitter_moves_the_edge_in_and_out_and_keeps_a_solid_core(BrushShape shape, float rotation)
    {
        var tip = new BrushTip(320, shape, RotationDegrees: rotation);
        var (plain, plainBounds) = Paint(tip, jitter: 0);
        var (jittered, bounds) = Paint(tip, jitter: 1);
        bool movedOut = false, movedIn = false, outsidePlainBounds = false;
        for (int z = 0; z < jittered.Height; z++)
            for (int x = 0; x < jittered.Width; x++)
            {
                bool painted = jittered[x, z] == 1;
                if (tip.Distance(Metres(x) - Centre, Metres(z) - Centre) <= 0.42f) Assert.True(painted);
                if (painted)
                {
                    Assert.True(bounds.Contains(Metres(x), Metres(z)));
                    movedOut |= plain[x, z] == 0;
                    outsidePlainBounds |= !plainBounds.Contains(Metres(x), Metres(z));
                }
                else
                {
                    movedIn |= plain[x, z] == 1;
                }
            }

        Assert.True(movedIn);
        Assert.True(movedOut);
        if (shape == BrushShape.Circle) Assert.True(outsidePlainBounds);
        AssertNoHoles(jittered);
        Assert.Equal(jittered.Data, Paint(tip, jitter: 2).Grid.Data);
        Assert.Equal(plain.Data, Paint(tip, jitter: -1).Grid.Data);
    }

    [Fact]
    public void Overlapping_dabs_share_the_map_edge_and_undo_and_rollback_restore_the_layer()
    {
        const int mid = Centre + CellSize / 2, left = mid - 48, right = mid + 48;
        var tip = new BrushTip(192);
        var first = Paint(tip, jitter: 1, cx: left).Grid;
        var second = Paint(tip, jitter: 1, cx: right).Grid;
        Assert.Equal(first.Data, Paint(tip, jitter: 1, cx: left, seed: Seed + 1).Grid.Data);

        // The centres are equidistant from this column, so both dabs must use the same threshold there.
        int column = mid / CellSize;
        var hardEdge = Paint(tip, jitter: 0, cx: left).Grid;
        var bisector = Enumerable.Range(0, first.Height).Select(z => first[column, z]).ToArray();
        Assert.Equal(bisector, Enumerable.Range(0, second.Height).Select(z => second[column, z]).ToArray());
        Assert.NotEqual(bisector, Enumerable.Range(0, hardEdge.Height).Select(z => hardEdge[column, z]).ToArray());

        var world = MakeWorld();
        var undo = new UndoStack();
        var edits = new EditRunner(undo);
        var session = edits.Begin(world, "Paint biome");
        Assert.True(edits.Step(session, s => Dab(left, s)));
        Assert.True(edits.Step(session, s => Dab(right, s)));
        Assert.True(edits.Commit(session));
        var grid = world.Biomes!.Indices;
        Assert.Equal(first.Data.Zip(second.Data, (a, b) => Math.Max(a, b)).ToArray(), grid.Data);
        AssertNoHoles(grid);
        Assert.NotNull(undo.Undo());
        Assert.All(grid.Data, cell => Assert.Equal(0, cell));

        Assert.False(edits.Run(world, "Paint biome", s =>
        {
            Dab(left, s);
            throw new OperationCanceledException();
        }));
        Assert.All(grid.Data, cell => Assert.Equal(0, cell));

        void Dab(int x, EditSession s) => LayerPaint.PaintBiome(world, x, Centre, tip, Snow, s, jitter: 1);
    }

    [Fact]
    public void Blend_fades_inward_from_the_wavy_edge_and_the_cursor_cell_stays_solid()
    {
        var tip = new BrushTip(320);
        var hard = Paint(tip, jitter: 0).Grid;
        var jittered = Paint(tip, jitter: 1).Grid;
        var mixed = Paint(tip, jitter: 1, blend: 0.1f).Grid;
        bool outwardPatch = false, inwardPatch = false;
        for (int z = 0; z < mixed.Height; z++)
            for (int x = 0; x < mixed.Width; x++)
            {
                Assert.True(mixed[x, z] <= jittered[x, z]);
                if (tip.Distance(Metres(x) - Centre, Metres(z) - Centre) <= 0.32f) Assert.Equal(1, mixed[x, z]);
                outwardPatch |= hard[x, z] == 0 && mixed[x, z] == 1;
                inwardPatch |= hard[x, z] == 1 && jittered[x, z] == 1 && mixed[x, z] == 0;
            }

        Assert.True(outwardPatch);
        Assert.True(inwardPatch);
        var smallestWavyTip = Paint(new BrushTip(CellSize), jitter: 1, blend: 1).Grid;
        Assert.Equal(1, smallestWavyTip[Centre / CellSize, Centre / CellSize]);
    }

    [Fact]
    public void Subcell_tips_ignore_jitter_while_larger_tips_use_it_only_for_biomes()
    {
        var subcellTip = new BrushTip(CellSize - 1);
        var small = Paint(subcellTip, jitter: 1, blend: 1).Grid;
        Assert.Equal(Paint(subcellTip, jitter: 0).Grid.Data, small.Data);
        Assert.Equal(1, small[Centre / CellSize, Centre / CellSize]);

        var tip = new BrushTip(160, BrushShape.Square, RotationDegrees: 30);
        var world = MakeWorld();
        var runner = new EditRunner(new UndoStack());
        Assert.True(runner.Run(world, "Paint biome and radiation", s =>
        {
            LayerPaint.PaintBiome(world, Centre, Centre, tip, Snow, s, jitter: 1);
            LayerPaint.PaintRadiation(world, Centre, Centre, tip, erase: false, s);
        }));
        Assert.NotEqual(Paint(tip, jitter: 0).Grid.Data, world.Biomes!.Indices.Data);

        var radiation = world.Radiation!;
        const int radiationCellSize = 32;
        for (int z = 0; z < radiation.Height; z++)
            for (int x = 0; x < radiation.Width; x++)
            {
                float dx = (x + 0.5f) * radiationCellSize - Centre;
                float dz = (z + 0.5f) * radiationCellSize - Centre;
                byte expected = tip.Distance(dx, dz) <= 1 ? LayerPaint.RadiationOn : (byte)0;
                Assert.Equal(expected, radiation[x, z]);
            }
    }

    private static (Grid<byte> Grid, GridRect Bounds) Paint(BrushTip tip, float jitter, float blend = 0,
        int cx = Centre, int seed = Seed)
    {
        var world = MakeWorld();
        var bounds = GridRect.Empty;
        Assert.True(new EditRunner(new UndoStack()).Run(world, "Paint biome", s =>
            bounds = LayerPaint.PaintBiome(world, cx, Centre, tip, Snow, s, blend, seed, jitter)));
        return (world.Biomes!.Indices, bounds);
    }

    private static void AssertNoHoles(Grid<byte> grid)
    {
        var reached = new HashSet<(int X, int Z)> { (0, 0) };
        var queue = new Queue<(int X, int Z)>(reached);
        (int X, int Z)[] neighbours = [(1, 0), (-1, 0), (0, 1), (0, -1)];
        int outside = grid.Data.Count(cell => cell == 0);
        while (queue.TryDequeue(out var cell))
            foreach (var (dx, dz) in neighbours)
            {
                int x = cell.X + dx, z = cell.Z + dz;
                if (grid.Contains(x, z) && grid[x, z] == 0 && reached.Add((x, z))) queue.Enqueue((x, z));
            }
        Assert.Equal(outside, reached.Count);
    }

    private static int Metres(int cell) => cell * CellSize + CellSize / 2;

    private static World MakeWorld() => new()
    {
        Name = "Biome jitter test",
        Size = Centre * 2,
        Height = new(Centre * 2, Centre * 2),
        Biomes = LayerPaint.NewBiomeLayer(Centre * 2),
    };
}
