using System.Windows.Media;

namespace MapEditor.App;

public static class WhatsNewHeaderArtwork
{
    public static Geometry LandOutline { get; } = Make("M0.5,57.3 L60,32 119.7,57.3 119.7,67 60,92.4 0.5,67 Z");

    public static Geometry LandTop { get; } = Make("M0.5,57.3 L60,32 119.7,57.3 60,82.7 Z M40.2,57.3 L60,48.8 79.8,57.3 60,65.8 Z");

    public static Geometry LandLeft { get; } = Make("M0.5,57.3 L60,82.7 60,92.4 0.5,67 Z");

    public static Geometry LandRight { get; } = Make("M60,82.7 L119.7,57.3 119.7,67 60,92.4 Z");

    public static Geometry LandLines { get; } = Make(
        "M0.5,57.3 L60,82.7 119.7,57.3 M60,82.7 L60,92.4 M20.3,65.8 L20.3,75.5 M40.2,74.2 L40.2,83.9 M79.9,74.2 " +
        "L79.9,83.9 M99.8,65.8 L99.8,75.5 M20.3,65.8 L40.2,57.3 20.3,48.8 M60,48.8 L79.8,40.4 M40.2,74.2 L60,65.8 " +
        "79.9,74.2 M79.8,57.3 L100,48.8 M99.8,65.8 L79.8,57.3 M60,48.8 L40.2,40.4");

    public static Geometry Gap { get; } = Make(
        "M40.2,57.3 L60,48.8 79.8,57.3 60,65.8 Z M39.3,49 L39.3,56.9 M80.9,49 L80.9,56.9 M60,57.2 L60,65.8");

    public static Geometry TileOutline { get; } = Make("M39.2,37.5 L60,28.5 80.9,37.5 80.9,48.5 60,57.2 39.2,48.5 Z");

    public static Geometry TileTop { get; } = Make("M39.2,37.5 L60,28.5 80.9,37.5 60,46.8 Z");

    public static Geometry TileLeft { get; } = Make("M39.2,37.5 L60,46.8 60,57.2 39.2,48.5 Z");

    public static Geometry TileRight { get; } = Make("M60,46.8 L80.9,37.5 80.9,48.5 60,57.2 Z");

    public static Geometry TileLines { get; } = Make("M39.2,37.5 L60,46.8 80.9,37.5 M60,46.8 L60,57.2");

    public static Geometry Mountain { get; } = Make("M42,36 L51.7,20 57.5,25.8 64.9,13.4 78,36 61.8,41.5 49.5,38 Z");

    public static Geometry Slopes { get; } = Make(
        "M42,36 L47.2,27.5 50,26.4 49.8,30.8 53.5,30 51.8,35.4 57.5,25.8 62.2,23.6 62.2,27.6 66.6,27.2 61.2,40.5 " +
        "49.5,38 Z");

    public static Geometry Snow { get; } = Make(
        "M51.7,20 L47.2,27.8 50.6,26.4 51,27.8 52.6,25.4 57.5,25.8 Z M64.9,13.4 L57.5,25.5 62,23.6 63.9,26 65.7,22.6 " +
        "72.2,27 Z");

    public static Geometry Ridge { get; } = Make("M42,36 L51.7,20 57.5,25.8 64.9,13.4 78,36");

    public static Geometry Trees { get; } = Make(
        "M23.3,38.5 L17.8,49 20,49 15.8,55.4 22.2,55.4 22.2,58.4 25.2,58.4 25.2,55.4 30.8,55.4 26.6,49 28.8,49 Z " +
        "M34.6,48.2 L30.3,55.5 32,55.5 28.1,61 33.6,61 33.6,64 35.7,64 35.7,61 40.2,61 37,55.5 38.9,55.5 Z M95,42.6 " +
        "L89.5,52.8 91.5,52.8 87.5,59.4 94,59.4 94,63 97,63 97,59.4 102.6,59.4 98.5,52.8 100.7,52.8 Z");

    public static Geometry Crosses { get; } = Make(
        "M31.3,9.3 H37.9 M34.6,6 V12.6 M1.9,30 H10.5 M6.2,25.7 V34.3 M115.4,42.3 H122 M118.7,39 V45.6 M12.3,79.1 H17.1 " +
        "M14.7,76.7 V81.5 M96.3,82.9 H104.9 M100.6,78.6 V87.2");

    public static Geometry Stars { get; } = Make(
        "M97.9,2.1 Q100,19 113.6,21.6 Q100,24.2 97.9,41.1 Q95.8,24.2 82.2,21.6 Q95.8,19 97.9,2.1 Z M117.8,0 Q118.8,8.1 " +
        "125,9.3 Q118.8,10.5 117.8,18.6 Q116.8,10.5 110.6,9.3 Q116.8,8.1 117.8,0 Z M13.8,6.8 Q14.8,14.7 21.1,15.9 " +
        "Q14.8,17.1 13.8,25 Q12.8,17.1 6.5,15.9 Q12.8,14.7 13.8,6.8 Z");

    private static Geometry Make(string path)
    {
        var geometry = Geometry.Parse(path);
        geometry.Freeze();
        return geometry;
    }
}
