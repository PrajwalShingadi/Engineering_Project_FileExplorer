using System.Globalization;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;

namespace ProjectFileTracker.Desktop;

/// <summary>
/// The base of every drawn chart (docs/ui_plan.md, section 6). A chart works out its positions once per size and data
/// (<see cref="Build"/>), then draws them in one pass (<see cref="Draw"/>) with frozen brushes, pens and text that are
/// kept until the theme or the screen scale changes. The mark under the mouse shows its exact values in a tip, and a
/// mark that stands for something opens it when clicked (a hand cursor shows which marks do).
/// </summary>
/// <remarks>
/// Every colour comes from Theme.xaml by key. A colour with transparency is made here from a theme colour, and is
/// made again when <see cref="Themes.Changed"/> fires. The chart listens to that event only while it is loaded.
/// </remarks>
public abstract class ChartElement : FrameworkElement
{
    private readonly Dictionary<string, Brush> _brushes = new();
    private readonly Dictionary<string, Pen> _pens = new();
    private readonly Dictionary<(string, double, string, bool, int, double), FormattedText> _texts = new();
    private static readonly Dictionary<(bool, int), Typeface> Faces = new();
    private readonly ToolTip _tip = new() { Placement = PlacementMode.Relative };
    private bool _listening;
    private object? _pressed;
    private string? _caption;
    private double _ppd = 1;
    private Size _built;

    protected ChartElement()
    {
        _tip.PlacementTarget = this;
        Focusable = false;
        Loaded += (_, _) => Listen(true);
        Unloaded += (_, _) =>
        {
            Listen(false);
            HideTip();
        };
    }

    /// <summary>What the chart is, such as "Progress against plan". A screen reader reads it before the summary.</summary>
    public string? Caption
    {
        get => _caption;
        set
        {
            _caption = value;
            Describe();
        }
    }

    /// <summary>Set when the positions must be worked out again: new data, a new size or a new theme.</summary>
    protected bool Dirty { get; set; } = true;

    /// <summary>The key of the mark under the mouse, or null.</summary>
    protected object? HoverKey { get; private set; }

    /// <summary>Device pixels per layout unit (1 at 100 %, 1.5 at 150 %).</summary>
    protected double PixelsPerDip => _ppd;

    /// <summary>A one-line summary in plain words, for screen readers.</summary>
    protected abstract string Summary();

    /// <summary>Works out positions, shapes and text for a size. Called before drawing when anything changed.</summary>
    protected abstract void Build(Size size);

    /// <summary>Draws what <see cref="Build"/> worked out.</summary>
    protected abstract void Draw(DrawingContext dc, Size size);

    /// <summary>The mark at a point: its tip, and what a click on it does (null when it opens nothing).</summary>
    protected abstract Hit? HitAt(Point point);

    /// <summary>Called when the mouse moves onto another mark, or off the marks.</summary>
    protected virtual void OnHoverChanged() { }

    /// <summary>A mark under the mouse. Key tells marks apart; Title is the tip's first line, Detail the rest.</summary>
    protected sealed record Hit(object Key, string Title, string? Detail = null, Action? Click = null);

    protected enum Anchor { Start, Middle, End }

    // ---- data changes ----

    /// <summary>Call after the data or a setting changed: the chart measures, lays out and draws again.</summary>
    protected void Changed()
    {
        Dirty = true;
        InvalidateMeasure();
        InvalidateVisual();
        Describe();
    }

    /// <summary>Call after a change that keeps the positions, such as a colour key.</summary>
    protected void Repaint()
    {
        Dirty = true;
        InvalidateVisual();
    }

    protected void Describe()
    {
        var summary = Summary();
        AutomationProperties.SetName(this, string.IsNullOrEmpty(_caption) ? summary : $"{_caption}: {summary}");
    }

    /// <summary>The width to ask for: all of it when the parent offers a width, else the chart's own width.</summary>
    protected static double WidthFrom(Size available, double own) => double.IsInfinity(available.Width) ? own : available.Width;

    // ---- drawing ----

    protected sealed override void OnRender(DrawingContext dc)
    {
        var size = RenderSize;
        if (size.Width <= 0 || size.Height <= 0) return;
        _ppd = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        if (Dirty || size != _built)
        {
            Build(size);
            _built = size;
            Dirty = false;
        }
        Draw(dc, size);
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo info)
    {
        base.OnRenderSizeChanged(info);
        InvalidateVisual();
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        _texts.Clear();
        _ppd = newDpi.PixelsPerDip;
        Repaint();
    }

    private void Listen(bool on)
    {
        if (on == _listening) return;
        _listening = on;
        if (on)
        {
            Themes.Changed += Restyle;
            Restyle(); // the theme may have changed while the chart was away
            Describe();
        }
        else Themes.Changed -= Restyle;
    }

    private void Restyle()
    {
        _brushes.Clear();
        _pens.Clear();
        _texts.Clear();
        Repaint();
    }

    /// <summary>The colour of a theme key. A key that is not in Theme.xaml draws nothing, rather than stopping the drawing.</summary>
    protected static Color ColourOf(string key)
    {
        try
        {
            return Ui.Colour(key) is SolidColorBrush brush ? brush.Color : default;
        }
        catch (ResourceReferenceKeyNotFoundException)
        {
            return default;
        }
    }

    protected static Color WithAlpha(Color c, double alpha) =>
        Color.FromArgb((byte)Math.Round(c.A * Math.Clamp(alpha, 0, 1)), c.R, c.G, c.B);

    /// <summary>A frozen brush in a theme colour, optionally see-through (alpha 0 to 1).</summary>
    protected Brush Paint(string key, double alpha = 1)
    {
        alpha = Math.Round(Math.Clamp(alpha, 0, 1), 3);
        var id = alpha >= 1 ? key : key + "@" + alpha.ToString(CultureInfo.InvariantCulture);
        if (_brushes.TryGetValue(id, out var brush)) return brush;
        brush = new SolidColorBrush(WithAlpha(ColourOf(key), alpha));
        brush.Freeze();
        return _brushes[id] = brush;
    }

    /// <summary>A brush made once per theme, such as a gradient. The id must name everything it is made from.</summary>
    protected Brush Cached(string id, Func<Brush> make)
    {
        if (_brushes.TryGetValue(id, out var brush)) return brush;
        brush = make();
        if (brush.CanFreeze) brush.Freeze();
        return _brushes[id] = brush;
    }

    /// <summary>A gradient from top to bottom (or left to right) of whatever it fills, through theme colours.</summary>
    protected Brush Gradient(bool vertical, params (string Key, double Alpha, double Offset)[] stops)
    {
        var id = (vertical ? "v:" : "h:") + string.Join(";", stops.Select(s => FormattableString.Invariant($"{s.Key}@{s.Alpha}@{s.Offset}")));
        return Cached(id, () =>
        {
            var g = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = vertical ? new Point(0, 1) : new Point(1, 0) };
            foreach (var s in stops) g.GradientStops.Add(new GradientStop(WithAlpha(ColourOf(s.Key), s.Alpha), s.Offset));
            return g;
        });
    }

    /// <summary>A soft round glow in a theme colour: even in the middle, fading out over the outer part.</summary>
    protected Brush Glow(string key, double alpha) => Cached(FormattableString.Invariant($"glow:{key}@{alpha}"), () =>
    {
        var c = ColourOf(key);
        var g = new RadialGradientBrush();
        g.GradientStops.Add(new GradientStop(WithAlpha(c, alpha), 0));
        g.GradientStops.Add(new GradientStop(WithAlpha(c, alpha), 0.5));
        g.GradientStops.Add(new GradientStop(WithAlpha(c, alpha * 0.35), 0.78));
        g.GradientStops.Add(new GradientStop(WithAlpha(c, 0), 1));
        return g;
    });

    /// <summary>A frozen pen in a theme colour. Dash and gap are in layout units, as in the mockups' SVG.</summary>
    protected Pen Stroke(string key, double thickness, double alpha = 1, double dash = 0, double gap = 0, bool round = false)
    {
        var id = FormattableString.Invariant($"{key}|{thickness}|{alpha}|{dash}|{gap}|{round}");
        if (_pens.TryGetValue(id, out var pen)) return pen;
        pen = MakePen(Paint(key, alpha), thickness, dash, gap, round);
        return _pens[id] = pen;
    }

    /// <summary>A frozen pen with any brush, not kept (for brushes that are made per draw).</summary>
    protected static Pen MakePen(Brush brush, double thickness, double dash = 0, double gap = 0, bool round = false)
    {
        var pen = new Pen(brush, thickness);
        if (round)
        {
            pen.StartLineCap = PenLineCap.Round;
            pen.EndLineCap = PenLineCap.Round;
            pen.DashCap = PenLineCap.Round;
            pen.LineJoin = PenLineJoin.Round;
        }
        // WPF counts dashes in pen widths; the mockups count them in pixels.
        if (dash > 0) pen.DashStyle = new DashStyle(new[] { dash / thickness, gap / thickness }, 0);
        pen.Freeze();
        return pen;
    }

    /// <summary>Text in the app's fonts: Geist, or Geist Mono for labels and figures. Weight is 400, 500, 600 or 700.</summary>
    protected FormattedText Typeset(string text, double size, string key, bool mono = false, int weight = 400, double maxWidth = 0)
    {
        var id = (text, size, key, mono, weight, maxWidth);
        if (_texts.TryGetValue(id, out var t)) return t;
        if (_texts.Count > 800) _texts.Clear();
        t = new FormattedText(text.Length == 0 ? " " : text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Face(mono, weight), size, Paint(key), _ppd);
        if (maxWidth > 0)
        {
            t.MaxTextWidth = maxWidth;
            t.MaxLineCount = 1;
            t.Trimming = TextTrimming.CharacterEllipsis;
        }
        return _texts[id] = t;
    }

    private static Typeface Face(bool mono, int weight)
    {
        if (!Faces.TryGetValue((mono, weight), out var face))
            Faces[(mono, weight)] = face = new Typeface(Ui.Font(mono ? "MonoFont" : "UiFont"), FontStyles.Normal,
                FontWeight.FromOpenTypeWeight(weight), FontStretches.Normal);
        return face;
    }

    /// <summary>Where to draw text so that its baseline is at a height, as SVG places text.</summary>
    protected static Point Origin(FormattedText t, double x, double baseline, Anchor anchor = Anchor.Start) =>
        new(anchor switch { Anchor.Middle => x - t.Width / 2, Anchor.End => x - t.Width, _ => x }, baseline - t.Baseline);

    /// <summary>The box that text drawn at an origin covers.</summary>
    protected static Rect Box(FormattedText t, Point origin) => new(origin.X, origin.Y, t.Width, t.Height);

    /// <summary>Moves a line's position onto the device pixel grid, so that a hairline stays sharp.</summary>
    protected double Snap(double v, double thickness = 1)
    {
        var device = Math.Max(1, Math.Round(thickness * _ppd));
        var half = device % 2 == 1 ? 0.5 : 0;
        return (Math.Round(v * _ppd - half) + half) / _ppd;
    }

    protected void HLine(DrawingContext dc, Pen pen, double x0, double x1, double y)
    {
        var s = Snap(y, pen.Thickness);
        dc.DrawLine(pen, new Point(x0, s), new Point(x1, s));
    }

    protected void VLine(DrawingContext dc, Pen pen, double x, double y0, double y1)
    {
        var s = Snap(x, pen.Thickness);
        dc.DrawLine(pen, new Point(s, y0), new Point(s, y1));
    }

    /// <summary>Round dots, all in one shape so that they draw in one call.</summary>
    protected static Geometry Dots(IReadOnlyCollection<Point> centres, double r)
    {
        if (centres.Count == 0) return Geometry.Empty;
        var g = new StreamGeometry { FillRule = FillRule.Nonzero };
        using (var c = g.Open())
            foreach (var p in centres)
            {
                c.BeginFigure(new Point(p.X - r, p.Y), true, true);
                c.ArcTo(new Point(p.X + r, p.Y), new Size(r, r), 0, false, SweepDirection.Clockwise, false, false);
                c.ArcTo(new Point(p.X - r, p.Y), new Size(r, r), 0, false, SweepDirection.Clockwise, false, false);
            }
        g.Freeze();
        return g;
    }

    /// <summary>A line through points; closed and filled for an area.</summary>
    protected static Geometry Line(IReadOnlyList<Point> points, bool closed = false)
    {
        if (points.Count < 2) return Geometry.Empty;
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            c.BeginFigure(points[0], closed, closed);
            c.PolyLineTo(points.Skip(1).ToList(), true, true);
        }
        g.Freeze();
        return g;
    }

    /// <summary>A small marker: a squircle square (corner 0.36 of its size), centred on a point.</summary>
    protected static Geometry Marker(Point centre, double size, double? radius = null) =>
        Squircle.Shape(new Rect(centre.X - size / 2, centre.Y - size / 2, size, size), radius ?? size * 0.36);

    /// <summary>A ring marker on a line: a squircle as round as the shape allows, without being a plain circle.</summary>
    protected static Geometry Ring(Point centre, double size) => Marker(centre, size, size * 0.42);

    // ---- the mouse ----

    protected override HitTestResult? HitTestCore(PointHitTestParameters hit) =>
        new Rect(RenderSize).Contains(hit.HitPoint) ? new PointHitTestResult(this, hit.HitPoint) : null;

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var at = e.GetPosition(this);
        var hit = Dirty ? null : HitAt(at);
        Cursor = hit?.Click is null ? null : Cursors.Hand;
        // Below and right of the pointer, following it, so that the tip never comes under it.
        _tip.HorizontalOffset = at.X + 14;
        _tip.VerticalOffset = at.Y + 20;
        if (Equals(hit?.Key, HoverKey)) return;
        HoverKey = hit?.Key;
        if (hit is null) HideTip();
        else ShowTip(hit);
        OnHoverChanged();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        _pressed = null;
        Cursor = null;
        HideTip();
        if (HoverKey is null) return;
        HoverKey = null;
        OnHoverChanged();
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        var hit = Dirty ? null : HitAt(e.GetPosition(this));
        _pressed = hit?.Click is null ? null : hit.Key;
        if (_pressed is not null) e.Handled = true;
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        var hit = Dirty ? null : HitAt(e.GetPosition(this));
        var pressed = _pressed;
        _pressed = null;
        if (hit?.Click is not { } click || !Equals(hit.Key, pressed)) return;
        e.Handled = true;
        HideTip();
        Ui.Try(click);
    }

    private void ShowTip(Hit hit)
    {
        var block = new TextBlock();
        block.Inlines.Add(new Run(hit.Title) { FontWeight = FontWeights.SemiBold });
        if (!string.IsNullOrEmpty(hit.Detail))
            foreach (var line in hit.Detail.Split('\n'))
            {
                block.Inlines.Add(new LineBreak());
                block.Inlines.Add(new Run(line));
            }
        _tip.Content = block;
        _tip.IsOpen = true;
    }

    private void HideTip()
    {
        if (_tip.IsOpen) _tip.IsOpen = false;
    }

    // ---- access ----

    protected override AutomationPeer OnCreateAutomationPeer() => new ChartPeer(this);

    /// <summary>Tells screen readers that a chart is a picture with a name.</summary>
    private sealed class ChartPeer(ChartElement owner) : FrameworkElementAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Image;
        protected override string GetClassNameCore() => Owner.GetType().Name;
    }
}
