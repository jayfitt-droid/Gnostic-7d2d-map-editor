using System.Windows.Media;

namespace MapEditor.App;

public static class NewWorldHeaderArtwork
{
    public static Geometry LowerLayers { get; } = Make("M12,60 L4,63 62,88 120,63 112,60 M12,66 L4,69 62,94 120,69 112,66");

    public static Geometry TopLayer { get; } = Make("M4,57 L62,32 120,57 62,82 Z");

    public static Geometry Peaks { get; } = Make("M24,58 L50,13 68,44 77,27 94,59 74,72 58,66 53,70 Z M68,44 L58,66");

    public static Geometry Slopes { get; } = Make("M50,13 L68,44 58,66 53,70 Z M77,27 L94,59 74,72 Z");

    public static Geometry Snow { get; } = Make("M41,29 L50,13 60,30 54,28 51,32 47,27 Z M69,43 L77,27 86,43 80,41 77,45 74,41 Z");

    public static Geometry Plus { get; } = Make("M96.5,18.5 H106.5 M101.5,13.5 V23.5");

    private static Geometry Make(string path)
    {
        var geometry = Geometry.Parse(path);
        geometry.Freeze();
        return geometry;
    }
}
