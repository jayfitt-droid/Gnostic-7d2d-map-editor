using System.IO.Compression;
using MapEditor.Core.Edit;
using MapEditor.Core.Generate;
using MapEditor.Core.Model;

namespace MapEditor.Core.Tests;

public sealed class GroundRecordTests
{
    private const int Size = 66;

    private static World MakeWorld() => new()
    {
        Name = "Ground record",
        Size = Size,
        Height = new Grid<ushort>(Size, Size),
        Roads = new Grid<byte>(Size, Size),
    };

    /// <summary>The record without its compression: the deflate bytes may change with the runtime, the format may not.</summary>
    private static byte[] Inflate(byte[] ground)
    {
        using var output = new MemoryStream();
        using (var deflate = new DeflateStream(new MemoryStream(ground), CompressionMode.Decompress)) deflate.CopyTo(output);
        return output.ToArray();
    }

    [Fact]
    public void Capture_pins_current_bytes_and_road_runs_and_restores_the_grids()
    {
        var world = MakeWorld();
        var roads = world.Roads!;
        var runner = new EditRunner(new UndoStack());
        var area = new GridRect(62, 2, 66, 4);
        Assert.True(runner.Run(world, "Set up ground", session =>
        {
            session.Touch(world.Height, area);
            session.Touch(roads, area);
            world.Height[63, 2] = 40000;
            world.Height[64, 2] = 500;
            roads[64, 2] = 1;
        }));
        var heightsBefore = (ushort[])world.Height.Data.Clone();
        var roadsBefore = (byte[])roads.Data.Clone();

        byte[] ground = [];
        Assert.True(runner.Run(world, "Draw road", session =>
        {
            ground = GroundRecord.Capture(world, [area], () =>
            {
                session.Touch(world.Height, area);
                session.Touch(roads, area);
                world.Height[62, 2] = 250;
                world.Height[63, 2] = 1000;
                world.Height[65, 3] = 45000;
                roads[63, 2] = 2;
                roads[64, 2] = 2;
            });
        }));

        // Heights (kind 4): row 2 from x 62, two cells (0 to 250, 40000 to 1000); row 2 x 64, road only (500 to 500);
        // row 3 x 65 (0 to 45000). Roads (kind 5): row 2 x 63 (0 to 2); row 2 x 64 (1 to 2). Then the end byte.
        Assert.Equal("04020000003E000000020000000000FA00409CE80304020000004000000001000000F401F401040300000041000000010000000000C8AF"
            + "05020000003F00000001000000000205020000004000000001000000010200",
            Convert.ToHexString(Inflate(ground)));
        Assert.Equal([(2, 63, 1), (2, 64, 1)], GroundRecord.RoadRuns(ground));

        Assert.True(runner.Run(world, "Restore road", session => GroundRecord.Restore(world, ground, session)));
        Assert.Equal(heightsBefore, world.Height.Data);
        Assert.Equal(roadsBefore, roads.Data);
    }

    [Fact]
    public void HandOn_pins_rewritten_bytes()
    {
        var world = MakeWorld();
        var roads = world.Roads!;
        var runner = new EditRunner(new UndoStack());
        var cell = new GridRect(3, 4, 4, 5);
        byte[] older = [], newer = [];
        Assert.True(runner.Run(world, "Draw older road", session =>
        {
            older = GroundRecord.Capture(world, [cell], () =>
            {
                session.Touch(world.Height, cell);
                session.Touch(roads, cell);
                world.Height[3, 4] = 32000;
                roads[3, 4] = 2;
            });
        }));
        Assert.True(runner.Run(world, "Draw newer road", session =>
        {
            newer = GroundRecord.Capture(world, [cell], () =>
            {
                session.Touch(world.Height, cell);
                world.Height[3, 4] = 40000;
            });
        }));
        List<byte[]> records = [newer];

        var keep = GroundRecord.HandOn(world, [older], [records]);

        Assert.Equal(3 + 4 * Size, Assert.Single(keep));
        // The newer height run now starts from the ground before both (0 to 40000), and the older road change is added.
        Assert.Equal("040400000003000000010000000000409C05040000000300000001000000000200", Convert.ToHexString(Inflate(Assert.Single(records))));
    }

    [Fact]
    public void Legacy_runs_pin_road_spans_and_restore_the_grids()
    {
        var world = MakeWorld();
        var roads = world.Roads!;
        var runner = new EditRunner(new UndoStack());
        var area = new GridRect(2, 1, 6, 3);
        Assert.True(runner.Run(world, "Set up legacy ground", session =>
        {
            session.Touch(world.Height, area);
            session.Touch(roads, area);
            world.Height[2, 1] = 1000;
            world.Height[3, 1] = 200;
            world.Height[4, 2] = 100;
            roads[4, 2] = 2;
            roads[5, 2] = 1;
        }));
        using var bytes = new MemoryStream();
        using (var writer = new BinaryWriter(new DeflateStream(bytes, CompressionLevel.Optimal, leaveOpen: true)))
        {
            writer.Write((byte)1);
            writer.Write(1); // Z
            writer.Write(2); // X0
            writer.Write(2); // Count
            writer.Write((short)-300);
            writer.Write((short)-400);

            writer.Write((byte)3);
            writer.Write(2);
            writer.Write(4);
            writer.Write(1);
            writer.Write(60000);

            writer.Write((byte)2);
            writer.Write(2);
            writer.Write(4);
            writer.Write(2);
            writer.Write((byte)1);
            writer.Write((byte)0);

            writer.Write((byte)0);
        }
        byte[] ground = bytes.ToArray();

        Assert.Equal((2, 4, 2), Assert.Single(GroundRecord.RoadRuns(ground)));

        var expectedHeights = new ushort[Size * Size];
        expectedHeights[2 + Size] = 700;
        expectedHeights[4 + 2 * Size] = 60100;
        var expectedRoads = new byte[Size * Size];
        expectedRoads[4 + 2 * Size] = 1;
        Assert.True(runner.Run(world, "Restore legacy road", session => GroundRecord.Restore(world, ground, session)));
        Assert.Equal(expectedHeights, world.Height.Data);
        Assert.Equal(expectedRoads, roads.Data);
    }
}
