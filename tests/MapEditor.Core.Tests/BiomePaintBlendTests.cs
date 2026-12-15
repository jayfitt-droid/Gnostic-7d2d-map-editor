using MapEditor.Core.Edit;
using MapEditor.Core.IO;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Tests;

public sealed class BiomePaintBlendTests
{
    private const int CellSize = 8;
    private const int Centre = 512;
    private const uint Snow = 0xFFFFFF;

    [Fact]
    public void Zero_blend_keeps_the_hard_edge_and_paints_under_a_subcell_brush()
    {
        var world = MakeWorld();
        var runner = new EditRunner(new UndoStack());
        var tip = new BrushTip(64, BrushShape.Square, RotationDegrees: 30);
        Assert.True(runner.Run(world, "Paint biome", session =>
        {
            LayerPaint.PaintBiome(world, Centre, Centre, tip, Snow, session, blend: 0, seed: 42);
            LayerPaint.PaintBiome(world, 1, 1, new BrushTip(2), Snow, session, blend: 0, seed: 42);
        }));

        var grid = world.Biomes!.Indices;
        for (int z = 0; z < grid.Height; z++)
            for (int x = 0; x < grid.Width; x++)
            {
                bool expected = (x == 0 && z == 0) || tip.Distance(Offset(x), Offset(z)) <= 1;
                Assert.Equal(expected, grid[x, z] == 1);
            }
    }

    [Theory]
    [InlineData(2f, 1f, 1f)]
    [InlineData(4f, 8f, 8f)]
    [InlineData(8f, 8f, 8f)]
    public void A_small_blended_brush_still_paints_where_it_is_clicked(float radius, float x, float z)
    {
        var world = MakeWorld();
        var runner = new EditRunner(new UndoStack());
        Assert.True(runner.Run(world, "Paint biome", session =>
            LayerPaint.PaintBiome(world, x, z, new BrushTip(radius), Snow, session, blend: 0.5f, seed: 42)));
        Assert.Contains((byte)1, world.Biomes!.Indices.Data);
    }

    [Theory]
    [InlineData(BrushShape.Circle, 0)]
    [InlineData(BrushShape.Square, 30)]
    public void Blended_rim_tapers_from_a_solid_core_and_stays_inside_the_tip(BrushShape shape, float rotation)
    {
        var world = MakeWorld();
        var runner = new EditRunner(new UndoStack());
        var tip = new BrushTip(320, shape, BrushFalloff.Hard, rotation);
        Assert.True(runner.Run(world, "Paint biome", session =>
            LayerPaint.PaintBiome(world, Centre, Centre, tip, Snow, session, blend: 0.5f, seed: 42)));

        var grid = world.Biomes!.Indices;
        var painted = new int[3];
        var total = new int[3];
        for (int z = 0; z < grid.Height; z++)
            for (int x = 0; x < grid.Width; x++)
            {
                float distance = tip.Distance(Offset(x), Offset(z));
                if (distance <= 0.5f) Assert.Equal(1, grid[x, z]);
                else if (distance >= 1) Assert.Equal(0, grid[x, z]);
                else
                {
                    int band = Math.Min(2, (int)((distance - 0.5f) * 6));
                    total[band]++;
                    if (grid[x, z] == 1) painted[band]++;
                }
            }

        double Share(int band) => (double)painted[band] / total[band];
        Assert.InRange(Share(0), 0.65, 0.99);
        Assert.InRange(Share(1), 0.3, 0.7);
        Assert.InRange(Share(2), 0.01, 0.25);
        Assert.True(Share(0) > Share(1) && Share(1) > Share(2));
    }

    [Fact]
    public void Overlapping_dabs_use_the_union_of_their_patches_and_undo_restores_the_layer()
    {
        const int left = Centre - 32, right = Centre + 32;
        var tip = new BrushTip(160);
        var world = MakeWorld();
        var undo = new UndoStack();
        var edits = new EditRunner(undo);
        var session = edits.Begin(world, "Paint biome");
        var original = (byte[])world.Biomes!.Indices.Data.Clone();
        byte[] first = SingleDab(left), second = SingleDab(right);

        for (int i = 0; i < 4; i++)
        {
            Assert.True(edits.Step(session, s => Dab(world, left, s)));
            Assert.True(edits.Step(session, s => Dab(world, right, s)));
        }

        var grid = world.Biomes.Indices;
        Assert.Equal(first.Zip(second, (a, b) => Math.Max(a, b)).ToArray(), grid.Data);
        Assert.True(edits.Commit(session));
        byte[] oneStroke = (byte[])grid.Data.Clone();
        Assert.True(edits.Run(world, "Paint biome", s => Dab(world, left, s, seed: 43)));
        Assert.Contains(grid.Data.Zip(oneStroke), pair => pair.First > pair.Second);
        Assert.NotNull(undo.Undo());
        Assert.Equal(oneStroke, grid.Data);
        Assert.NotNull(undo.Undo());
        Assert.Equal(original, grid.Data);

        byte[] SingleDab(int x)
        {
            var single = MakeWorld();
            var runner = new EditRunner(new UndoStack());
            Assert.True(runner.Run(single, "Paint biome", s => Dab(single, x, s)));
            return single.Biomes!.Indices.Data;
        }

        void Dab(World target, int x, EditSession s, int seed = 42) =>
            LayerPaint.PaintBiome(target, x, Centre, tip, Snow, s, blend: 0.75f, seed: seed);
    }

    [Fact]
    public void Blended_paint_refuses_a_passthrough_biome_map()
    {
        var world = MakeWorld();
        world.Biomes = null;
        var image = new RgbaImage(1, 1, [0, 64, 0, 255]);
        world.PassthroughImages[WorldFiles.Biomes] = image;
        var runner = new EditRunner(new UndoStack());
        Assert.NotNull(LayerPaint.CantPaintBiome(world, Snow));
        Assert.True(runner.Run(world, "Paint biome", session => Assert.True(
            LayerPaint.PaintBiome(world, Centre, Centre, new BrushTip(64), Snow, session, blend: 1, seed: 42).IsEmpty)));
        Assert.Null(world.Biomes);
        Assert.Same(image, world.PassthroughImages[WorldFiles.Biomes]);
    }

    private static float Offset(int cell) => (cell + 0.5f) * CellSize - Centre;

    private static World MakeWorld() => new()
    {
        Name = "Paint biome test",
        Size = Centre * 2,
        Height = new(Centre * 2, Centre * 2),
        Biomes = new(new Grid<byte>(Centre * 2 / CellSize, Centre * 2 / CellSize), [LayerPaint.DefaultBiome, Snow]),
    };
}
