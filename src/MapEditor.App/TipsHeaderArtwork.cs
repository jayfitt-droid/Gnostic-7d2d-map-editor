using System.Windows.Media;

namespace MapEditor.App;

public static class TipsHeaderArtwork
{
    private const string BulbOutline = "M55,43 C55,33 45,33 45,19 A19,19 0 0 1 83,19 C83,33 73,35 73,43 Z";

    public static Geometry Map { get; } = Make("M6,80 L45,67 52,42 15,55 Z M45,67 L80,77 86,51 52,42 Z M80,77 L114,65 122,38 86,51 Z");

    public static Geometry CentreFold { get; } = Make("M45,67 L80,77 86,51 52,42 Z");

    public static Geometry Route { get; } = Make("M20,69 C17,51 43,57 58,61 S81,69 98,57 L107,52");

    public static Geometry Destination { get; } = Make("M110,52 A3,3 0 1 1 104,52 A3,3 0 1 1 110,52 Z");

    public static Geometry Bulb { get; } = Make(BulbOutline);

    public static Geometry BulbLine { get; } = Make(BulbOutline +
        " M61,43 V27 L56,21 M67,43 V27 L72,21 M56,47 H72 V51 L67,55 H61 L56,51 Z M51,19 Q51,10 60,6 " +
        "M64,-7 V-12 M42,2 L37,-3 M86,2 L91,-3 M39,20 H33 M89,20 H95 M42,35 L37,38 M86,35 L91,38");

    public static Geometry Sparks { get; } = Make("M16,34 H24 M20,30 V38 M112,16 H118 M115,13 V19 M116,62 H124 M120,58 V66");

    private static Geometry Make(string path)
    {
        var geometry = Geometry.Parse(path);
        geometry.Freeze();
        return geometry;
    }
}
