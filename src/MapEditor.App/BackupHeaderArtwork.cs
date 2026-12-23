using System.Windows.Media;

namespace MapEditor.App;

public static class BackupHeaderArtwork
{
    public static Geometry Box { get; } = Make(
        "M5,44 L59,22 113,44 59,67 Z M5,44 V54 L59,77 113,54 V44 M9,56 V73 L59,95 109,73 V56 M59,67 V95 " +
        "M26,70 L42,77 V82 L26,75 Z M23,47 L35,42 45,46 52,43 M69,50 L79,46 90,49 M6,19 H14 M10,15 V23 M88,15 H96 M92,11 V19 " +
        "M1,80 H8 M4.5,76.5 V83.5 M118,27 H124 M121,24 V30");

    public static Geometry Mountain { get; } = Make(
        "M14,41 L37,18 48,28 60,7 87,38 60,32 49,38 31,36 Z");

    public static Geometry Snow { get; } = Make("M51,23 L60,7 72,21 64,17 60,20 57,15 Z");

    public static Geometry Route { get; } = Make("M62,36 C45,43 69,41 65,48 C61,53 39,53 58,62");

    public static Geometry Shield { get; } = Make("M80,49 Q92,47 101,41 Q110,47 122,49 V64 Q122,80 101,91 Q80,80 80,64 Z");

    public static Geometry Check { get; } = Make("M90,65 L98,72 112,57");

    private static Geometry Make(string path)
    {
        var geometry = Geometry.Parse(path);
        geometry.Freeze();
        return geometry;
    }
}
