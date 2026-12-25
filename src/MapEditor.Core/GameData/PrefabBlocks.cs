using System.Text;

namespace MapEditor.Core.GameData;

/// <summary>A prefab's block grid, read from its .tts, with the block names from its .blocks.nim.</summary>
internal sealed record PrefabBlocks(byte[] Raw, int SizeX, int SizeY, int SizeZ, uint TypeMask, Dictionary<int, string> Names)
{
    /// <summary>
    /// The most blocks a .tts may hold to be read: 256 MiB of block data, about three times the biggest game prefab.
    /// </summary>
    internal const long MaxBlocks = 1L << 26;

    /// <summary>The block type at a place: 0 for air. Blocks are stored x fastest, then y, then z.</summary>
    public int TypeAt(int x, int y, int z)
    {
        int i = (x + y * SizeX + z * SizeX * SizeY) * 4;
        return (int)((uint)(Raw[i] | Raw[i + 1] << 8 | Raw[i + 2] << 16 | Raw[i + 3] << 24) & TypeMask);
    }

    /// <summary>The blocks of the prefab whose .tts is at <paramref name="ttsPath"/>, or null if they can't be read.</summary>
    public static PrefabBlocks? Read(string ttsPath)
    {
        string nim = Path.ChangeExtension(ttsPath, null) + ".blocks.nim";
        if (!File.Exists(ttsPath) || !File.Exists(nim)) return null;
        try
        {
            var names = ReadNames(nim);
            using var stream = File.OpenRead(ttsPath);
            using var reader = new BinaryReader(stream);
            if (reader.ReadUInt32() != 0x00737474) return null; // "tts\0"
            uint version = reader.ReadUInt32();
            if (version < 13) return null;
            int sx = reader.ReadInt16(), sy = reader.ReadInt16(), sz = reader.ReadInt16();
            if (sx <= 0 || sy <= 0 || sz <= 0) return null;
            // A damaged header can claim billions of blocks; the biggest game prefabs hold a few million (#22).
            long blocks = (long)sx * sy * sz;
            if (blocks > MaxBlocks) return null;
            int count = (int)blocks;
            var raw = reader.ReadBytes(count * 4);
            if (raw.Length < count * 4) return null;
            // Version 18 widened the block type from 15 to 16 bits.
            return new PrefabBlocks(raw, sx, sy, sz, version >= 18 ? 0xFFFFu : 0x7FFFu, names);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or EndOfStreamException or DecoderFallbackException
            or InvalidDataException or FormatException)
        {
            return null;
        }
    }

    /// <summary>The block name map: an int version, a count, then (int id, string name) pairs.</summary>
    private static Dictionary<int, string> ReadNames(string path)
    {
        using var reader = new BinaryReader(File.OpenRead(path), Encoding.UTF8);
        reader.ReadInt32();
        int count = reader.ReadInt32();
        // A damaged count isn't trusted to size the table; the reads below end the file soon enough (#22).
        if (count < 0) throw new InvalidDataException("The block name map has a negative count.");
        var names = new Dictionary<int, string>(Math.Min(count, 1 << 16));
        for (int i = 0; i < count; i++)
        {
            int id = reader.ReadInt32();
            names[id] = reader.ReadString();
        }
        return names;
    }
}
