using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using MapEditor.Core.Edit;
using MapEditor.Core.Generate;
using MapEditor.Core.Model;

namespace MapEditor.Core.Tests;

internal static class SeededFingerprint
{
    private static readonly JsonSerializerOptions RecordOptions = new() { IgnoreReadOnlyProperties = true };

    // JSON writes numbers with invariant formatting and preserves the generator's list order.
    public static string Record<T>(T value) => Bytes(JsonSerializer.SerializeToUtf8Bytes(value, RecordOptions));

    public static string Raster<T>(Grid<T> grid) where T : unmanaged => Bytes(MemoryMarshal.AsBytes(grid.Data.AsSpan()));

    public static string Biomes(IndexedLayer layer) => Record(new BiomeRaster(layer.Palette, Raster(layer.Indices)));

    public static string Mask(BiomeMaskRecord mask, Grid<byte> painted)
    {
        var reverted = painted.Clone();
        reverted.BeforeChange(new GridRect(0, 0, reverted.Width, reverted.Height));
        var cells = mask.Clone().Revert(reverted, null);
        return Record(cells.Order().Select(i => new MaskCell(i, reverted.Data[i], painted.Data[i])));
    }

    // Pin the saved undo data independently of the runtime's Deflate encoder.
    public static byte[] UnpackGround(byte[] ground)
    {
        if (ground.Length == 0) return ground;
        using var stream = new DeflateStream(new MemoryStream(ground), CompressionMode.Decompress);
        using var unpacked = new MemoryStream();
        stream.CopyTo(unpacked);
        return unpacked.ToArray();
    }

    public static void Check(GeneratorStage stage, params (string Part, string Actual, string Expected)[] parts)
    {
        var differences = parts.Where(p => p.Actual != p.Expected)
            .Select(p => $"{stage}: {p.Part} changed (expected {p.Expected}, actual {p.Actual})").ToArray();
        Assert.True(differences.Length == 0, string.Join(Environment.NewLine, differences));
    }

    private static string Bytes(ReadOnlySpan<byte> bytes) => Convert.ToHexString(SHA256.HashData(bytes));

    private sealed record BiomeRaster(List<uint> Palette, string Indices);
    private sealed record MaskCell(int Cell, byte Old, byte Set);
}
