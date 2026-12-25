using System.IO.Compression;
using MapEditor.Core.Edit;
using MapEditor.Core.Generate;

namespace MapEditor.Core.Tests;

public sealed class GroundRecordTests
{
    private const int Size = 66;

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
        var world = TestWorlds.Flat(Size, metres: 0, roads: true, name: "Ground record");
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
    public void WithoutHeights_pins_heights_to_the_ground_now_and_keeps_road_runs_in_order()
    {
        using var bytes = new MemoryStream();
        using (var deflate = new DeflateStream(bytes, CompressionLevel.Optimal, leaveOpen: true))
        {
            deflate.Write(Convert.FromHexString(
                "01020000003E00000001000000D4FE"        // Legacy short height delta
                + "02020000003F0000000100000001"        // Legacy road value
                + "0302000000400000000100000060EA0000"  // Legacy int height delta
                + "04020000004000000001000000F4010000"  // Current height before/after
                + "05020000004000000001000000010200")); // Current road before/after and end
        }
        var ground = bytes.ToArray();
        var world = TestWorlds.Blank(Size);
        world.Height[64, 2] = 0x1234;

        var stripped = GroundRecord.WithoutHeights(world, ground);

        // The legacy height deltas go; the current height entry keeps its place with before and after both 0x1234.
        Assert.NotSame(ground, stripped);
        Assert.Equal("02020000003F0000000100000001" + "040200000040000000010000003412" + "3412"
            + "05020000004000000001000000010200", Convert.ToHexString(Inflate(stripped)));
        Assert.Equal([(2, 63, 1), (2, 64, 1)], GroundRecord.RoadRuns(stripped));
        Assert.Empty(GroundRecord.WithoutHeights(world, []));
    }

    [Fact]
    public void PinHeights_stops_picked_cells_from_restoring_old_and_current_height_runs()
    {
        using var bytes = new MemoryStream();
        using (var deflate = new DeflateStream(bytes, CompressionLevel.Optimal, leaveOpen: true))
        {
            deflate.Write(Convert.FromHexString(
                "01020000000A000000020000000A000A00"            // Legacy short height deltas, 10 each
                + "03030000000A000000020000001400000014000000"  // Legacy int height deltas, 20 each
                + "04040000000A00000002000000F401E803F401E803"  // Current heights, 500 before and 1000 after
                + "00"));
        }
        var world = TestWorlds.Blank(Size);
        for (int z = 2; z <= 4; z++) world.Height.Row(z)[10..12].Fill(1000);

        var pinned = GroundRecord.PinHeights(world, bytes.ToArray(), (x, _) => x == 10);
        Assert.True(new EditRunner(new UndoStack()).Run(world, "Restore", session => GroundRecord.Restore(world, pinned, session)));

        Assert.Equal([1000, 1000, 1000], new[] { 2, 3, 4 }.Select(z => (int)world.Height[10, z]));
        Assert.Equal([1010, 1020, 500], new[] { 2, 3, 4 }.Select(z => (int)world.Height[11, z]));
    }

    [Fact]
    public void Restoring_a_record_without_heights_keeps_the_new_ground_and_a_later_road_that_regraded_a_cell()
    {
        var world = TestWorlds.Flat(Size, metres: 0, roads: true, name: "Ground record");
        var roads = world.Roads!;
        var runner = new EditRunner(new UndoStack());
        var area = new GridRect(10, 10, 12, 11);
        byte[] ground = [];
        Assert.True(runner.Run(world, "Draw road", session =>
        {
            ground = GroundRecord.Capture(world, [area], () =>
            {
                session.Touch(world.Height, area);
                session.Touch(roads, area);
                world.Height[10, 10] = 900;
                roads[10, 10] = 2;
                roads[11, 10] = 2;
            });
        }));

        // A heightmap import replaces the ground, then a later road regrades one painted cell and leaves its paint.
        Assert.True(runner.Run(world, "Import", session =>
        {
            session.Touch(world.Height, area);
            world.Height[10, 10] = 3000;
            world.Height[11, 10] = 3000;
        }));
        ground = GroundRecord.WithoutHeights(world, ground);
        Assert.True(runner.Run(world, "Later road", session =>
        {
            session.Touch(world.Height, area);
            world.Height[11, 10] = 3500;
        }));

        Assert.True(runner.Run(world, "Take road out", session => GroundRecord.Restore(world, ground, session)));
        Assert.Equal(3000, world.Height[10, 10]);
        Assert.Equal(3500, world.Height[11, 10]);
        Assert.Equal(0, roads[10, 10]);
        Assert.Equal(2, roads[11, 10]);
    }

    [Fact]
    public void HandOn_pins_rewritten_bytes()
    {
        var world = TestWorlds.Flat(Size, metres: 0, roads: true, name: "Ground record");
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

        Assert.Equal(3 + 4 * Size, Assert.Single(keep.Cells));
        // The newer height run now starts from the ground before both (0 to 40000), and the older road change is added.
        Assert.Equal("040400000003000000010000000000409C05040000000300000001000000000200", Convert.ToHexString(Inflate(Assert.Single(records))));
    }

    [Fact]
    public void Legacy_runs_pin_road_spans_and_restore_the_grids()
    {
        var world = TestWorlds.Flat(Size, metres: 0, roads: true, name: "Ground record");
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
