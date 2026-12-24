using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using MapEditor.Core.Rendering;

namespace MapEditor.App;

public sealed class BiomeDonutConverter : IValueConverter
{
    private const double OuterRadius = 59.5;
    private const double InnerRadius = 43;
    private static readonly Point Centre = new(60, 60);

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var wedges = new List<Wedge>();
        if (value is not IReadOnlyList<WorldStatsViewModel.ShareRow> shares) return wedges;

        var slices = PieSlices.DonutFromShares(shares.Select(share => share.Percent).ToArray());
        for (int i = 0; i < slices.Count; i++)
        {
            var slice = slices[i];
            if (slice.SweepAngle <= 0) continue;

            var share = shares[i];
            var geometry = CreateGeometry(slice);
            geometry.Freeze();
            string tooltip = string.Create(culture, $"{share.Label} {share.Percent:0.0}%");
            if (share.ColorCodeLine is { } code) tooltip += "\n" + code;
            wedges.Add(new Wedge(geometry, share.Color, tooltip));
        }
        return wedges;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();

    private static Geometry CreateGeometry(PieSlice slice)
    {
        if (slice.SweepAngle == 360)
        {
            return new CombinedGeometry(GeometryCombineMode.Exclude,
                new EllipseGeometry(Centre, OuterRadius, OuterRadius),
                new EllipseGeometry(Centre, InnerRadius, InnerRadius));
        }

        var geometry = new StreamGeometry();
        using (var context = geometry.Open())
        {
            double start = slice.StartAngle;
            double middle = start + slice.SweepAngle / 2;
            double end = start + slice.SweepAngle;
            context.BeginFigure(PointAt(start, OuterRadius), isFilled: true, isClosed: true);
            // Two half arcs keep a segment with close endpoints from disappearing.
            ArcTo(context, middle, OuterRadius, SweepDirection.Clockwise);
            ArcTo(context, end, OuterRadius, SweepDirection.Clockwise);
            context.LineTo(PointAt(end, InnerRadius), isStroked: true, isSmoothJoin: false);
            ArcTo(context, middle, InnerRadius, SweepDirection.Counterclockwise);
            ArcTo(context, start, InnerRadius, SweepDirection.Counterclockwise);
        }
        return geometry;
    }

    private static void ArcTo(StreamGeometryContext context, double angle, double radius, SweepDirection direction) =>
        context.ArcTo(PointAt(angle, radius), new Size(radius, radius), rotationAngle: 0, isLargeArc: false,
            direction, isStroked: true, isSmoothJoin: false);

    private static Point PointAt(double angle, double radius)
    {
        double radians = angle * (Math.PI / 180);
        return new Point(Centre.X + radius * Math.Sin(radians), Centre.Y - radius * Math.Cos(radians));
    }

    private sealed record Wedge(Geometry Geometry, uint Color, string Tooltip);
}
