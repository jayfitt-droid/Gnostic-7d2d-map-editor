using System.Buffers.Binary;
using System.IO.Compression;
using MapEditor.Core.IO;

namespace MapEditor.Core.Tests;

public sealed class PngTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("mapeditor-png-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void Row_source_failure_preserves_the_existing_png()
    {
        string path = Path.Combine(_dir, "map.png");
        Png.WriteRgba(path, 1, 1, [1, 2, 3, 255]);
        byte[] original = File.ReadAllBytes(path);
        var failure = new InvalidOperationException("Row source failed.");

        var thrown = Assert.Throws<InvalidOperationException>(() => Png.WriteRows(path, 1, 3, PngPixelFormat.Rgba8, (y, row) =>
        {
            if (y == 1) throw failure;
            row.Fill(255);
        }));

        Assert.Same(failure, thrown);
        Assert.Equal(original, File.ReadAllBytes(path));
        Assert.Equal(path, Assert.Single(Directory.EnumerateFileSystemEntries(_dir)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Successful_write_saves_the_png_without_a_temporary_file(bool overwrite)
    {
        string path = Path.Combine(_dir, "map.png");
        if (overwrite) Png.WriteRgba(path, 1, 1, [1, 2, 3, 255]);
        byte[] pixel = [4, 5, 6, 255];

        Png.WriteRows(path, 1, 1, PngPixelFormat.Rgba8, (_, row) => pixel.CopyTo(row));

        Assert.Equal(pixel, Png.ReadRgba(path, out _, out _));
        Assert.Equal(path, Assert.Single(Directory.EnumerateFileSystemEntries(_dir)));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void Rgba_round_trips_with_every_filter(int? filter)
    {
        const int w = 37, h = 23;
        var pixels = new byte[w * h * 4];
        new Random(filter ?? 99).NextBytes(pixels);
        string path = Path.Combine(_dir, $"rgba{filter}.png");

        Png.WriteRows(path, w, h, PngPixelFormat.Rgba8,
            (y, row) => pixels.AsSpan(y * w * 4, w * 4).CopyTo(row), forceFilter: filter);

        var decoded = Png.ReadRgba(path, out int dw, out int dh);
        Assert.Equal((w, h), (dw, dh));
        Assert.Equal(pixels, decoded);
    }

    [Fact]
    public void Zero_alpha_pixels_keep_their_colour()
    {
        // splat4 stores water height in B with A = 0; premultiplying would wipe it.
        byte[] pixels = [0, 0, 30, 0, 0, 0, 0, 0];
        string path = Path.Combine(_dir, "water.png");
        Png.WriteRgba(path, 2, 1, pixels);
        Assert.Equal(pixels, Png.ReadRgba(path, out _, out _));
    }

    [Fact]
    public void Gray16_rejects_8_bit_png()
    {
        string path = Path.Combine(_dir, "rgba8.png");
        Png.WriteRgba(path, 1, 1, [1, 2, 3, 4]);

        Assert.Throws<NotSupportedException>(() => Png.ReadRows(path, PngPixelFormat.Gray16, null, (_, _) => { }));
    }

    [Fact]
    public void Gray16_round_trips()
    {
        const int w = 64, h = 5;
        var values = new ushort[w * h];
        for (int i = 0; i < values.Length; i++) values[i] = (ushort)(i * 977);
        string path = Path.Combine(_dir, "gray16.png");

        Png.WriteRows(path, w, h, PngPixelFormat.Gray16, (y, row) =>
        {
            for (int x = 0; x < w; x++) BitConverter.TryWriteBytes(row[(x * 2)..], values[y * w + x]);
        });

        var info = Png.ReadInfo(path);
        Assert.Equal((16, 0), (info.BitDepth, info.ColorType));
        var decoded = new ushort[w * h];
        Png.ReadRows(path, PngPixelFormat.Gray16, null, (y, row) =>
        {
            for (int x = 0; x < w; x++) decoded[y * w + x] = BitConverter.ToUInt16(row[(x * 2)..]);
        });
        Assert.Equal(values, decoded);
    }

    [Theory]
    [InlineData(1, "00A5FF 015A25 026980", "FF00FF0000FF00FFFF00FF00FFFF00FF0000FFFF00000000FFFFFF")]
    [InlineData(2, "001BE47F 01E437A4 02718F40", "0055AAFFFFAA550055FFAA55000055AAFFAA55555555AAAAAAAAFF")]
    [InlineData(4, "00012345678F 01FEDEDEDEE7 0214589CE020", "001122334455667788FFEEDDCCBBAA998877112233445566778899")]
    public void Packed_greyscale_reads_padded_rows_with_filters(int depth, string scanlines, string expectedGrey)
    {
        // Three 9-pixel rows use None, Sub and Up. The final byte of each raw row has nonzero padding.
        string path = WriteTestPng(9, 3, depth, 0, Convert.FromHexString(scanlines.Replace(" ", "")));

        byte[] pixels = Png.ReadRgba(path, out int width, out int height);

        Assert.Equal((9, 3), (width, height));
        byte[] greys = Convert.FromHexString(expectedGrey);
        for (int i = 0; i < greys.Length; i++)
        {
            byte grey = greys[i];
            int offset = i * 4;
            Assert.Equal((grey, grey, grey, (byte)255),
                (pixels[offset], pixels[offset + 1], pixels[offset + 2], pixels[offset + 3]));
        }
    }

    [Theory]
    [InlineData(1, "00B7", "405060FF102030FF405060FF405060FF102030FF")]
    [InlineData(2, "001BBF", "102030FF405060FF708090FFA0B0C0FF708090FF")]
    [InlineData(4, "0032103F", "A0B0C0FF708090FF4050608010203000A0B0C0FF")]
    public void Packed_indexed_reads_palette_and_alpha(int depth, string scanline, string expectedRgba)
    {
        byte[] palette = Convert.FromHexString("102030405060708090A0B0C0");
        string path = WriteTestPng(5, 1, depth, 3, Convert.FromHexString(scanline),
            depth == 1 ? palette[..6] : palette, alpha: depth == 4 ? [0, 128] : null);

        Assert.Equal(Convert.FromHexString(expectedRgba), Png.ReadRgba(path, out _, out _));
    }

    [Fact]
    public void Import_heightmap_scales_4_bit_greyscale()
    {
        string path = WriteTestPng(3, 3, 4, 0, [0, 0x12, 0x3F, 0, 0x45, 0x6F, 0, 0x78, 0x9F]);

        var height = HeightmapFile.Import(path, 3);

        int[] southToNorth = [7, 8, 9, 4, 5, 6, 1, 2, 3];
        Assert.Equal(southToNorth.Select(value => (ushort)(value * 17 * 257)).ToArray(), height.Data);
    }

    [Fact]
    public void Rgb_rejects_4_bit_png()
    {
        string path = WriteTestPng(1, 1, 4, 2, [0, 0x12, 0x30]);

        var error = Assert.Throws<NotSupportedException>(() => Png.ReadRgba(path, out _, out _));

        Assert.Equal("PNG colour type 2 at 4-bit is not supported.", error.Message);
    }

    private string WriteTestPng(int width, int height, int depth, int colorType, byte[] scanlines,
        byte[]? palette = null, byte[]? alpha = null)
    {
        string path = Path.Combine(_dir, "test.png");
        using var png = File.Create(path);
        png.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), height);
        header[8] = (byte)depth;
        header[9] = (byte)colorType;
        WriteTestChunk(png, "IHDR"u8, header);
        if (palette is not null) WriteTestChunk(png, "PLTE"u8, palette);
        if (alpha is not null) WriteTestChunk(png, "tRNS"u8, alpha);

        using var compressed = new MemoryStream();
        using (var z = new ZLibStream(compressed, CompressionMode.Compress, leaveOpen: true))
            z.Write(scanlines);
        WriteTestChunk(png, "IDAT"u8, compressed.ToArray());
        WriteTestChunk(png, "IEND"u8, []);
        return path;
    }

    private static void WriteTestChunk(Stream png, ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
    {
        Span<byte> word = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(word, data.Length);
        png.Write(word);
        png.Write(type);
        png.Write(data);
        uint crc = UpdateTestCrc(UpdateTestCrc(uint.MaxValue, type), data) ^ uint.MaxValue;
        BinaryPrimitives.WriteUInt32BigEndian(word, crc);
        png.Write(word);
    }

    private static uint UpdateTestCrc(uint crc, ReadOnlySpan<byte> data)
    {
        foreach (byte value in data)
        {
            crc ^= value;
            for (int bit = 0; bit < 8; bit++)
                crc = (crc & 1) != 0 ? 0xEDB88320u ^ (crc >> 1) : crc >> 1;
        }
        return crc;
    }
}
