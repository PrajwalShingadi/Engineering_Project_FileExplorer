namespace ProjectFileTracker.Desktop;

/// <summary>A percentage at a date, for a line of progress.</summary>
public sealed record PlanPoint(DateTime Date, double Percent);

/// <summary>
/// A small, word-sized chart of progress against plan for one project, from its start to its end: the planned line
/// dashed and faint, the done line in ink (orange when behind), today as a blue line, and a ring where the project
/// stands today. A click opens the project.
/// </summary>
public sealed class Sparkline : ChartElement
{
    private IReadOnlyList<PlanPoint> _planned = Array.Empty<PlanPoint>(), _done = Array.Empty<PlanPoint>();
    private DateTime _start = DateTime.Today, _end = DateTime.Today.AddDays(1), _today = DateTime.Today;
    private bool _behind;
    private double _height = 64;
    private double? _plannedToday;

    private Geometry _plan = Geometry.Empty, _line = Geometry.Empty;
    private double _todayX, _baseY;
    private Point _ring;

    /// <summary>Raised when the sparkline is clicked; it shows a hand cursor only while someone listens.</summary>
    public event Action? Clicked;

    public IReadOnlyList<PlanPoint> Planned { get => _planned; set { _planned = value ?? Array.Empty<PlanPoint>(); Changed(); } }

    /// <summary>Done percentages, as marked done in the app; the last one is where the project stands now.</summary>
    public IReadOnlyList<PlanPoint> Done { get => _done; set { _done = value ?? Array.Empty<PlanPoint>(); Changed(); } }

    public DateTime Start { get => _start; set { _start = value.Date; Changed(); } }

    public DateTime End { get => _end; set { _end = value.Date; Changed(); } }

    public DateTime Today { get => _today; set { _today = value.Date; Changed(); } }

    /// <summary>Behind plan: the done line and the ring turn orange.</summary>
    public bool Behind { get => _behind; set { _behind = value; Repaint(); } }

    /// <summary>The planned percentage by today, for the tip; when null it is read off the planned line.</summary>
    public double? PlannedToday { get => _plannedToday; set { _plannedToday = value; Changed(); } }

    public double ChartHeight { get => _height; set { _height = value; Changed(); } }

    private double Current => _done.Count == 0 ? 0 : _done[^1].Percent;

    /// <summary>The planned line's value at a date, straight between its points.</summary>
    private double PlannedAt(DateTime d)
    {
        if (_plannedToday is { } given) return given;
        if (_planned.Count == 0) return 0;
        var points = _planned.OrderBy(p => p.Date).ToList();
        if (d <= points[0].Date) return points[0].Percent;
        for (var i = 1; i < points.Count; i++)
            if (d <= points[i].Date)
            {
                var (a, b) = (points[i - 1], points[i]);
                var f = (d - a.Date).TotalDays / Math.Max(1e-9, (b.Date - a.Date).TotalDays);
                return a.Percent + f * (b.Percent - a.Percent);
            }
        return points[^1].Percent;
    }

    protected override Size MeasureOverride(Size available) => new(WidthFrom(available, 214), _height);

    protected override void Build(Size size)
    {
        var (w, h) = (size.Width, size.Height);
        var span = Math.Max(1, (_end - _start).TotalDays);
        double X(DateTime d) => 2 + Math.Clamp((d - _start).TotalDays / span, 0, 1) * (w - 4);
        double Y(double v) => h - 4 - Math.Clamp(v, 0, 100) / 100 * (h - 10);
        _baseY = Y(0);
        _plan = Line(_planned.OrderBy(p => p.Date).Select(p => new Point(X(p.Date), Y(p.Percent))).ToList());
        _line = _done.Any(p => p.Percent > 0) ? Line(_done.OrderBy(p => p.Date).Select(p => new Point(X(p.Date), Y(p.Percent))).ToList()) : Geometry.Empty;
        var now = _today < _start ? _start : _today > _end ? _end : _today;
        _todayX = X(now);
        _ring = new Point(_todayX, Y(Current));
    }

    protected override void Draw(DrawingContext dc, Size size)
    {
        var ink = _behind ? "Accent" : "Ink";
        HLine(dc, Stroke("Line", 1), 2, size.Width - 2, _baseY);
        dc.DrawGeometry(null, Stroke("Faint", 1.3, dash: 3, gap: 4), _plan);
        dc.DrawGeometry(null, Stroke(ink, 2, round: true), _line);
        VLine(dc, Stroke("Now", 1), _todayX, 2, _baseY);
        dc.DrawGeometry(Paint("Surface"), Stroke(ink, 2), Ring(_ring, 7.2));
    }

    protected override Hit? HitAt(Point point) =>
        new("spark", "Progress against plan", Words(), Clicked is null ? null : () => Clicked?.Invoke());

    private string Words() => $"{ChartText.Percent(Current)} done, {ChartText.Percent(PlannedAt(_today))} planned by today";

    protected override string Summary() => Words();
}
