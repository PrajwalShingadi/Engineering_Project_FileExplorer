namespace ProjectFileTracker.Desktop;

/// <summary>Hours logged on one day.</summary>
public sealed record DayHours(DateTime Day, double Hours);

/// <summary>
/// Hours per day (28 days on the Overview): one bar per day in the heat gradient, from light at the top to dark at
/// the foot, on a zero baseline with a dashed grid every 2 hours that grows with the data. A day with no time is a
/// small grey stub. Today is outlined in blue. Labels mark the first day of each week.
/// </summary>
public sealed class DayBars : ChartElement
{
    private const double Left = 30, Bottom = 24, Top = 10, RightPad = 6;
    private IReadOnlyList<DayHours> _days = Array.Empty<DayHours>();
    private DateTime _today = DateTime.Today;
    private double _height = 170;

    private double _max = 6, _gridStep = 2, _h, _step;
    private readonly List<(DayHours Day, Rect Bar, bool Zero)> _bars = new();
    private Rect? _todayBox;
    private double _todayRadius;
    private readonly List<(FormattedText Text, Point At)> _labels = new();

    /// <summary>Raised with the day when its bar is clicked.</summary>
    public event Action<DateTime>? DayClicked;

    public IReadOnlyList<DayHours> Days { get => _days; set { _days = value ?? Array.Empty<DayHours>(); Changed(); } }

    public DateTime Today { get => _today; set { _today = value.Date; Changed(); } }

    public double ChartHeight { get => _height; set { _height = value; Changed(); } }

    private double Y(double v) => Top + (_max - v) / _max * (_h - Top - Bottom);

    protected override Size MeasureOverride(Size available) => new(WidthFrom(available, 500), _height);

    protected override void Build(Size size)
    {
        _bars.Clear();
        _labels.Clear();
        _todayBox = null;
        _h = size.Height;
        var most = _days.Count == 0 ? 0 : _days.Max(d => d.Hours);
        (_gridStep, _max) = most <= 6 ? (2, 6.0) : most <= 8 ? (2, 8.0) : most <= 16 ? (4, Math.Ceiling(most / 4) * 4) : (8, Math.Ceiling(most / 8) * 8);
        var n = _days.Count;
        if (n == 0) return;
        _step = (size.Width - Left - RightPad) / n;
        var width = Math.Max(1, _step - 5);
        var thisWeek = _today.AddDays(-(((int)_today.DayOfWeek + 6) % 7)); // the Monday of this week
        double lastLabelRight = double.NegativeInfinity;
        for (var i = 0; i < n; i++)
        {
            var day = _days[i];
            var x = Left + 4 + i * _step;
            var zero = day.Hours <= 0;
            var bar = zero ? new Rect(x, Y(0) - 3, width, 3) : new Rect(x, Y(day.Hours), width, Math.Max(1, Y(0) - Y(day.Hours)));
            _bars.Add((day, bar, zero));
            if (day.Day.Date == _today)
            {
                // The outline stands 1.5 off the bar and reaches 2.5 below the baseline.
                _todayBox = new Rect(x - 1.5, bar.Top - 2.5, width + 3, Math.Max(0, Y(0) + 2.5 - (bar.Top - 2.5)));
                _todayRadius = zero ? 3 : 6;
            }
            if (day.Day.DayOfWeek == DayOfWeek.Monday || i == 0)
            {
                var t = Typeset(ChartText.Day(day.Day), 10.5, day.Day.Date == thisWeek ? "Muted" : "Faint", mono: true);
                var at = new Point(x, _h - 6 - t.Baseline);
                if (at.X < lastLabelRight + 8) continue;
                lastLabelRight = at.X + t.Width;
                _labels.Add((t, at));
            }
        }
    }

    protected override void Draw(DrawingContext dc, Size size)
    {
        var grid = Stroke("Line", 1, dash: 2, gap: 4);
        for (var v = 0.0; v <= _max + 0.001; v += _gridStep)
        {
            HLine(dc, v == 0 ? Stroke("Line", 1) : grid, Left, size.Width, Y(v));
            var t = Typeset(v.ToString("0", ChartText.Words) + "h", 10.5, "Faint", mono: true);
            dc.DrawText(t, Origin(t, Left - 8, Y(v) + 3.5, Anchor.End));
        }
        // Hours are not good or bad news, so the bars carry no state colour: this week in ink, earlier weeks quieter.
        var thisWeek = _today.AddDays(-(((int)_today.DayOfWeek + 6) % 7));
        var now = Paint("Meter");
        var before = Paint("Faint");
        foreach (var (day, bar, zero) in _bars)
        {
            if (zero) dc.DrawGeometry(Paint("DotOff"), null, Squircle.Capsule(bar));
            else dc.DrawGeometry(day.Day.Date >= thisWeek ? now : before, null, Squircle.Shape(bar, new CornerRadius(4.5, 4.5, 0, 0)));
        }
        if (_todayBox is { } box) Squircle.Draw(dc, null, Stroke("Now", 1.4), box, _todayRadius);
        foreach (var (t, at) in _labels) dc.DrawText(t, at);
    }

    protected override Hit? HitAt(Point point)
    {
        if (_bars.Count == 0 || point.X < Left) return null;
        var i = (int)Math.Floor((point.X - Left - 1.5) / _step);
        if (i < 0 || i >= _bars.Count) return null;
        var day = _bars[i].Day;
        return new Hit(i, ChartText.WeekDay(day.Day), day.Hours > 0 ? ChartText.Hours(day.Hours) : "No time logged",
            DayClicked is null ? null : () => DayClicked?.Invoke(day.Day));
    }

    protected override string Summary()
    {
        if (_days.Count == 0) return "No days";
        var total = _days.Sum(d => d.Hours);
        var today = _days.FirstOrDefault(d => d.Day.Date == _today);
        return $"{ChartText.Hours(total)} over {_days.Count} days" + (today is null ? "" : $"; today {ChartText.Hours(today.Hours)}");
    }
}
