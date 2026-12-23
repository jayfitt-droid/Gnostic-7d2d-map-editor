using System.Windows.Media;

namespace MapEditor.App;

public static class ExportHeaderArtwork
{
    public static Geometry Land { get; } = Make("F1 M5,57 L61,82 117,57 61,35 Z M5,57 V65 L61,90 117,65 V57");
    public static Geometry TerrainLines { get; } = Make("M17,59 L28,55 37,56 M35,65 L44,62 52,65 M76,65 L87,60 96,61");
    public static Geometry Mountain { get; } = Make("M14,53 L36,30 44,37 57,16 73,37 90,44 105,53 81,57 59,53 41,57 28,53 Z");
    public static Geometry Slopes { get; } = Make("M14,53 L36,30 32,45 27,43 22,51 Z M39,43 L46,34 53,26 50,39 46,37 42,46 Z M66,30 L73,37 90,44 85,49 71,42 Z");
    public static Geometry Snow { get; } = Make("M46,34 L57,16 69,32 61,26 58,30 54,26 Z");
    public static Geometry Trees { get; } = Make("M32,59 H38 V56 H45 L40,50 H42 L36,40 30,50 H33 L28,56 H32 Z M79,56 H84 V53 H90 L86,48 H88 L82,40 77,48 H79 L75,53 H79 Z");
    public static Geometry Route { get; } = Make("M63,52 C48,56 49,59 62,61 C78,64 64,69 57,73");
    public static Geometry Arrow { get; } = Make("M94,6 L110,22 H100 V41 H88 V22 H78 Z");
    public static Geometry Sparks { get; } = Make("M9,31 H17 M13,27 V35 M35,12 H41 M38,9 V15 M112,77 H118 M115,74 V80");

    private static Geometry Make(string path)
    {
        var geometry = Geometry.Parse(path);
        geometry.Freeze();
        return geometry;
    }
}
