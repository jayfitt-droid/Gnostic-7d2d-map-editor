using System.Windows;
using System.Windows.Media;
using MapEditor.Core.Tips;

namespace MapEditor.App;

/// <summary>Vector pictures of the What's new cards, in fixed colours that work on light and dark cards.</summary>
public static class WhatsNewCardArtwork
{
    public const double Width = 116;
    public const double Height = 90;

    /// <summary>The corners around the POI group. They are apart from the picture because they follow the accent colour.</summary>
    public static Geometry Selection { get; } = Parse("M15.2,32.1 L1.8,37.8 1.8,44.2 M101.1,32.1 L114.5,37.8 114.5,44.2 M1.8,63.1 L1.8,69.3 16.3,75.5 M114.5,63.1 L114.5,69.3 100,75.5");

    public static Brush For(WhatsNewPicture picture) => picture switch
    {
        WhatsNewPicture.PoiGroup => PoiGroup(),
        WhatsNewPicture.BiomeUnderTown => BiomeUnderTown(),
        WhatsNewPicture.WorldBackup => WorldBackup(),
        _ => throw new ArgumentOutOfRangeException(nameof(picture)),
    };

    private static Brush PoiGroup() => Picture(
    [
        Fill("#92BE7A", "M4.3,53.8 L58.2,30 112,53.8 58.2,77.6 Z"),
        Fill("#50795F", "M4.3,53.8 L58.2,77.6 58.2,86 4.3,62.2 Z"),
        Fill("#375347", "M112,53.8 L112,62.2 58.2,86 58.2,77.6 Z"),
        Fill("#56676B", "M23.4,62.2 L31,65.5 51.6,56.4 44,53.1 Z M80,67 L87.6,63.3 63.6,52.6 56,56.4 Z"),
        Line("#FDEBB0", "M25.7,63.3 L29.2,61.8 M31.3,60.8 L34.8,59.3 M68,58.8 L71.2,60.2 M73.1,61.2 L76.5,62.7 M78.6,63.6 L82.1,65.1", 1.1),
        Fill("#4D000000", "M24.4,47.3 A7.2 2.8 0 1 1 38.8 47.3 A7.2 2.8 0 1 1 24.4 47.3 Z M18.5,53.7 A5.6 1.9 0 1 1 29.7 53.7 A5.6 1.9 0 1 1 18.5 53.7 Z M88.4,52.5 A8.2 2.8 0 1 1 104.8 52.5 A8.2 2.8 0 1 1 88.4 52.5 Z M48.8,66.6 L54.1,70.4 65.1,65.6 59.6,62.8 Z M76.4,57 L82.4,60.2 97.6,53.8 91.6,50.8 Z"),
        Fill("#512F33", "M27.8,43.8 H30.9 V47.7 H27.8 Z M92.4,48.8 H95.6 V52.5 H92.4 Z"),
        Fill("#A5D985", "M29.5,18.4 L22.8,31.6 25.3,31.6 19.9,42.8 29.5,44.6 Z M94,22.4 L87.3,36.3 89.6,36.3 84.6,47.3 94,49.6 Z"),
        Fill("#458866", "M29.5,18.4 L36.2,31.6 33.7,31.6 39.1,42.2 29.5,44.6 Z M94,22.4 L100.8,36.3 98.6,36.3 103.6,47.1 94,49.6 Z"),
        Fill("#512F33", "M21,50.8 H23.2 V53.8 H21 Z"),
        Fill("#A5D985", "M22.4,32.8 L17.5,42.2 19.2,42.2 15.7,49.8 22.4,51.8 Z"),
        Fill("#458866", "M22.4,32.8 L27,42.2 25.4,42.2 28.8,49.6 22.4,51.8 Z"),
        Fill("#FEEAC9", "M34.9,22.3 L44.3,13.8 53.3,29.8 53.3,46.3 34.9,38.8 Z"),
        Fill("#BDAC9A", "M53.3,29.8 L71.8,22.3 71.8,38.8 53.3,46.3 Z"),
        Fill("#434C61", "M40.6,29.4 L46.3,31.6 46.3,42.8 40.6,40.3 Z M58,34.3 L62.5,32.1 62.5,38.8 58,40.8 Z M64.4,31.3 L68.8,29.3 68.8,36.3 64.4,38.3 Z"),
        Fill("#C76246", "M44.3,12.2 L62.6,4 74,21 54.9,29.8 Z"),
        Line("#FDAF7A", "M33.4,22 L44.3,12.2", 0.8),
        Line("#FFF1E6", "M34,23 L44.3,13.8 54.2,30.2", 1.3),
        Fill("#FEEAC9", "M60.6,36.8 L68.3,29.3 76.4,43.5 76.4,57 60.6,50.3 Z"),
        Fill("#C4B1A1", "M76.4,43.5 L91.6,36.3 91.6,50.6 76.4,57 Z"),
        Fill("#434C61", "M65.3,42.8 L70.2,45 70.2,54 65.3,51.8 Z M79.8,46.8 L83.8,45 83.8,50.8 79.8,52.5 Z M85.7,43.8 L89.6,42 89.6,47.8 85.7,49.5 Z"),
        Fill("#567993", "M68.4,28.5 L83.8,21.2 93.1,35.8 76.9,43.2 Z"),
        Line("#8CC0EA", "M59.4,36.5 L68.4,28.5", 0.8),
        Line("#FFF1E6", "M59.8,37.5 L68.3,29.7 76.6,43.6", 1.3),
        Fill("#FEEAC9", "M34.1,48.3 L41.4,41.8 48.6,54.3 48.6,67 34.1,60.8 Z"),
        Fill("#C4B1A1", "M48.6,54.3 L62.8,48.3 62.8,60.6 48.6,67 Z"),
        Fill("#434C61", "M38.8,53.8 L43.3,55.8 43.3,64 38.8,62 Z M52,57.2 L55.6,55.6 55.6,60.8 52,62.5 Z M57.4,54.3 L60.9,52.7 60.9,58 57.4,59.6 Z"),
        Fill("#D67A52", "M41.4,40.6 L55.7,34.3 64.4,47.4 49.6,54.2 Z"),
        Line("#FDAF7A", "M33,48.1 L41.4,40.6", 0.8),
        Line("#FFF1E6", "M33.4,49 L41.4,41.8 49.1,54.4", 1.3),
        Fill("#4D000000", "M61.1,69.2 A4.7 1.7 0 1 1 70.5 69.2 A4.7 1.7 0 1 1 61.1 69.2 Z"),
        Fill("#512F33", "M63,66.6 H65 V69.2 H63 Z"),
        Fill("#A5D985", "M64.1,52 L60.3,59.3 61.5,59.3 58.7,66 64.1,67.6 Z"),
        Fill("#458866", "M64.1,52 L68,59.3 66.8,59.3 69.4,65.8 64.1,67.6 Z"),
    ]);

    private static Brush BiomeUnderTown() => Picture(
    [
        Fill("#EDAD61", "M4.3,54 L58.2,30.2 112,54 58.2,77.8 Z"),
        Fill("#9E6943", "M4.3,54 L58.2,77.8 58.2,86.4 4.3,62.6 Z"),
        Fill("#6F96B0", "M112,54 L112,62.6 58.2,86.4 58.2,77.8 Z"),
        Fill("#C8E8F3", "M70.6,35.7 L112,54 58.2,77.8 51.2,74.7 61.6,65 54.1,54 61.6,40 Z"),
        Fill("#8A8270", "M23.8,62.6 L29.2,65 55.6,53.4 50.2,51 Z M69.6,42.2 L75.2,38.8 81.4,41.8 74.6,45 Z"),
        Fill("#59000000", "M35.7,47 L35.7,48.6 53.6,56.2 59.6,58.4 74.6,51.8 70.8,45 Z"),
        Fill("#FED487", "M28.1,21.8 A6 6 0 1 1 40.1 21.8 A6 6 0 1 1 28.1 21.8 Z"),
        Fill("#FEEAC9", "M35.7,31 L44.6,23.2 53.6,38 53.6,54.2 35.7,47 Z"),
        Fill("#BDAC9A", "M53.6,38 L70.8,30.5 70.8,46.7 53.6,54.2 Z"),
        Fill("#434C61", "M41.3,37.6 L46.8,40 46.8,50.7 41.3,48.4 Z M57.7,42 L62.2,40 62.2,46.4 57.7,48.5 Z M64.4,38.7 L68.6,36.8 68.6,43.2 64.4,45.3 Z"),
        Fill("#CE7046", "M44.6,21.2 L62.2,13.2 73.1,29.6 54.8,38 Z"),
        Line("#FDAF7A", "M34,31 L44.6,21.2", 0.8),
        Line("#FFF1E6", "M34.6,32 L44.6,22.8 54.2,38.2", 1.3),
        Round("#528A68", "M24.6,27.8 V54.3 M16.2,33.8 V37.5 C16.2,41.5 18.6,43.6 24.6,43.6 M32.9,38.4 V40.5 C32.9,44.5 30.1,46.8 24.6,46.8", 4.3),
        Round("#ADE4FD", "M76,5 V22 M68.8,8.6 L83.2,18.4 M83.2,8.6 L68.8,18.4", 2.2),
        Fill("#40000000", "M84,51.7 A9.4 3.2 0 1 1 102.8 51.7 A9.4 3.2 0 1 1 84 51.7 Z M70.1,64.8 A7 2.4 0 1 1 84.1 64.8 A7 2.4 0 1 1 70.1 64.8 Z"),
        Fill("#5E3A35", "M88.6,47 H92.2 V51.7 H88.6 Z M73.5,61 H76.3 V64.9 H73.5 Z"),
        Fill("#F2FFFF", "M90.6,17.6 L82.6,33 85.4,33 79.8,45.5 90.6,48.4 Z"),
        Fill("#83AECB", "M90.6,17.6 L98.2,33 95.6,33 101.4,45.5 90.6,48.4 Z"),
        Fill("#F8FFFF", "M74.9,39 L69.1,50.2 71.1,50.2 66.6,60.2 74.9,62.2 Z"),
        Fill("#83AECB", "M74.9,39 L80.6,50.2 78.6,50.2 83,60 74.9,62.2 Z"),
    ]);

    private static Brush WorldBackup() => Picture(
    [
        Fill("#689EC3", "M4.3,46.7 L58.2,22.9 112,46.7 58.2,70.5 Z"),
        Fill("#38688F", "M4.3,46.7 L58.2,70.5 58.2,79.1 4.3,55.3 Z"),
        Fill("#284362", "M112,46.7 L112,55.3 58.2,79.1 58.2,70.5 Z"),
        Fill("#A3C673", "M20.1,51.5 L40.4,61.1 57.1,55.3 71.6,57.5 81.6,53.5 61.6,46.5 31.6,46.5 Z"),
        Line("#B5DBF5", "M17.6,48 L20.6,49.3 M30.7,53.7 L33.9,55.1 M37.2,56.5 L40.5,57.9 M43.8,59.4 L47,60.7 M50.4,62.1 L53.7,63.5 M57,65 L58.4,65.9 60.1,65.3 M63.7,64 L66.8,62.5 M70.6,60.8 L73.8,59.4", 1.4),
        Fill("#D88D38", "M24.6,52.5 V14.3 Q24.6,10.9 28,10.9 H46.2 L53.4,18.1 H85.6 V49.5 Z"),
        Fill("#FEEFD5", "M29.4,20.5 H82 V40.5 H29.4 Z"),
        Fill("#FBBD5B", "M30.6,26.5 L95.1,26.5 87.6,52.7 24.6,52.7 23.6,50.3 Z"),
        Fill("#FEDA8C", "M30.6,26.5 L95.1,26.5 94.4,28.9 33.1,28.9 25.8,50.8 23.6,50.3 Z"),
        Fill("#8F5738", "M50.6,27.7 L60.4,27.7 54.6,52.7 44.9,52.7 Z"),
        Line("#FEEAA5", "M51.3,28.5 L54.7,29.3 M56.1,30.8 L59.5,31.6 M50.3,33.1 L53.7,33.9 M55,35.4 L58.4,36.2 M49.2,37.8 L52.6,38.6 M53.9,40 L57.3,40.8 M48.2,42.4 L51.6,43.2 M52.8,44.5 L56.2,45.3 M47.1,47 L50.5,47.8 M51.7,49.1 L55.1,49.9 M46.1,51.7 L49.5,52.5 M50.6,53.7 L54,54.5", 2.2),
        Fill("#84D6D2", "M63,48.1 A20.2 20.2 0 1 1 103.4 48.1 A20.2 20.2 0 1 1 63 48.1 Z"),
        Fill("#29485A", "M65.4,48.1 A17.8 17.8 0 1 1 101 48.1 A17.8 17.8 0 1 1 65.4 48.1 Z"),
        Round("#AEF4E2", "M73.6,34.7 V43.3 H81.6 M74.2,42.9 A10.8 10.8 0 1 1 73.6 53.7 M83.2,41.9 V49.5 L88.2,51.9", 2.8),
    ]);

    private static DrawingBrush Picture(Drawing[] shapes)
    {
        var brush = new DrawingBrush(new DrawingGroup { Children = new DrawingCollection(shapes) })
        {
            Viewbox = new Rect(0, 0, Width, Height),
            ViewboxUnits = BrushMappingMode.Absolute,
        };
        brush.Freeze();
        return brush;
    }

    private static GeometryDrawing Fill(string colour, string path) => new(Colour(colour), null, Parse(path));

    private static GeometryDrawing Line(string colour, string path, double thickness) =>
        new(null, new Pen(Colour(colour), thickness), Parse(path));

    private static GeometryDrawing Round(string colour, string path, double thickness) =>
        new(null, new Pen(Colour(colour), thickness)
        {
            StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round,
        }, Parse(path));

    private static SolidColorBrush Colour(string colour) => new((Color)ColorConverter.ConvertFromString(colour));

    private static Geometry Parse(string path)
    {
        var geometry = Geometry.Parse(path);
        geometry.Freeze();
        return geometry;
    }
}
