using System.Globalization;
using System.Text;

namespace MapEditor.Core.GameLink;

/// <summary>A loaded prefab's bounding box in game coordinates.</summary>
public readonly struct GameLinkPoi(string name, int x, int y, int z, int rotation, int sizeX, int sizeY, int sizeZ, int yOffset)
{
    public string Name { get; } = name;
    public int X { get; } = x;
    public int Y { get; } = y;
    public int Z { get; } = z;
    public int Rotation { get; } = rotation;
    public int SizeX { get; } = sizeX;
    public int SizeY { get; } = sizeY;
    public int SizeZ { get; } = sizeZ;
    public int YOffset { get; } = yOffset;
}

/// <summary>The versioned POIS reply file shared by the editor and the mod.</summary>
internal static class GameLinkPoiFile
{
    private const string Header = "GNOSTIC-POIS\t1";
    private static readonly Encoding Utf8 = new UTF8Encoding(false, true);

    public static string PathFor(string directory, string id)
    {
        if (!GameLinkProtocol.IsOperationId(id)) throw new ArgumentException("Invalid POIS reply ID.", nameof(id));
        return Path.GetFullPath(Path.Combine(directory, $"pois-{id}.tsv"));
    }

    public static string Format(IEnumerable<GameLinkPoi> pois)
    {
        var text = new StringBuilder().AppendLine(Header);
        foreach (var poi in pois)
        {
            if (!ValidName(poi.Name)) throw new InvalidDataException("Invalid POI name.");
            text.AppendLine(FormattableString.Invariant(
                $"{poi.Name}\t{poi.X}\t{poi.Y}\t{poi.Z}\t{poi.Rotation}\t{poi.SizeX}\t{poi.SizeY}\t{poi.SizeZ}\t{poi.YOffset}"));
        }
        return text.ToString();
    }

    public static void Write(string path, string text) => File.WriteAllText(path, text, Utf8);

    public static List<GameLinkPoi> Read(string path, int count)
    {
        using var file = new StreamReader(path, Utf8, detectEncodingFromByteOrderMarks: false);
        if (file.ReadLine() != Header) throw new InvalidDataException("Unknown POIS reply file version.");
        var pois = new List<GameLinkPoi>();
        while (file.ReadLine() is { } line)
        {
            string[] fields = line.Split('\t');
            if (pois.Count >= count || fields.Length != 9 || !ValidName(fields[0]) ||
                !Number(fields[1], out int x) || !Number(fields[2], out int y) || !Number(fields[3], out int z) ||
                !Number(fields[4], out int rotation) || rotation is < 0 or > 3 ||
                !Number(fields[5], out int sizeX) || !Number(fields[6], out int sizeY) || !Number(fields[7], out int sizeZ) ||
                sizeX <= 0 || sizeY <= 0 || sizeZ <= 0 || !Number(fields[8], out int offset))
                throw new InvalidDataException("Invalid POIS reply row.");
            pois.Add(new GameLinkPoi(fields[0], x, y, z, rotation, sizeX, sizeY, sizeZ, offset));
        }
        if (pois.Count != count) throw new InvalidDataException("Incomplete POIS reply file.");
        return pois;
    }

    public static void Delete(string path)
    {
        try { File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static bool ValidName(string name) => !string.IsNullOrWhiteSpace(name) && !name.Any(char.IsControl);

    private static bool Number(string text, out int value) =>
        int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value);
}
