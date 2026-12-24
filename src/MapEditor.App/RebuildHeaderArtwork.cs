using System.Windows.Media;

namespace MapEditor.App;

public static class RebuildHeaderArtwork
{
    public static Geometry Slab { get; } = Make("M2,57 L62,31 L122,57 V67 L62,93 L2,67 Z");
    public static Geometry Tiles { get; } = Make(
        "M2,57 L62,83 L122,57 M62,83 V93 M22,66 V76 M42,75 V84 M82,75 V84 M102,66 V76 " +
        "M22,66 L82,40 M42,75 L102,48 M82,75 L22,48 M102,66 L42,40");
    public static Geometry Gap { get; } = Make("M41,57 L62,48 L83,57 L62,66 Z");
    public static Geometry LiftedChunk { get; } = Make("M41,37 L62,28 L83,37 V48 L62,57 L41,48 Z M41,37 L62,46 L83,37 M62,46 V57");
    public static Geometry Mountain { get; } = Make("M42,37 L54,20 L59,26 L67,13 L82,37 L62,46 Z");
    public static Geometry Slope { get; } = Make("M42,37 L54,20 L59,26 L67,13 L62,40 Z");
    public static Geometry Snow { get; } = Make("M49,27 L54,20 L59,26 L55,24 L53,26 L52,24 Z M60,25 L67,13 L75,26 L69,22 L67,25 L65,21 Z");
    public static Geometry Trees { get; } = Make(
        "M25,38 L20,47 H22 L17,55 H23 V59 H26 V55 H32 L27,47 H30 Z " +
        "M37,48 L33,55 H35 L31,61 H36 V64 H38 V61 H43 L39,55 H41 Z " +
        "M97,42 L92,51 H94 L89,59 H95 V63 H98 V59 H105 L100,51 H102 Z");
    public static Geometry Arrows { get; } = Make("M90,22 C93,11 105,9 112,16 M113,29 C110,40 98,42 91,35");
    public static Geometry Arrowheads { get; } = Make("M117,9 L118,24 L104,21 Z M85,28 L86,43 L99,31 Z");
    public static Geometry Sparks { get; } = Make(
        "M4,30 H11 M7.5,26.5 V33.5 M34,9 H40 M37,6 V12 M118,42 H124 M121,39 V45 " +
        "M99,83 H106 M102.5,79.5 V86.5 M14,79 H19 M16.5,76.5 V81.5");

    private static Geometry Make(string path)
    {
        var geometry = Geometry.Parse(path);
        geometry.Freeze();
        return geometry;
    }
}
