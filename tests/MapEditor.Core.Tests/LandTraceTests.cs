using MapEditor.Core.Ops;

namespace MapEditor.Core.Tests;

public sealed class LandTraceTests
{
    [Fact]
    public void Transparent_background_leaves_only_the_opaque_disc()
    {
        const int side = 25;
        var picture = Picture(side, side, (x, y) => Disc(x, y) ? 0xffffffff : 0x00ffffff);
        Assert.Equal(TraceKind.Transparency, LandTrace.Guess(picture));
        AssertPicture(picture, new() { Kind = TraceKind.Transparency }, Disc);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Brightness_finds_the_dark_disc_and_can_invert_it(bool invert)
    {
        var picture = Picture(25, 25, (x, y) => Disc(x, y) ? 0xff101010 : 0xffffffff);
        Assert.Equal(TraceKind.Brightness, LandTrace.Guess(picture));
        AssertPicture(picture, new() { Kind = TraceKind.Brightness, Invert = invert }, (x, y) => Disc(x, y) != invert);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Heightmap_finds_the_bright_island_and_can_invert_it(bool invert)
    {
        var picture = Picture(25, 25, (x, y) => Disc(x, y) ? 0xffdddddd : 0xff222222);
        AssertPicture(picture, new() { Kind = TraceKind.Heightmap, Invert = invert }, (x, y) => Disc(x, y) != invert);
    }

    [Fact]
    public void Heightmap_only_keeps_an_inland_lake_when_requested()
    {
        var picture = Picture(3, 3, (x, y) => (x, y) is (0, 0) or (1, 1) ? 0xff000000 : 0xffffffff);
        var options = new TraceOptions { Kind = TraceKind.Heightmap };
        AssertPicture(picture, options, (x, y) => (x, y) != (0, 0));
        AssertPicture(picture, options with { KeepInlandLakes = true }, (x, y) => (x, y) is not ((0, 0) or (1, 1)));
    }

    [Fact]
    public void Raising_sea_level_shrinks_land_and_includes_pixels_at_the_rounded_threshold()
    {
        uint[] shades = [0x7f, 0x80, 0xc8];
        var picture = Picture(3, 1, (x, _) => 0xff000000 | shades[x] * 0x010101);
        var options = new TraceOptions { Kind = TraceKind.Heightmap, Tolerance = 0 };
        Assert.Equal(new[] { false, true, true }, LandTrace.Run(picture, options));
        Assert.Equal(new[] { false, false, true }, LandTrace.Run(picture, options with { SeaLevel = 70 }));
    }

    [Fact]
    public void Heightmap_treats_a_transparent_border_as_sea()
    {
        var picture = Picture(25, 25, (x, y) => Disc(x, y) ? 0xffffffff : 0x00ffffff);
        AssertPicture(picture, new() { Kind = TraceKind.Heightmap }, Disc);
    }

    [Fact]
    public void Suggested_sea_level_is_between_the_two_brightness_levels()
    {
        var picture = Picture(25, 25, (x, y) => Disc(x, y) ? 0xff707070 : 0xff101010);
        int seaLevel = LandTrace.SuggestSeaLevel(picture);
        Assert.InRange(seaLevel, 7, 43);
        AssertPicture(picture, new() { Kind = TraceKind.Heightmap, SeaLevel = seaLevel }, Disc);
    }

    [Fact]
    public void A_grey_gradient_needs_explicit_heightmap_selection()
    {
        var picture = Picture(256, 4, (x, _) => 0xff000000 | (uint)x * 0x010101);
        Assert.Equal(TraceKind.Brightness, LandTrace.Guess(picture));
        AssertPicture(picture, new() { Kind = TraceKind.Heightmap }, (x, _) => x >= 128);
    }

    [Fact]
    public void Outline_can_bridge_a_gap_without_growing_the_coast()
    {
        const int side = 31;
        var picture = Picture(side, side, (x, y) =>
            (x is 6 or 24 && y is >= 6 and <= 24 ||
             y is 6 or 24 && x is >= 6 and <= 24 && (y != 6 || x is < 14 or > 16)) ? 0xff000000 : 0xffffffff);
        var options = new TraceOptions { Kind = TraceKind.Outline, Tolerance = 0 };
        Assert.False(LandTrace.Run(picture, options)[15 + 15 * side]);
        AssertPicture(picture, options with { Tolerance = 50 },
            (x, y) => x is >= 6 and <= 24 && y is >= 6 and <= 24);
    }

    [Fact]
    public void Outline_fills_a_black_ring_on_a_transparent_background()
    {
        var picture = Picture(25, 25, (x, y) =>
        {
            int distanceSquared = (x - 12) * (x - 12) + (y - 12) * (y - 12);
            return distanceSquared is >= 36 and <= 49 ? 0xff000000 : 0x00000000;
        });
        AssertPicture(picture, new() { Kind = TraceKind.Outline, Tolerance = 0 }, Disc);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0x123fdd)]
    public void Sea_colour_supports_border_guess_and_sampled_colour(int? seaColour)
    {
        var picture = Picture(25, 25, (x, y) => Disc(x, y) ? 0xff33bf29 : 0xff123fdd);
        Assert.Equal(TraceKind.Colour, LandTrace.Guess(picture));
        AssertPicture(picture, new() { Kind = TraceKind.Colour, SeaColour = (uint?)seaColour }, Disc);
    }

    [Fact]
    public void Photo_compensates_for_a_strong_lighting_gradient()
    {
        const int side = 112;
        static bool Ink(int x, int y) => x is >= 89 and <= 95 && y is >= 30 and <= 80;
        var picture = Picture(side, side, (x, y) =>
        {
            uint paper = (uint)(45 + 185 * x / (side - 1));
            return 0xff000000 | (Ink(x, y) ? paper / 2 : paper) * 0x010101;
        });
        var brightness = LandTrace.Run(picture, new() { Kind = TraceKind.Brightness });
        Assert.True(brightness[5 + 56 * side]);
        AssertPicture(picture, new() { Kind = TraceKind.Photo }, Ink);
    }

    [Fact]
    public void Photo_keeps_the_centre_of_a_large_filled_disc()
    {
        const int side = 512, centre = side / 2, radius = 176;
        var picture = Picture(side, side, (x, y) =>
        {
            int dx = x - centre, dy = y - centre;
            uint paper = (uint)(65 + (135 * x + 50 * y) / (side - 1));
            uint light = dx * dx + dy * dy <= radius * radius ? paper / 3 : paper;
            return 0xff000000 | light * 0x010101;
        });
        var land = LandTrace.Run(picture, new() { Kind = TraceKind.Photo });
        Assert.True(land[centre + centre * side]);
        Assert.False(land[0]);
        Assert.False(land[^1]);
    }

    [Theory]
    [InlineData(0, 10)]
    [InlineData(10, 0)]
    public void Run_returns_no_pixels_for_an_empty_picture(int width, int height)
    {
        Assert.Empty(LandTrace.Run(new(width, height, []), new() { Kind = TraceKind.Colour }));
    }

    [Fact]
    public void Mask_leaves_all_cells_unchanged_for_invalid_dimensions()
    {
        (int PixelWidth, int PixelHeight, double Width, int GuidePixelHeight)[] dimensions =
        [
            (0, 1, 128, 1), (1, 0, 128, 1), (1, 1, 0, 1), (1, 1, -1, 1),
            (1, 1, double.NaN, 1), (1, 1, double.PositiveInfinity, 1),
            (1, 1, 128, 0), (1, 1, 128, -1), (1, 1, double.MaxValue, 2),
        ];
        Assert.All(dimensions, size =>
        {
            var guide = new LandGuide { PixelWidth = 1, PixelHeight = size.GuidePixelHeight, Width = size.Width };
            bool[] pixels = size.PixelWidth * size.PixelHeight == 0 ? [] : [true];
            var mask = LandTrace.ToMask(pixels, size.PixelWidth, size.PixelHeight, guide, 128, 7, 0, 0);
            Assert.Equal(7, mask.Order);
            Assert.Equal(new sbyte[16], mask.Decode());
        });
    }

    [Fact]
    public void A_flip_changes_only_the_connected_region_at_the_click()
    {
        const int side = 16, size = side * LandField.Cell;
        const int pixelWidth = 6, pixelHeight = 8;
        var guide = new LandGuide { PixelWidth = pixelWidth, PixelHeight = pixelHeight, Width = size * 0.75 };
        var picture = Picture(pixelWidth, pixelHeight,
            (x, y) => x is 1 or 4 && y is >= 1 and < 3 ? 0xff000000 : 0xffffffff);
        var options = new TraceOptions { Kind = TraceKind.Brightness, Flips = [(1.5 / pixelWidth, 1.5 / pixelHeight)] };
        var original = LandTrace.Run(picture, options);
        Assert.True(original[1 + pixelWidth]);

        var cells = LandTrace.ToMask(original, pixelWidth, pixelHeight, guide, size, 0, 0, 0, options.Flips).Decode()!;
        for (int z = 0; z < side; z++)
            for (int x = 0; x < side; x++)
                Assert.Equal(x >= 12 ? 0 : x is 8 or 9 && z is >= 10 and < 14 ? 1 : -1, cells[x + z * side]);
    }

    [Fact]
    public void A_flip_removes_a_smoothed_blob_when_the_clicked_pixel_was_water()
    {
        const int side = 16, size = side * LandField.Cell;
        var picture = Picture(side, side, (x, y) => x is >= 6 and <= 8 && y is >= 6 and <= 8
            && (x != 7 || y != 7) ? 0xff000000 : 0xffffffff);
        var options = new TraceOptions { Kind = TraceKind.Brightness, Flips = [(7.5 / side, 7.5 / side)] };
        var pixels = LandTrace.Run(picture, options);
        var guide = SquareGuide(side);
        var smoothed = LandTrace.ToMask(pixels, side, side, guide, size, 0, 0, 20);
        Assert.Equal(1, smoothed.Decode()![7 + 8 * side]);

        var flipped = LandTrace.ToMask(pixels, side, side, guide, size, 0, 0, 20, options.Flips);
        Assert.All(flipped.Decode()!, cell => Assert.Equal(-1, cell));
    }

    [Fact]
    public void A_flip_hits_the_clicked_cell_when_one_pixel_covers_many_cells()
    {
        const int pixels = 8, size = 1024, side = size / LandField.Cell;
        var picture = Picture(pixels, pixels, (x, y) => x is 3 or 4 && y is 3 or 4 ? 0xff000000 : 0xffffffff);
        var land = LandTrace.Run(picture, new() { Kind = TraceKind.Brightness });
        var guide = SquareGuide(pixels);
        guide.Width = size;
        var cells = LandTrace.ToMask(land, pixels, pixels, guide, size, 0, 0, 100).Decode()!;
        // Click every land cell that Smooth left, one at a time; each click must remove the island and nothing else.
        for (int i = 0; i < cells.Length; i++)
        {
            if (cells[i] != 1) continue;
            (double X, double Y) click = ((i % side + 0.5) / side, 1 - (i / side + 0.5) / side);
            var flipped = LandTrace.ToMask(land, pixels, pixels, guide, size, 0, 0, 100, [click]).Decode()!;
            Assert.All(flipped, cell => Assert.Equal(-1, cell));
        }
        Assert.Contains((sbyte)1, cells);
    }

    [Theory]
    [InlineData(0xffc8c8c8u)]
    [InlineData(0xffffffffu)]
    [InlineData(0x00000000u)]
    public void Photo_finds_no_land_in_a_blank_picture(uint colour)
    {
        var land = LandTrace.Run(Picture(64, 64, (_, _) => colour), new() { Kind = TraceKind.Photo });
        Assert.DoesNotContain(true, land);
    }

    [Fact]
    public void Mask_placement_keeps_north_up_and_leaves_uncovered_cells_alone()
    {
        var guide = new LandGuide { PixelWidth = 1, PixelHeight = 2, Width = 64 };
        var mask = LandTrace.ToMask([true, false], 1, 2, guide, 128, 7, 0, 0);
        Assert.Equal(7, mask.Order);
        Assert.Equal(new sbyte[] { -1, -1, 0, 0, -1, -1, 0, 0, 1, 1, 0, 0, 1, 1, 0, 0 }, mask.Decode());
    }

    [Fact]
    public void Cleanup_removes_a_land_speck_and_fills_a_small_pond()
    {
        const int side = 16;
        var pixels = new bool[side * side];
        for (int y = 0; y < side; y++)
            for (int x = 0; x < side; x++)
                pixels[x + y * side] = x < 8;
        pixels[3] = false;
        pixels[13] = true;
        var mask = LandTrace.ToMask(pixels, side, side, SquareGuide(side), side * LandField.Cell, 0, 1, 0);
        var cells = mask.Decode()!;
        Assert.Equal(1, cells[3 + (side - 1) * side]);
        Assert.Equal(-1, cells[13 + (side - 1) * side]);
    }

    [Fact]
    public void Cleanup_fills_a_small_lake_after_removing_its_small_island()
    {
        const int side = 16, size = side * LandField.Cell;
        var pixels = new bool[side * side];
        Array.Fill(pixels, true);
        for (int y = 6; y <= 8; y++)
            for (int x = 6; x <= 8; x++)
                pixels[x + y * side] = x == 7 && y == 7;
        var mask = LandTrace.ToMask(pixels, side, side, SquareGuide(side), size, 0, 2, 0);
        Assert.All(mask.Decode()!, cell => Assert.Equal(1, cell));
    }

    [Fact]
    public void Smoothing_fills_a_cell_notch_in_the_coast()
    {
        const int side = 16, size = side * LandField.Cell;
        var pixels = new bool[side * side];
        for (int y = 0; y < side; y++)
            for (int x = 0; x < side; x++)
                pixels[x + y * side] = x < 8;
        pixels[7 + 7 * side] = false;
        int notch = 7 + 8 * side;
        var guide = SquareGuide(side);
        Assert.Equal(-1, LandTrace.ToMask(pixels, side, side, guide, size, 0, 0, 0).Decode()![notch]);
        Assert.Equal(1, LandTrace.ToMask(pixels, side, side, guide, size, 0, 0, 20).Decode()![notch]);
    }

    [Fact]
    public void Island_warning_counts_only_land_patches_below_the_minimum_size()
    {
        const int width = 16;
        var mask = new LandMask(1, width, "L128W100L1n27");
        Assert.Equal(1, LandTrace.SmallIslands(mask, width * LandField.Cell));
    }

    private static LandGuide SquareGuide(int side) =>
        new() { PixelWidth = side, PixelHeight = side, Width = side * LandField.Cell };

    private static bool Disc(int x, int y) => (x - 12) * (x - 12) + (y - 12) * (y - 12) <= 49;

    private static TracePixels Picture(int width, int height, Func<int, int, uint> argb)
    {
        var bytes = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                uint value = argb(x, y);
                int i = (x + y * width) * 4;
                for (int channel = 0; channel < 4; channel++)
                    bytes[i + channel] = (byte)(value >> (8 * channel));
            }
        return new(width, height, bytes);
    }

    private static void AssertPicture(TracePixels picture, TraceOptions options, Func<int, int, bool> expected)
    {
        var land = LandTrace.Run(picture, options);
        for (int y = 0; y < picture.Height; y++)
            for (int x = 0; x < picture.Width; x++)
                Assert.True(land[x + y * picture.Width] == expected(x, y), $"Wrong classification at ({x}, {y}).");
    }
}
