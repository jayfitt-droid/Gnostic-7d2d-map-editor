using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using MapEditor.Core.Rendering;

namespace MapEditor.App;

public sealed class BiomePieConverter : IValueConverter
{
    private const double Radius = 59.5;
    private static readonly Point Centre = new(60, 60);

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var wedges = new List<Wedge>();
        if (value is not IReadOnlyList<WorldStatsViewModel.ShareRow> shares) return wedges;

        var slices = PieSlices.FromShares(shares.Select(share => share.Percent).ToArray());
        for (int i = 0; i < slices.Count; i++)
        {
            var slice = slices[i];
            if (slice.SweepAngle <= 0) continue;

            var share = shares[i];
            var geometry = CreateGeometry(slice);
            geometry.Freeze();
            wedges.Add(new Wedge(geometry, share.Color, string.Create(culture, $"{share.Label} {share.Percent:0.0}%")));
        }
        return wedges;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();

    private static Geometry CreateGeometry(PieSlice slice)
    {
        if (slice.SweepAngle == 360) return new EllipseGeometry(Centre, Radius, Radius);

        var geometry = new StreamGeometry();
        using (var context = geometry.Open())
        {
            context.BeginFigure(Centre, isFilled: true, isClosed: true);
            context.LineTo(PointAt(slice.StartAngle), isStroked: true, isSmoothJoin: false);
            // Two half arcs: an arc whose ends nearly meet (a slice just under 360 degrees) can draw nothing.
            double middle = slice.StartAngle + slice.SweepAngle / 2;
            foreach (double end in new[] { middle, slice.StartAngle + slice.SweepAngle })
                context.ArcTo(PointAt(end), new Size(Radius, Radius), rotationAngle: 0, isLargeArc: false,
                    sweepDirection: SweepDirection.Clockwise, isStroked: true, isSmoothJoin: false);
        }
        return geometry;
    }

    private static Point PointAt(double angle)
    {
        double radians = angle * (Math.PI / 180);
        return new Point(Centre.X + Radius * Math.Sin(radians), Centre.Y - Radius * Math.Cos(radians));
    }

    private sealed record Wedge(Geometry Geometry, uint Color, string Tooltip);
}
