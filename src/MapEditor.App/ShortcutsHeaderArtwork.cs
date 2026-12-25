using System.Windows.Media;

namespace MapEditor.App;

/// <summary>A keyboard on a stand. The banner tilts the keyboard; the stand is drawn in the tilted position.</summary>
public static class ShortcutsHeaderArtwork
{
    public static Geometry Stand { get; } = Make("M8,70 L72,92 L133,66 M8,76 L72,98 L132,72");

    public static Geometry Body { get; } = Make(
        "M7,0 H109 Q116,0 116,7 V51 Q116,58 109,58 H7 Q0,58 0,51 V7 Q0,0 7,0 Z");

    public static Geometry Keys { get; } = Make(string.Join(" ",
        from top in new[] { 8, 19, 30 }
        from column in Enumerable.Range(0, 8)
        select FormattableString.Invariant($"M{10 + column * 12.5},{top} h8.5 v7.5 h-8.5 Z")) + " M27,42 H89 V49 H27 Z");

    private static Geometry Make(string path)
    {
        var geometry = Geometry.Parse(path);
        geometry.Freeze();
        return geometry;
    }
}
