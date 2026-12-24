using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace MapEditor.App;

/// <summary>An image with rounded corners. The radius is inherited, so a control can set it for the picture in its template.</summary>
public sealed class RoundedImage : Image
{
    public static readonly DependencyProperty RadiusProperty = DependencyProperty.RegisterAttached("Radius", typeof(double), typeof(RoundedImage),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsRender));

    public static double GetRadius(DependencyObject element) => (double)element.GetValue(RadiusProperty);
    public static void SetRadius(DependencyObject element, double value) => element.SetValue(RadiusProperty, value);

    protected override void OnRender(DrawingContext dc)
    {
        double radius = GetRadius(this);
        if (radius > 0) dc.PushClip(new RectangleGeometry(new Rect(RenderSize), radius, radius));
        base.OnRender(dc);
        if (radius > 0) dc.Pop();
    }
}
