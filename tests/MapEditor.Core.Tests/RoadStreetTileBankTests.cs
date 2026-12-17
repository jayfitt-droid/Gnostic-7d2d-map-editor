using System.Numerics;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Tests;

public sealed class RoadStreetTileBankTests
{
    private const int Size = 512, RoadX = 64, TileEdge = 88, SampleZ = 190;
    private const int RoadLevel = 106, TileLevel = 124;
    private static readonly List<Vector2> Line = [new(RoadX, 40), new(RoadX, 360)];
    private static readonly RoadPath Road = new(Line, RoadType.Gravel, 4.5f);
    private static readonly PrefabInfo Street = new("rwg_tile_test", "RWGTiles", new Int3(150, 22, 150),
        0, 0, 0, ["streettile"], null);
    private static readonly PrefabInfo Poi = Street with { Name = "house_test" };
    private static readonly PrefabLibrary Library = PrefabLibrary.Of([Street, Poi]);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_road_bank_meets_a_street_tile_without_a_cliff(bool indexed)
    {
        var world = MakeWorld(Street);
        var original = world.Height.Data.ToArray();
        var undo = new UndoStack();
        Draw(world, indexed, undo);

        Assert.Equal((float)TileLevel, Height(world, TileEdge), 2);
        float edgeStep = Height(world, TileEdge) - Height(world, TileEdge - 1);
        Assert.True(MathF.Abs(edgeStep) < 1.5f, $"Street tile edge step: {edgeStep:F2} m");
        int shoulder = RoadX + (int)Road.Radius;
        Assert.Equal((float)RoadLevel, Height(world, shoulder), 2);
        for (int x = shoulder + 1; x <= TileEdge; x++)
            Assert.InRange(Height(world, x) - Height(world, x - 1), 0, 2);

        undo.Undo();
        Assert.Equal(original, world.Height.Data);
        Assert.Null(world.Roads);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_narrow_gap_to_a_street_tile_slopes_with_no_step_at_the_edge(bool indexed)
    {
        const int edge = RoadX + 8;
        var world = MakeWorld(Street, edge);
        Draw(world, indexed, new UndoStack());

        Assert.Equal((float)TileLevel, Height(world, edge), 2);
        // The gap is too narrow for a gentle slope, but the tile edge must not be steeper than the slope itself.
        float edgeStep = Height(world, edge) - Height(world, edge - 1), steepest = 0;
        for (int x = RoadX + (int)Road.Radius + 1; x < edge; x++)
        {
            float step = Height(world, x) - Height(world, x - 1);
            Assert.True(step >= 0, $"Bank goes down at x = {x}");
            steepest = MathF.Max(steepest, step);
        }
        Assert.InRange(edgeStep, 0, steepest);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_non_street_prefab_still_cuts_off_the_bank(bool indexed)
    {
        var world = MakeWorld(Poi);
        var bare = MakeWorld(Poi, keepPrefab: false);
        Draw(world, indexed, new UndoStack());
        Draw(bare, indexed, new UndoStack());

        Assert.Equal(bare.Height[TileEdge - 1, SampleZ], world.Height[TileEdge - 1, SampleZ]);
        Assert.Equal((float)TileLevel, Height(world, TileEdge), 2);
        Assert.True(Height(world, TileEdge) - Height(world, TileEdge - 1) > 5);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_distant_street_tile_does_not_change_road_grading(bool indexed)
    {
        var world = MakeWorld(Street, edge: 130);
        var bare = MakeWorld(Street, edge: 130, keepPrefab: false);
        Draw(world, indexed, new UndoStack());
        Draw(bare, indexed, new UndoStack());

        Assert.Equal(bare.Height.Data, world.Height.Data);
        Assert.Equal(bare.Roads!.Data, world.Roads!.Data);
    }

    private static float Height(World world, int x) => World.HeightToMetres(world.Height[x, SampleZ]);

    private static World MakeWorld(PrefabInfo info, int edge = TileEdge, bool keepPrefab = true)
    {
        var world = new World { Name = "Town bank", Size = Size, Height = new Grid<ushort>(Size, Size) };
        world.Height.BeforeChange(new GridRect(0, 0, Size, Size));
        for (int z = 0; z < Size; z++)
            for (int x = 0; x < Size; x++)
                world.Height[x, z] = TerrainBrush.ToRaw(RoadLevel + Math.Clamp((x - RoadX) * 0.7f, -6, 24));

        Assert.True(new EditRunner(new UndoStack()).Run(world, "Place tile", session =>
        {
            var prefab = PrefabPlacer.Place(world, info,
                new(world.GridToWorld(edge), PrefabPlacer.PrefabY(info, TileLevel), world.GridToWorld(115), 0),
                flatten: true, session);
            if (!keepPrefab) world.Prefabs.Remove(prefab);
        }));
        return world;
    }

    private static void Draw(World world, bool indexed, UndoStack undo)
    {
        float[] profile = [RoadLevel, RoadLevel];
        Assert.True(new EditRunner(undo).Run(world, "Road", session =>
        {
            if (indexed)
                RoadOp.Draw(world, Road, Line, profile, session, library: null, cellEdits: null,
                    prefabIndex: new RoadOp.PrefabFootprintIndex(world, Library));
            else
                RoadOp.Draw(world, Road, Line, profile, session, Library);
        }));
    }
}
