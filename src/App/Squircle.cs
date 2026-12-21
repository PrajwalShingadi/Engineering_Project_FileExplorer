namespace ProjectFileTracker.Desktop;

/// <summary>
/// Smooth corners. A plain rounded corner is a quarter circle: where it meets the straight edge its curve jumps from
/// none to full, and the eye sees a kink. Here the curve eases in over a longer stretch (Figma's method, "Desperately
/// seeking squircles", 2018): each corner is a Bézier curve, a shorter arc and another Bézier curve. Smoothing 0 is a
/// plain rounded corner; 0.6 is what the app uses. A radius of half the height gives an exact capsule.
/// </summary>
public static class Squircle
{
    public const double Smooth = 0.6;
    private static readonly Dictionary<(double, double, double, double, double, double, double), Geometry> Cache = new();

    /// <summary>The shape of a rectangle with smooth corners, frozen and cached by size.</summary>
    public static Geometry Shape(Rect rect, CornerRadius radius, double smoothing = Smooth)
    {
        if (rect.Width <= 0 || rect.Height <= 0) return Geometry.Empty;
        var key = (Math.Round(rect.Width, 2), Math.Round(rect.Height, 2), radius.TopLeft, radius.TopRight, radius.BottomRight, radius.BottomLeft, smoothing);
        if (!Cache.TryGetValue(key, out var shape))
        {
            if (Cache.Count > 2000) Cache.Clear();
            shape = Build(rect.Width, rect.Height, radius, smoothing);
            Cache[key] = shape;
        }
        if (rect.X == 0 && rect.Y == 0) return shape;
        var moved = new GeometryGroup { Children = { shape }, Transform = new TranslateTransform(rect.X, rect.Y) };
        moved.Freeze();
        return moved;
    }

    public static Geometry Shape(Rect rect, double radius, double smoothing = Smooth) => Shape(rect, new CornerRadius(radius), smoothing);

    /// <summary>A capsule: ends as round as the height allows.</summary>
    public static Geometry Capsule(Rect rect) => Shape(rect, Math.Min(rect.Width, rect.Height) / 2, 0);

    /// <summary>Fills and outlines a smooth rectangle. The outline is drawn inside the rectangle, so it stays crisp.</summary>
    public static void Draw(DrawingContext dc, Brush? fill, Pen? pen, Rect rect, double radius, double smoothing = Smooth)
    {
        var inset = pen is null ? 0 : pen.Thickness / 2;
        var r = new Rect(rect.X + inset, rect.Y + inset, Math.Max(0, rect.Width - 2 * inset), Math.Max(0, rect.Height - 2 * inset));
        dc.DrawGeometry(fill, pen, Shape(r, Math.Max(0, radius - inset), smoothing));
    }

    private record struct Corner(double A, double B, double C, double D, double P, double Arc, double R);

    private static Corner Measure(double radius, double smoothing, double budget)
    {
        var r = Math.Min(radius, budget);
        if (r <= 0) return new Corner(0, 0, 0, 0, 0, 0, 0);
        var s = Math.Min(smoothing, Math.Max(0, budget / r - 1));
        var p = Math.Min((1 + s) * r, budget);
        var arcMeasure = 90 * (1 - s);
        var arc = Math.Sin(Rad(arcMeasure / 2)) * r * Math.Sqrt(2);
        var alpha = (90 - arcMeasure) / 2;
        var p3ToP4 = r * Math.Tan(Rad(alpha / 2));
        var beta = 45 * s;
        var c = p3ToP4 * Math.Cos(Rad(beta));
        var d = c * Math.Tan(Rad(beta));
        var b = (p - arc - c - d) / 3;
        return new Corner(2 * b, b, c, d, p, arc, r);
    }

    private static double Rad(double degrees) => degrees * Math.PI / 180;

    private static Geometry Build(double w, double h, CornerRadius radius, double smoothing)
    {
        var budget = Math.Min(w, h) / 2;
        var tr = Measure(radius.TopRight, smoothing, budget);
        var br = Measure(radius.BottomRight, smoothing, budget);
        var bl = Measure(radius.BottomLeft, smoothing, budget);
        var tl = Measure(radius.TopLeft, smoothing, budget);

        var geometry = new StreamGeometry();
        using (var g = geometry.Open())
        {
            g.BeginFigure(new Point(w - tr.P, 0), true, true);
            Draw(g, new Point(w - tr.P, 0), tr, 0);
            g.LineTo(new Point(w, h - br.P), true, true);
            Draw(g, new Point(w, h - br.P), br, 1);
            g.LineTo(new Point(bl.P, h), true, true);
            Draw(g, new Point(bl.P, h), bl, 2);
            g.LineTo(new Point(0, tl.P), true, true);
            Draw(g, new Point(0, tl.P), tl, 3);
            g.LineTo(new Point(w - tr.P, 0), true, true);
        }
        geometry.Freeze();
        return geometry;
    }

    /// <summary>One corner, worked out for the top right and turned a quarter clockwise for each next corner.</summary>
    private static void Draw(StreamGeometryContext g, Point start, Corner k, int quarter)
    {
        if (k.R <= 0) return;
        Vector Turn(double x, double y)
        {
            for (var i = 0; i < quarter; i++) (x, y) = (-y, x);
            return new Vector(x, y);
        }
        var (a, b, c, d) = (k.A, k.B, k.C, k.D);
        var p1 = start + Turn(a + b + c, d);
        g.BezierTo(start + Turn(a, 0), start + Turn(a + b, 0), p1, true, true);
        var p2 = p1 + Turn(k.Arc, k.Arc);
        g.ArcTo(p2, new Size(k.R, k.R), 0, false, SweepDirection.Clockwise, true, true);
        g.BezierTo(p2 + Turn(d, c), p2 + Turn(d, b + c), p2 + Turn(d, a + b + c), true, true);
    }
}

/// <summary>
/// A border with smooth corners, used in place of <see cref="Border"/> wherever a corner shows. The outline is drawn
/// inside the edge, and the content can be cut to the shape.
/// </summary>
public class SquircleBorder : Decorator
{
    public static readonly DependencyProperty BackgroundProperty = DependencyProperty.Register(nameof(Background), typeof(Brush), typeof(SquircleBorder),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.SubPropertiesDoNotAffectRender));
    public static readonly DependencyProperty BorderBrushProperty = DependencyProperty.Register(nameof(BorderBrush), typeof(Brush), typeof(SquircleBorder),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.SubPropertiesDoNotAffectRender));
    public static readonly DependencyProperty BorderThicknessProperty = DependencyProperty.Register(nameof(BorderThickness), typeof(double), typeof(SquircleBorder),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty CornerRadiusProperty = DependencyProperty.Register(nameof(CornerRadius), typeof(CornerRadius), typeof(SquircleBorder),
        new FrameworkPropertyMetadata(new CornerRadius(0), FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.AffectsArrange));
    public static readonly DependencyProperty SmoothingProperty = DependencyProperty.Register(nameof(Smoothing), typeof(double), typeof(SquircleBorder),
        new FrameworkPropertyMetadata(Squircle.Smooth, FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.AffectsArrange));
    public static readonly DependencyProperty PaddingProperty = DependencyProperty.Register(nameof(Padding), typeof(Thickness), typeof(SquircleBorder),
        new FrameworkPropertyMetadata(new Thickness(0), FrameworkPropertyMetadataOptions.AffectsMeasure));
    public static readonly DependencyProperty ClipContentProperty = DependencyProperty.Register(nameof(ClipContent), typeof(bool), typeof(SquircleBorder),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsArrange));
    /// <summary>A capsule: the corner radius follows half the height, whatever the size.</summary>
    public static readonly DependencyProperty CapsuleProperty = DependencyProperty.Register(nameof(Capsule), typeof(bool), typeof(SquircleBorder),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.AffectsArrange));

    public Brush? Background { get => (Brush?)GetValue(BackgroundProperty); set => SetValue(BackgroundProperty, value); }
    public Brush? BorderBrush { get => (Brush?)GetValue(BorderBrushProperty); set => SetValue(BorderBrushProperty, value); }
    public double BorderThickness { get => (double)GetValue(BorderThicknessProperty); set => SetValue(BorderThicknessProperty, value); }
    public CornerRadius CornerRadius { get => (CornerRadius)GetValue(CornerRadiusProperty); set => SetValue(CornerRadiusProperty, value); }
    public double Smoothing { get => (double)GetValue(SmoothingProperty); set => SetValue(SmoothingProperty, value); }
    public Thickness Padding { get => (Thickness)GetValue(PaddingProperty); set => SetValue(PaddingProperty, value); }
    public bool ClipContent { get => (bool)GetValue(ClipContentProperty); set => SetValue(ClipContentProperty, value); }
    public bool Capsule { get => (bool)GetValue(CapsuleProperty); set => SetValue(CapsuleProperty, value); }

    /// <summary>The shape at a size, as this border draws it.</summary>
    public Geometry ShapeAt(Rect rect)
    {
        if (Capsule) return Squircle.Capsule(rect);
        return Squircle.Shape(rect, CornerRadius, Smoothing);
    }

    protected override Size MeasureOverride(Size available)
    {
        var edge = BorderThickness * 2;
        var pad = Padding;
        var extra = new Size(pad.Left + pad.Right + edge, pad.Top + pad.Bottom + edge);
        if (Child is null) return extra;
        Child.Measure(new Size(Math.Max(0, available.Width - extra.Width), Math.Max(0, available.Height - extra.Height)));
        return new Size(Child.DesiredSize.Width + extra.Width, Child.DesiredSize.Height + extra.Height);
    }

    protected override Size ArrangeOverride(Size size)
    {
        if (Child is { } child)
        {
            var t = BorderThickness;
            var pad = Padding;
            var inner = new Rect(t + pad.Left, t + pad.Top,
                Math.Max(0, size.Width - 2 * t - pad.Left - pad.Right), Math.Max(0, size.Height - 2 * t - pad.Top - pad.Bottom));
            child.Arrange(inner);
            if (ClipContent)
            {
                // The cut follows the inside of the outline, moved into the child's own coordinates.
                var shape = ShapeAt(new Rect(t, t, Math.Max(0, size.Width - 2 * t), Math.Max(0, size.Height - 2 * t)));
                var clip = new GeometryGroup { Children = { shape }, Transform = new TranslateTransform(-inner.X, -inner.Y) };
                clip.Freeze();
                child.Clip = clip;
            }
            else child.Clip = null;
        }
        return size;
    }

    protected override void OnRender(DrawingContext dc)
    {
        var size = new Size(ActualWidth, ActualHeight);
        if (size.Width <= 0 || size.Height <= 0) return;
        var t = BorderThickness;
        var pen = t > 0 && BorderBrush is { } b ? new Pen(b, t) : null;
        var inset = pen is null ? 0 : t / 2;
        var rect = new Rect(inset, inset, Math.Max(0, size.Width - 2 * inset), Math.Max(0, size.Height - 2 * inset));
        if (Background is null && pen is null) return;
        dc.DrawGeometry(Background, pen, ShapeAt(rect));
    }

    protected override HitTestResult? HitTestCore(PointHitTestParameters hit)
    {
        if (Background is null) return base.HitTestCore(hit);
        return ShapeAt(new Rect(0, 0, ActualWidth, ActualHeight)).FillContains(hit.HitPoint) ? new PointHitTestResult(this, hit.HitPoint) : base.HitTestCore(hit);
    }
}
