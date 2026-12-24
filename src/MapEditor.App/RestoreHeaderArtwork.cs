using System.Windows.Media;

namespace MapEditor.App;

public static class RestoreHeaderArtwork
{
    public static Geometry Slab { get; } = Make("M4,62 L65,38 126,62 V71 L65,97 4,71 Z");

    public static Geometry Edges { get; } = Make("M4,62 L65,88 126,62 M65,88 V97");

    public static Geometry Mountain { get; } = Make("M19,60 L36,44 42,49 59,21 76,49 84,43 107,60 90,57 78,62 62,56 48,62 34,57 Z");

    public static Geometry Snow { get; } = Make("M50,36 L59,21 68,36 63,33 59,37 55,33 Z");

    public static Geometry Route { get; } = Make("M57,64 C74,62 78,68 67,71 C55,75 60,79 73,82");

    public static Geometry Clock { get; } = Make("M84,14 A19,19 0 1 1 82,30 M100,13 V24 L109,29");

    public static Geometry Arrow { get; } = Make("M79,3 L80,19 95,15 Z");

    public static Geometry Sparks { get; } = Make("M16,31 H24 M20,27 V35 M41,9 H47 M44,6 V12 M112,90 H120 M116,86 V94");

    private static Geometry Make(string path)
    {
        var geometry = Geometry.Parse(path);
        geometry.Freeze();
        return geometry;
    }
}
