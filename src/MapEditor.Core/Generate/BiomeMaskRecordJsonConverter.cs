using System.Buffers.Binary;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MapEditor.Core.Generate;

/// <summary>Stores each painted cell in six bytes: its little-endian index, old biome and painted biome.</summary>
internal sealed class BiomeMaskRecordJsonConverter : JsonConverter<BiomeMaskRecord>
{
    private const int CellBytes = sizeof(int) + 2;

    private sealed record PackedMask(int Width, int Height, byte[]? Cells);

    public override BiomeMaskRecord? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var packed = JsonSerializer.Deserialize<PackedMask>(ref reader, options);
        if (packed is not { Width: > 0, Height: > 0, Cells.Length: > 0 } || packed.Cells.Length % CellBytes != 0)
            return null;

        long area = (long)packed.Width * packed.Height;
        if (packed.Cells.Length / CellBytes > area) return null;
        var mask = new BiomeMaskRecord();
        mask.SetGridSize(packed.Width, packed.Height);
        var cells = packed.Cells.AsSpan();
        for (int offset = 0; offset < cells.Length; offset += CellBytes)
        {
            int index = BinaryPrimitives.ReadInt32LittleEndian(cells[offset..]);
            if (index < 0 || index >= area) return null;
            mask.AddEntry(index, cells[offset + sizeof(int)], cells[offset + sizeof(int) + 1]);
        }
        return mask.Count == 0 ? null : mask;
    }

    public override void Write(Utf8JsonWriter writer, BiomeMaskRecord value, JsonSerializerOptions options)
    {
        var cells = new byte[checked(value.Count * CellBytes)];
        int offset = 0;
        foreach (var (index, (old, set)) in value.Entries)
        {
            BinaryPrimitives.WriteInt32LittleEndian(cells.AsSpan(offset), index);
            cells[offset + sizeof(int)] = old;
            cells[offset + sizeof(int) + 1] = set;
            offset += CellBytes;
        }
        JsonSerializer.Serialize(writer, new PackedMask(value.Width, value.Height, cells), options);
    }
}
