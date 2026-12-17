using System.Numerics;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Tests;

public sealed class RoadStreetTileEasingTests
{
    private const int Size = 512, RoadX = 64, TileEdge = 81, StepZ = 190;

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Easing_keeps_the_bank_at_a_street_tile_edge_only(bool street)
    {
        var tile = new PrefabInfo(street ? "rwg_tile_test" : "house_test", "", new Int3(150, 22, 150),
            0, 0, 0, street ? ["streettile"] : [], null);
        var library = PrefabLibrary.Of([tile]);
        var world = new World
        {
            Name = "Town edge",
            Size = Size,
            Height = new Grid<ushort>(Size, Size),
            Roads = new Grid<byte>(Size, Size),
        };
        var undo = new UndoStack();
        var edits = new EditRunner(undo);
        Assert.True(edits.Run(world, "Set up the road and its bank", session =>
        {
            var area = new GridRect(0, 0, Size, Size);
            session.Touch(world.Height, area);
            session.Touch(world.Roads, area);
            for (int z = 0; z < Size; z++)
                for (int x = 0; x < Size; x++)
                {
                    float road = z < StepZ ? 100 : 104;
                    float bank = Math.Clamp((x - RoadX - 4) / (float)(TileEdge - 1 - RoadX - 4), 0, 1);
                    world.Height[x, z] = TerrainBrush.ToRaw(road + (119 - road) * bank);
                    if (Math.Abs(x - RoadX) <= 4 && z is >= 40 and < 360)
                        world.Roads[x, z] = (byte)RoadType.Gravel;
                }
            PrefabPlacer.Place(world, tile,
                new(world.GridToWorld(TileEdge), PrefabPlacer.PrefabY(tile, 119), world.GridToWorld(115), 0),
                flatten: false, session);
        }));

        var original = world.Height.Data.ToArray();
        Vector2[] line = [new(RoadX + 0.5f, 40), new(RoadX + 0.5f, 360)];
        Assert.True(edits.Run(world, "Ease the road", session => RoadSteps.Ease(world, line, 4.5f, library, session)));

        float edgeStep = Height(TileEdge, StepZ) - Height(TileEdge - 1, StepZ);
        if (street)
        {
            Assert.True(MathF.Abs(edgeStep) < 1.5f, $"Street tile edge step: {edgeStep:F2} m");
            for (int z = StepZ - 24; z <= StepZ + 24; z++)
                Assert.Equal(original[TileEdge - 1 + z * Size], world.Height[TileEdge - 1, z]);
        }
        else
        {
            Assert.True(edgeStep > 1.5f, $"POI edge step: {edgeStep:F2} m");
        }

        for (int z = StepZ - 8; z < StepZ + 8; z++)
            Assert.InRange(MathF.Abs(Height(RoadX, z + 1) - Height(RoadX, z)), 0, 0.5f);

        undo.Undo();
        Assert.Equal(original, world.Height.Data);

        float Height(int x, int z) => World.HeightToMetres(world.Height[x, z]);
    }
}
