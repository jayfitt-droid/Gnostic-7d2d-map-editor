using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using MapEditor.Core.IO;
using MapEditor.Core.Model;

namespace MapEditor.Core.GameData;

/// <summary>
/// The content of a prefab the editor makes itself: blocks with a rotation and a density, without paint, damage, water,
/// tile entities or triggers. Written as the game's .tts (version 19), .blocks.nim and .xml.
/// </summary>
public sealed class PrefabFile
{
    private const uint Magic = 0x00737474; // "tts\0"
    private const uint Version = 19;
    private const int NamesVersion = 1;
    private const int RotationShift = 16;

    private readonly uint[] _blocks;
    private readonly sbyte[] _density;

    /// <param name="size">Blocks along x, y and z.</param>
    /// <param name="yOffset">How far the bottom layer lies above the ground level, usually negative.</param>
    /// <param name="names">The game's block names. A block's type is its place in this list, and 0 must be air.</param>
    public PrefabFile(Int3 size, int yOffset, IReadOnlyList<string> names)
    {
        if (size.X is <= 0 or > short.MaxValue || size.Y is <= 0 or > short.MaxValue || size.Z is <= 0 or > short.MaxValue
            || (long)size.X * size.Y * size.Z > PrefabBlocks.MaxBlocks)
            throw new ArgumentOutOfRangeException(nameof(size));
        if (names.Count is 0 or > ushort.MaxValue || names[0] != "air") throw new ArgumentException("The first block must be air.", nameof(names));
        (Size, YOffset, Names) = (size, yOffset, names);
        _blocks = new uint[size.X * size.Y * size.Z];
        _density = new sbyte[_blocks.Length];
    }

    public Int3 Size { get; }
    public int YOffset { get; }
    public IReadOnlyList<string> Names { get; }

    // Blocks are stored x fastest, then y, then z.
    private int Index(int x, int y, int z) => x + (y + z * Size.Y) * Size.X;

    public void Set(int x, int y, int z, int type, sbyte density, int rotation = 0)
    {
        if ((uint)type >= (uint)Names.Count) throw new ArgumentOutOfRangeException(nameof(type));
        if (rotation is < 0 or > 31) throw new ArgumentOutOfRangeException(nameof(rotation));
        int i = Index(x, y, z);
        _blocks[i] = (uint)type | (uint)rotation << RotationShift;
        _density[i] = density;
    }

    public byte[] Tts()
    {
        int count = _blocks.Length;
        using var stream = new MemoryStream(32 + 7 * count + count / 4);
        using var writer = new BinaryWriter(stream);
        writer.Write(Magic);
        writer.Write(Version);
        writer.Write((short)Size.X);
        writer.Write((short)Size.Y);
        writer.Write((short)Size.Z);
        foreach (uint block in _blocks) writer.Write(block);
        writer.Write(MemoryMarshal.AsBytes(_density.AsSpan()));
        writer.Write(new byte[2 * count]); // Damage.
        // One bit for each block with paint, then for each with water. Without any, no values follow.
        var none = new byte[(count + 7) / 8];
        for (int mask = 0; mask < 2; mask++)
        {
            writer.Write(none.Length);
            writer.Write(none);
        }
        writer.Write((short)0); // Tile entities.
        writer.Write((short)0); // Triggers.
        writer.Flush();
        return stream.ToArray();
    }

    public byte[] BlockNames()
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Encoding.UTF8);
        writer.Write(NamesVersion);
        writer.Write(Names.Count);
        for (int i = 0; i < Names.Count; i++)
        {
            writer.Write(i);
            writer.Write(Names[i]);
        }
        writer.Flush();
        return stream.ToArray();
    }

    /// <summary>
    /// The properties. The tag "part" keeps the prefab out of random placement and "hideui" keeps its name off the screen.
    /// Air is copied, so that it can hollow out the ground.
    /// </summary>
    public byte[] Xml()
    {
        (string Name, string Value)[] properties =
        [
            ("CopyAirBlocks", "True"), ("ExcludeDistantPOIMesh", "True"), ("ExcludePOICulling", "True"), ("DifficultyTier", "0"),
            ("TraderArea", "False"), ("AllowDecorations", "True"),
            ("PrefabSize", string.Create(CultureInfo.InvariantCulture, $"{Size.X}, {Size.Y}, {Size.Z}")),
            ("RotationToFaceNorth", "2"), ("Zoning", "none"), ("Tags", "part,hideui"),
            ("YOffset", YOffset.ToString(CultureInfo.InvariantCulture)),
        ];
        var text = new StringBuilder("<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<prefab>\n");
        foreach (var (name, value) in properties) text.Append($"  <property name=\"{name}\" value=\"{value}\" />\n");
        return Encoding.UTF8.GetBytes(text.Append("</prefab>\n").ToString());
    }

    /// <summary>
    /// Writes the three files as <paramref name="name"/> in <paramref name="folder"/>, which is made if it is missing. A file
    /// that already has the right content stays as it is.
    /// </summary>
    public void Write(string folder, string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name is "." or ".." || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw new ArgumentException("The name can't be used for a file.", nameof(name));
        string path = Path.Combine(Path.GetFullPath(folder), name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        // The game finds a prefab by its .tts and .xml, so the block names are there first.
        foreach (var (extension, bytes) in new[] { (".blocks.nim", BlockNames()), (".tts", Tts()), (".xml", Xml()) })
            if (!HasContent(path + extension, bytes)) SafeFile.Write(path + extension, stream => stream.Write(bytes));
    }

    private static bool HasContent(string path, byte[] bytes)
    {
        var file = new FileInfo(path);
        if (!file.Exists || file.Length != bytes.Length) return false;
        try { return File.ReadAllBytes(path).AsSpan().SequenceEqual(bytes); }
        // A file that can't be read is replaced, or the write says why it can't be.
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }
}
