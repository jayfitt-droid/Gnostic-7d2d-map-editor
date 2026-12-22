using System.Windows.Media;

namespace MapEditor.App;

public static class PackageHeaderArtwork
{
    /// <summary>The outlines of the sheets and the mountain, for a soft fill under the lines.</summary>
    public static Geometry Fill { get; } = Make(
        "F1 M2,62 L62,37 122,62 122,78 62,104 2,78 Z M32,49 L51,23 69,47 77,36 91,53 62,65 Z");

    public static Geometry Sheets { get; } = Make(
        "M2,62 L62,37 122,62 62,88 Z M2,62 L2,70 62,96 122,70 122,62 M2,70 L2,78 62,104 122,78 122,70 " +
        "M17,69 L46,56 73,68 97,57 M40,79 L61,70 88,77 M12,29 H22 M17,24 V34 M107,92 H115 M111,88 V96 M37,100 H43 M40,97 V103");

    public static Geometry Mountain { get; } = Make(
        "M32,49 L51,23 69,47 77,36 91,53 M43,34 L49,37 51,23 M71,44 L77,43 77,36");

    public static Geometry Route { get; } = Make(
        "M22,63 C35,52 51,59 64,62 S87,73 65,78");

    public static Geometry Pin { get; } = Make(
        "F0 M88,46 C82,37 74,29 74,21 A14,14 0 1 1 102,21 C102,29 94,37 88,46 Z M88,15 A6,6 0 1 0 88,27 A6,6 0 1 0 88,15 Z");

    private static Geometry Make(string path)
    {
        var geometry = Geometry.Parse(path);
        geometry.Freeze();
        return geometry;
    }
}
