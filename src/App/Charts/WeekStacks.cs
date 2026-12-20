namespace ProjectFileTracker.Desktop;

/// <summary>A project's hours in one week's stack.</summary>
public sealed record StackPart(string Project, string ColourKey, double Hours, long ProjectId = 0);

/// <summary>One week of the workload chart: its first day and each project's hours, stacked in the order given.</summary>
public sealed record WeekStack(DateTime Week, IReadOnlyList<StackPart> Parts);

/// <summary>
/// Workload: hours per week stacked by project, in the projects' colours, against a dashed working-time line
/// ("40 h working time"). The grid is at half and full working time on a zero baseline.
/// </summary>
public sealed class WeekStacks : ChartElement
{
    private const double Left = 34, Bottom = 24, Top = 10, RightPad = 6;
    private IReadOnlyList<WeekStack> _weeks = Array.Empty<WeekStack>();
    private double _working = 40, _height = 200;
    private DateTime? _today;

    private double _max, _h, _step;
    private readonly List<(WeekStack Week, double X, double Width)> _columns = new();
    private readonly List<(int Week, int Part, Rect Rect)> _parts = new();
    private readonly List<(FormattedText Text, Point At)> _labels = new();

    /// <summary>Raised with the week's first day when a week's stack is clicked.</summary>
    public event Action<DateTime>? WeekClicked;

    public IReadOnlyList<WeekStack> Weeks { get => _weeks; set { _weeks = value ?? Array.Empty<WeekStack>(); Changed(); } }

    /// <summary>Hours of working time a week; the dashed line.</summary>
    public double WorkingHours { get => _working; set { _working = Math.Max(1, value); Changed(); } }

    /// <summary>The week holding this day gets its label in a stronger grey; when null, the last week does.</summary>
    public DateTime? Today { get => _today; set { _today = value; Changed(); } }

    public double ChartHeight { get => _height; set { _height = value; Changed(); } }

    private double Y(double v) => Top + (_max - v) / _max * (_h - Top - Bottom);

    private static double Total(WeekStack w) => w.Parts.Sum(p => Math.Max(0, p.Hours));

    private int CurrentWeek()
    {
        if (_today is not { } today) return _weeks.Count - 1;
        for (var i = 0; i < _weeks.Count; i++)
            if (today.Date >= _weeks[i].Week.Date && today.Date < _weeks[i].Week.Date.AddDays(7)) return i;
        return -1;
    }

    protected override Size MeasureOverride(Size available) => new(WidthFrom(available, 392), _height);

    protected override void Build(Size size)
    {
        _columns.Clear();
        _parts.Clear();
        _labels.Clear();
        _h = size.Height;
        var most = _weeks.Count == 0 ? 0 : _weeks.Max(Total);
        _max = Math.Max(_working * 1.125, most * 1.06);
        var n = _weeks.Count;
        if (n == 0) return;
        _step = (size.Width - Left - RightPad) / n;
        var width = _step > 28 ? _step - 14 : Math.Max(2, _step * 0.5);
        var current = CurrentWeek();
        for (var i = 0; i < n; i++)
        {
            var x = _step > 28 ? Left + 8 + i * _step : Left + i * _step + (_step - width) / 2;
            var week = _weeks[i];
            _columns.Add((week, x, width));
            var bottom = 0.0;
            for (var k = 0; k < week.Parts.Count; k++)
            {
                var v = week.Parts[k].Hours;
                if (v <= 0) continue;
                var (y0, y1) = (Y(bottom + v), Y(bottom));
                // One unit of space above and below each part, so that the parts read as separate blocks.
                _parts.Add((i, k, new Rect(x, y0 + 1, width, Math.Max(y1 - y0 - 2, 1))));
                bottom += v;
            }
            // Every other week has a label, counted back from the last, so this week always has one.
            if ((n - 1 - i) % 2 != 0 && i != current) continue;
            var t = Typeset(ChartText.Day(week.Week), 10, i == current ? "Muted" : "Faint", mono: true);
            _labels.Add((t, Origin(t, x + width / 2, _h - 6, Anchor.Middle)));
        }
        // Drop a label that touches the one before it, keeping this week's.
        for (var k = _labels.Count - 1; k > 0; k--)
        {
            var a = Box(_labels[k - 1].Text, _labels[k - 1].At);
            var b = Box(_labels[k].Text, _labels[k].At);
            if (a.Right + 6 > b.Left) _labels.RemoveAt(k - 1);
        }
    }

    protected override void Draw(DrawingContext dc, Size size)
    {
        var grid = Stroke("Line", 1, dash: 2, gap: 4);
        var half = _working / 2;
        for (var v = 0.0; v <= _max + 0.001; v += half)
        {
            HLine(dc, v == 0 ? Stroke("Line", 1) : grid, Left, size.Width, Y(v));
            var t = Typeset(v.ToString("0.#", ChartText.Words) + "h", 10.5, "Faint", mono: true);
            dc.DrawText(t, Origin(t, Left - 8, Y(v) + 3.5, Anchor.End));
        }
        var line = Typeset($"{_working.ToString("0.#", ChartText.Words)} h working time", 10.5, "Faint", mono: true);
        dc.DrawText(line, Origin(line, size.Width - 2, Y(_working) - 5, Anchor.End));
        foreach (var (week, part, rect) in _parts)
            dc.DrawGeometry(Paint(_weeks[week].Parts[part].ColourKey), null, Squircle.Shape(rect, 4));
        foreach (var (t, at) in _labels) dc.DrawText(t, at);
    }

    protected override Hit? HitAt(Point point)
    {
        for (var i = 0; i < _columns.Count; i++)
        {
            var (week, x, width) = _columns[i];
            if (point.X < x - 4 || point.X > x + width + 4) continue;
            var start = week.Week;
            Action? click = WeekClicked is null ? null : () => WeekClicked?.Invoke(start);
            var total = $"Week total {ChartText.Hours(Total(week))} of {ChartText.Hours(_working)}";
            foreach (var (w, k, rect) in _parts)
                if (w == i && point.Y >= rect.Top - 1 && point.Y <= rect.Bottom + 1)
                {
                    var p = week.Parts[k];
                    return new Hit((i, k), p.Project, $"Week of {ChartText.Day(start)}: {ChartText.Hours(p.Hours)}\n{total}", click);
                }
            return new Hit((i, -1), "Week of " + ChartText.Day(start), total, click);
        }
        return null;
    }

    protected override string Summary()
    {
        var current = CurrentWeek();
        if (current < 0) return _weeks.Count == 0 ? "No hours" : $"{_weeks.Count} weeks";
        return $"Week of {ChartText.Day(_weeks[current].Week)}: {ChartText.Hours(Total(_weeks[current]))} of {ChartText.Hours(_working)} working time";
    }
}
