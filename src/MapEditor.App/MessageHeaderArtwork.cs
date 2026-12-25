using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace MapEditor.App;

/// <summary>The picture in a message box: one for the kind of message, or one of the two that belong to a single question.</summary>
public enum MessageArtwork
{
    OfKind,

    /// <summary>For "Save changes?" only.</summary>
    Disk,

    /// <summary>For "Generate terrain?" only.</summary>
    Mountains,
}

/// <summary>Vector artwork for <see cref="ThemedMessageBox"/>, on a tile of 134 x 98.</summary>
internal static class MessageHeaderArtwork
{
    private const string Accent = "AccentTextFillColorPrimaryBrush";
    private const string Surface = "SolidBackgroundFillColorBaseBrush";

    private static readonly Geometry Slab = Make("M2,65 L70,42 132,65 70,88 Z");
    private static readonly Geometry SlabEdge = Make("M2,71 L70,94 132,71");

    private static readonly Geometry DiskBody = Make("M29.5,12.5 L80.5,4.5 99,19 105,70 38.5,77 Z");
    private static readonly Geometry DiskParts = Make("F0 M40.5,11 L74.5,5.5 78,27.5 43.5,33 Z M64,12.5 L66,24 71,23 69,11.5 Z M44.5,47 L92,40.5 96,69.5 47.5,76 Z");
    private static readonly Geometry DiskLines = Make("M54,55.5 L84,51.5 M55.5,63.5 L73.5,61");
    private static readonly Geometry DiskBadge = Make("M113.5,61 A14,14 0 1 1 85.5,61 A14,14 0 1 1 113.5,61 Z");
    private static readonly Geometry DiskCheck = Make("M92.5,61.5 L97.5,66.5 106.5,56");

    private static readonly Geometry SmallPeak = Make("M11.5,61.5 L42.5,20.5 55.5,35.5 36,69 Z");
    private static readonly Geometry SmallSlope = Make("M11.5,61.5 L42.5,20.5 40,49.5 Z");
    private static readonly Geometry BigPeak = Make("M36,69 L77,2.5 125,61.5 70.5,80.5 Z");
    private static readonly Geometry BigSlope = Make("M68,44 L75,36 98,28.5 125,61.5 70.5,80.5 Z");
    private static readonly Geometry BigRidge = Make("M75,36 L68,44 70.5,80.5");
    private static readonly Geometry BigSnow = Make("M55.5,35.5 L77,2.5 98,28.5 82,23.5 77,34.5 71,26 Z");
    private static readonly Geometry Sparks = Make("M8,23.5 H25 M16.5,15 V32 M105.5,11 H117.5 M111.5,5 V17");

    private static readonly Geometry Disc = Make("M98,37 A31,31 0 1 1 36,37 A31,31 0 1 1 98,37 Z");
    private static readonly Geometry Triangle = Make("M67,5 L104,67 H30 Z");
    private static readonly Geometry QuestionMark = Make("M57,30 A10.5,10.5 0 1 1 72.5,38.5 C68.5,41 67,43 67,46 M67,55 V55.4");
    private static readonly Geometry InfoMark = Make("M67,34 V54 M67,21 V21.4");
    private static readonly Geometry ErrorMark = Make("M56,26 L78,48 M78,26 L56,48");
    private static readonly Geometry WarningMark = Make("M67,27 V45 M67,56 V56.4");

    public static FrameworkElement Build(MessageArtwork artwork, MessageBoxImage kind)
    {
        var canvas = new Canvas { Width = 134, Height = 98 };

        void Fill(Geometry shape, string brush, double opacity = 1) => Add(new Path { Data = shape, Opacity = opacity }, Shape.FillProperty, brush);
        void Line(Geometry shape, string brush, double width = 1.8, double opacity = 1) => Add(new Path
        {
            Data = shape, StrokeThickness = width, Opacity = opacity, StrokeLineJoin = PenLineJoin.Round,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
        }, Shape.StrokeProperty, brush);
        void Add(Path path, DependencyProperty property, string brush)
        {
            path.SetResourceReference(property, brush);
            canvas.Children.Add(path);
        }
        // Solid, so the lines behind it don't show through, with a tint and an outline.
        void Solid(Geometry shape, string brush, double tint)
        {
            Fill(shape, Surface);
            Fill(shape, brush, tint);
            Line(shape, brush);
        }

        Solid(Slab, Accent, 0.2);
        Line(SlabEdge, Accent, opacity: 0.55);
        switch (artwork)
        {
            case MessageArtwork.Disk:
                Solid(DiskBody, Accent, 0.3);
                Fill(DiskParts, Accent);
                Line(DiskLines, Surface);
                Solid(DiskBadge, Accent, 0.2);
                Line(DiskCheck, Accent, 2.6);
                break;
            case MessageArtwork.Mountains:
                Solid(SmallPeak, Accent, 0.3);
                Fill(SmallSlope, Accent, 0.4);
                Solid(BigPeak, Accent, 0.3);
                Fill(BigSlope, Accent, 0.4);
                canvas.Children.Add(new Path { Data = BigSnow, Fill = Brushes.White });
                Line(BigRidge, Accent);
                Line(BigPeak, Accent);
                Line(Sparks, Accent);
                break;
            default:
                var (shape, mark, brush) = kind switch
                {
                    MessageBoxImage.Error => (Disc, ErrorMark, "SystemFillColorCriticalBrush"),
                    MessageBoxImage.Warning => (Triangle, WarningMark, "SystemFillColorCautionBrush"),
                    MessageBoxImage.Question => (Disc, QuestionMark, Accent),
                    _ => (Disc, InfoMark, Accent),
                };
                Solid(shape, brush, 0.24);
                Line(mark, brush, 5);
                break;
        }
        return new Viewbox { Width = 130, Height = 95, Child = canvas };
    }

    private static Geometry Make(string path)
    {
        var geometry = Geometry.Parse(path);
        geometry.Freeze();
        return geometry;
    }
}
