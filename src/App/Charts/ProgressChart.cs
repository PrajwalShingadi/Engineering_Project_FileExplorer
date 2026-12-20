namespace ProjectFileTracker.Desktop;

/// <summary>One week of progress against plan.</summary>
/// <param name="Start">The first day of the week.</param>
/// <param name="Planned">Planned percentage done by this week.</param>
/// <param name="Done">Percentage marked done by this week; null for weeks still to come.</param>
public sealed record ProgressWeek(DateTime Start, double Planned, double? Done);

/// <summary>
/// Progress against plan: the done line in orange over the planned line (dashed), on a 0 to 100 scale with one
/// point per week. Today is a blue line through this week. When the project is behind, a bracket at today shows the
/// gap ("−8%"). Milestones stand as flags along the top, on two rows that take turns, so names never overlap; each
/// flag sits on its week. The done dates are the dates tasks were marked done in the app, and the tips say so.
/// </summary>
public sealed class ProgressChart : ChartElement
{
    private const double L = 40, R = 22, Tp = 50, B = 30;
    private static readonly double[] FlagRows = { 10, 26 };
    private IReadOnlyList<ProgressWeek> _weeks = Array.Empty<ProgressWeek>();
    private IReadOnlyList<ChartMilestone> _milestones = Array.Empty<ChartMilestone>();
    private DateTime _today = DateTime.Today;
    private double _height = 236;

    private double _step, _h;
    private int _todayIndex = -1;
    private Geometry _planned = Geometry.Empty, _done = Geometry.Empty, _area = Geometry.Empty;
    private readonly List<(Point At, double Size)> _rings = new();
    private readonly List<(FormattedText Text, Point At)> _labels = new();
    private readonly List<Flag> _flags = new();
    private (double X, double Top, double Bottom, FormattedText Text, Point At)? _gap;

    private sealed record Flag(ChartMilestone M, double X, Rect Marker, FormattedText? Label, Point LabelAt);

    /// <summary>Raised with the week's first day when a week is clicked.</summary>
    public event Action<DateTime>? WeekClicked;

    /// <summary>Raised with the milestone's id when its flag is clicked.</summary>
    public event Action<long>? MilestoneClicked;

    public IReadOnlyList<ProgressWeek> Weeks { get => _weeks; set { _weeks = value ?? Array.Empty<ProgressWeek>(); Changed(); } }

    public IReadOnlyList<ChartMilestone> Milestones { get => _milestones; set { _milestones = value ?? Array.Empty<ChartMilestone>(); Changed(); } }

    public DateTime Today { get => _today; set { _today = value.Date; Changed(); } }

    public double ChartHeight { get => _height; set { _height = value; Changed(); } }

    private double X(int i) => L + i * _step;

    private double Y(double v) => Tp + (100 - Math.Clamp(v, 0, 100)) / 100 * (_h - Tp - B);

    /// <summary>The week a date falls in, or -1 when it is outside the chart.</summary>
    private int WeekOf(DateTime d)
    {
        if (_weeks.Count == 0) return -1;
        var i = (int)Math.Floor((d.Date - _weeks[0].Start.Date).TotalDays / 7);
        return i >= 0 && i < _weeks.Count ? i : -1;
    }

    /// <summary>The week whose figures stand for "now": this week if it has a done figure, else the last that has.</summary>
    private int NowIndex()
    {
        var today = WeekOf(_today);
        if (today >= 0 && _weeks[today].Done.HasValue) return today;
        for (var i = _weeks.Count - 1; i >= 0; i--)
            if (_weeks[i].Done.HasValue && (today < 0 || i <= today)) return i;
        return -1;
    }

    protected override Size MeasureOverride(Size available) => new(WidthFrom(available, 790), _height);

    protected override void Build(Size size)
    {
        _rings.Clear();
        _labels.Clear();
        _flags.Clear();
        _gap = null;
        _planned = _done = _area = Geometry.Empty;
        _h = size.Height;
        var w = size.Width;
        var n = _weeks.Count;
        _step = n > 1 ? (w - L - R) / (n - 1) : 0;
        _todayIndex = WeekOf(_today);
        if (n == 0) return;

        _planned = Line(_weeks.Select((k, i) => new Point(X(i), Y(k.Planned))).ToList());
        var done = _weeks.Select((k, i) => (k, i)).Where(p => p.k.Done.HasValue).Select(p => (p.i, Point: new Point(X(p.i), Y(p.k.Done!.Value)))).ToList();
        if (done.Count > 0)
        {
            var points = done.Select(p => p.Point).ToList();
            _done = Line(points);
            var area = new List<Point> { new(points[0].X, Y(0)) };
            area.AddRange(points);
            area.Add(new Point(points[^1].X, Y(0)));
            _area = Line(area, closed: true);
            for (var k = 0; k < points.Count; k++) _rings.Add((points[k], k == points.Count - 1 ? 10 : 6.8));
        }

        // Week labels: every so many weeks, and always this week (in the today colour); none may touch another.
        var widest = _weeks.Max(k => Typeset(ChartText.Day(k.Start), 10.5, "Faint", mono: true).Width);
        var every = _step > 0 ? Math.Max(2, (int)Math.Ceiling((widest + 24) / _step)) : 1;
        var placed = new List<Rect>();
        void WeekLabel(int i)
        {
            var t = Typeset(ChartText.Day(_weeks[i].Start), 10.5, i == _todayIndex ? "Now" : "Faint", mono: true);
            var left = Math.Clamp(X(i) - t.Width / 2, 0, Math.Max(0, w - t.Width));
            var at = new Point(left, _h - 8 - t.Baseline);
            var box = Box(t, at);
            if (placed.Any(p => Rect.Inflate(p, 6, 0).IntersectsWith(box))) return;
            placed.Add(box);
            _labels.Add((t, at));
        }
        if (_todayIndex >= 0) WeekLabel(_todayIndex);
        for (var i = 0; i < n; i += every)
            if (i != _todayIndex) WeekLabel(i);

        // The gap at today, when behind.
        var now = NowIndex();
        if (now >= 0 && _weeks[now].Done is { } d)
        {
            var p = _weeks[now].Planned;
            if (ChartText.PlanState(d, p).Tone == PlanTone.Behind)
            {
                var x = X(now) + 12;
                var t = Typeset("\u2212" + ChartText.Percent(p - d), 11, "AccentDark", mono: true);
                _gap = (x, Y(p), Y(d), t, new Point(x + 6, Y((p + d) / 2) + 4 - t.Baseline));
            }
        }

        // Flags: rows take turns; a flag whose name would touch another tries the other row, else keeps no name.
        var rows = new[] { new List<Rect>(), new List<Rect>() };
        var flags = _milestones
            .Select(m => (m, i: WeekOf(m.Date) is var k && k >= 0 ? k : Outside(m.Date)))
            .Where(f => f.i >= 0)
            .OrderBy(f => f.i).ThenBy(f => f.m.Date)
            .ToList();
        for (var k = 0; k < flags.Count; k++)
        {
            var (m, i) = flags[k];
            var x = X(i);
            var t = Typeset(m.Name, 11.5, ChartText.MarkInk(m.State, "Muted"), weight: 500);
            (Rect Marker, Rect Label, Point At) Place(int row)
            {
                var top = FlagRows[row];
                var marker = new Rect(x - 4.5, top, 9, 9);
                var startX = x + 9 + t.Width <= w ? x + 9 : x - 9 - t.Width;
                var at = new Point(startX, top + 8.5 - t.Baseline);
                return (marker, Box(t, at), at);
            }
            bool Free(int row, Rect r) => !rows[row].Any(o => Rect.Inflate(o, 6, 0).IntersectsWith(r));
            var preferred = k % 2;
            var chosen = -1;
            foreach (var row in new[] { preferred, 1 - preferred })
            {
                var (mk, lb, _) = Place(row);
                if (Free(row, mk) && Free(row, lb)) { chosen = row; break; }
            }
            if (chosen >= 0)
            {
                var (mk, lb, at) = Place(chosen);
                rows[chosen].Add(mk);
                rows[chosen].Add(lb);
                _flags.Add(new Flag(m, x, mk, t, at));
            }
            else
            {
                var row = Free(preferred, Place(preferred).Marker) ? preferred : 1 - preferred;
                var (mk, _, _) = Place(row);
                rows[row].Add(mk);
                _flags.Add(new Flag(m, x, mk, null, default));
            }
        }
    }

    /// <summary>A milestone just past either end of the chart still gets a flag at that end; one further off does not.</summary>
    private int Outside(DateTime d)
    {
        var weeks = (d.Date - _weeks[0].Start.Date).TotalDays / 7;
        if (weeks < 0 && weeks >= -0.5) return 0;
        if (weeks >= _weeks.Count && weeks < _weeks.Count + 0.5) return _weeks.Count - 1;
        return -1;
    }

    protected override void Draw(DrawingContext dc, Size size)
    {
        var w = size.Width;
        var grid = Stroke("Line", 1, dash: 2, gap: 4);
        foreach (var v in new[] { 0, 25, 50, 75, 100 })
        {
            HLine(dc, v == 0 ? Stroke("Line", 1) : grid, L, w - R, Y(v));
            var t = Typeset(v.ToString(ChartText.Words), 10.5, "Faint", mono: true);
            dc.DrawText(t, Origin(t, L - 10, Y(v) + 3.5, Anchor.End));
        }
        foreach (var (t, at) in _labels) dc.DrawText(t, at);
        if (_weeks.Count == 0) return;

        if (HoverKey is int hovered && hovered >= 0 && hovered < _weeks.Count)
            VLine(dc, Stroke("Faint", 1, 0.6), X(hovered), Tp - 6, Y(0));

        dc.DrawGeometry(null, Stroke("Muted", 1.5, dash: 5, gap: 5, round: true), _planned);
        dc.DrawGeometry(Gradient(true, ("Accent", 0.22, 0), ("Accent", 0, 1)), null, _area);
        dc.DrawGeometry(null, Stroke("Accent", 2.4, round: true), _done);
        var ring = Stroke("Accent", 2);
        foreach (var (at, s) in _rings) dc.DrawGeometry(Paint("Surface"), ring, Ring(at, s));

        if (_todayIndex >= 0) VLine(dc, Stroke("Now", 1.2), X(_todayIndex), Tp - 6, Y(0));
        if (_gap is { } gap)
        {
            VLine(dc, Stroke("Accent", 1.5), gap.X, gap.Top, gap.Bottom);
            dc.DrawText(gap.Text, gap.At);
        }

        foreach (var f in _flags)
        {
            var key = f.M.State == MilestoneMark.Coming ? "Faint" : ChartText.MarkKey(f.M.State);
            VLine(dc, Stroke(key, 1, 0.35, dash: 1, gap: 3), f.X, f.Marker.Bottom, Y(0));
            dc.DrawGeometry(Paint(key), null, Squircle.Shape(f.Marker, 3.2));
            if (f.Label is { } label) dc.DrawText(label, f.LabelAt);
        }
    }

    protected override void OnHoverChanged() => InvalidateVisual();

    protected override Hit? HitAt(Point point)
    {
        foreach (var f in _flags)
            if (Rect.Inflate(f.Marker, 4, 4).Contains(point) || (f.Label is { } t && Box(t, f.LabelAt).Contains(point)))
            {
                var id = f.M.Id;
                return new Hit(("m", id), f.M.Name, f.M.Detail ?? ChartText.Milestone(f.M.State, f.M.Date),
                    MilestoneClicked is null ? null : () => MilestoneClicked?.Invoke(id));
            }
        var n = _weeks.Count;
        if (n == 0 || point.Y < Tp - 12) return null;
        var i = _step > 0 ? (int)Math.Round((point.X - L) / _step) : 0;
        if (i < 0 || i >= n || Math.Abs(point.X - X(i)) > Math.Max(_step / 2, 12)) return null;
        var week = _weeks[i];
        var lines = new List<string>();
        if (week.Done is { } done) lines.Add($"Marked done {ChartText.Percent(done)}");
        lines.Add($"Planned {ChartText.Percent(week.Planned)}");
        if (i == _todayIndex) lines.Add("This week");
        var start = week.Start;
        return new Hit(i, "Week of " + ChartText.Day(start), string.Join("\n", lines),
            WeekClicked is null ? null : () => WeekClicked?.Invoke(start));
    }

    protected override string Summary()
    {
        var now = NowIndex();
        var milestones = _milestones.Count == 1 ? "1 milestone" : $"{_milestones.Count} milestones";
        if (now < 0) return _weeks.Count == 0 ? "No progress yet" : $"Nothing marked done yet; {milestones}";
        var week = _weeks[now];
        return $"{ChartText.Percent(week.Done ?? 0)} marked done against {ChartText.Percent(week.Planned)} planned " +
               $"by the week of {ChartText.Day(week.Start)}; {milestones}";
    }
}
