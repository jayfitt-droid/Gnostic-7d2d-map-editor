using System.Text;
using MapEditor.Core.GameData;
using MapEditor.Core.Model;

namespace MapEditor.Core.Tests;

public sealed class PoiAccessTests
{
    private static readonly Dictionary<int, string> Names = new()
    {
        [1] = "terrForestGround", [2] = "terrAsphalt", [3] = "terrGravel", [4] = "terrConcrete",
        [5] = "fenceIronRampart", [6] = "roadPaintLineWhite", [7] = "woodShapes:cube",
    };

    /// <summary>
    /// A POI's blocks as seen from its street: one row of text per metre in from the front, the front row first, with
    /// 'a' asphalt, 'g' gravel, 'c' concrete and '.' grass. <paramref name="above"/> marks blocks standing on the ground:
    /// 'f' a fence, 'p' road paint, 'w' a wall.
    /// </summary>
    internal static PrefabBlocks Blocks(string[] ground, string[]? above = null, int front = 2)
    {
        int width = ground[0].Length, depth = ground.Length;
        bool turned = front is 1 or 3;
        int sx = turned ? depth : width, sz = turned ? width : depth;
        var raw = new byte[sx * 3 * sz * 4];
        for (int v = 0; v < depth; v++)
            for (int u = 0; u < width; u++)
            {
                var (x, z) = front switch { 2 => (u, v), 0 => (width - 1 - u, depth - 1 - v), 1 => (v, width - 1 - u), _ => (depth - 1 - v, u) };
                raw[(x + z * sx * 3) * 4] = ground[v][u] switch { 'a' => 2, 'g' => 3, 'c' => 4, _ => 1 };
                raw[(x + sx + z * sx * 3) * 4] = (v < above?.Length ? above[v][u] : '.') switch { 'f' => 5, 'p' => 6, 'w' => 7, _ => (byte)0 };
            }
        return new PrefabBlocks(raw, sx, 3, sz, 0xFFFF, Names);
    }

    private static string[] Rows(int count, string row) => [.. Enumerable.Repeat(row, count)];

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void An_open_drive_is_an_entrance_whichever_way_the_front_faces(int front)
    {
        var entrance = Assert.Single(PoiAccess.Find(Blocks(Rows(12, "...aaaa............"), front: front), -1, front));

        Assert.Equal((3, 7, RoadType.Asphalt), (entrance.X0, entrance.X1, entrance.Surface));
    }

    [Fact]
    public void A_fence_across_the_drive_shuts_it_but_paint_does_not()
    {
        var drive = Rows(12, "...aaaa............");

        Assert.Empty(PoiAccess.Find(Blocks(drive, ["fffffffffffffffffff"]), -1, 2));
        Assert.Single(PoiAccess.Find(Blocks(drive, ["ppppppppppppppppppp"]), -1, 2));
    }

    [Fact]
    public void The_entrance_is_the_gap_in_a_fence()
    {
        var entrance = Assert.Single(PoiAccess.Find(Blocks(Rows(12, "aaaaaaaaaaaaaaaaaaaa"), ["fffffffffff....fffff"]), -1, 2));

        Assert.Equal((11, 15), (entrance.X0, entrance.X1));
    }

    [Fact]
    public void A_drive_that_ends_short_of_the_street_or_leads_nowhere_is_no_entrance()
    {
        Assert.Empty(PoiAccess.Find(Blocks(["...................", .. Rows(12, "...aaaa............")]), -1, 2));
        Assert.Empty(PoiAccess.Find(Blocks([.. Rows(6, "...aaaa............"), .. Rows(8, "...................")]), -1, 2));
        Assert.Empty(PoiAccess.Find(Blocks(Rows(12, "...aa..............")), -1, 2));
    }

    [Fact]
    public void Two_gravel_wheel_tracks_make_one_gravel_drive()
    {
        var entrance = Assert.Single(PoiAccess.Find(Blocks(Rows(12, ".....g.g.........")), -1, 2));

        Assert.Equal((5, 8, RoadType.Gravel), (entrance.X0, entrance.X1, entrance.Surface));
    }

    [Fact]
    public void A_long_open_car_park_gets_two_entrances()
    {
        Assert.Single(PoiAccess.Find(Blocks(Rows(12, new string('a', 30))), -1, 2));
        var two = PoiAccess.Find(Blocks(Rows(12, new string('a', 40))), -1, 2);

        Assert.Equal(2, two.Count);
        Assert.True(two[0].X1 < two[1].X0);
        Assert.Equal(two[0].Area, two[1].Area);
    }

    [Fact]
    public void Concrete_is_a_drive_only_where_the_game_puts_a_driveway()
    {
        var blocks = Blocks(Rows(12, "cccccccccccccccccccc"));

        Assert.Empty(PoiAccess.Find(blocks, -1, 2));
        var entrance = Assert.Single(PoiAccess.Find(blocks, -1, 2, [(10, 14)]));
        Assert.Equal((10, 14), (entrance.X0, entrance.X1));
    }

    /// <summary>Writes a prefab's .tts and .blocks.nim, so its entrances can be read as the game's are.</summary>
    internal static void Write(string folder, string name, PrefabBlocks blocks)
    {
        using (var w = new BinaryWriter(File.Create(Path.Combine(folder, name + ".tts"))))
        {
            w.Write(0x00737474u);
            w.Write(18u);
            w.Write((short)blocks.SizeX);
            w.Write((short)blocks.SizeY);
            w.Write((short)blocks.SizeZ);
            w.Write(blocks.Raw);
        }
        using var names = new BinaryWriter(File.Create(Path.Combine(folder, name + ".blocks.nim")), Encoding.UTF8);
        names.Write(1);
        names.Write(blocks.Names.Count);
        foreach (var (id, block) in blocks.Names)
        {
            names.Write(id);
            names.Write(block);
        }
    }
}
