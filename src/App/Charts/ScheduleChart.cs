namespace ProjectFileTracker.Desktop;

/// <summary>One project on the schedule.</summary>
/// <param name="Type">The project's type, shown under its name in mono ("Engineering").</param>
/// <param name="ColourKey">The project's colour key (Project1 to Project5).</param>
/// <param name="End">The last milestone's target date; null for a project with no end date (drawn to the edge, fading).</param>
/// <param name="Done">Percentage done.</param>
/// <param name="Planned">Percentage planned by today; null when the project has no plan.</param>
public sealed record ScheduleRow(long Id, string Name, string Type, string ColourKey, DateTime Start, DateTime? End,
    double Done, double? Planned, IReadOnlyList<ChartMilestone> Milestones);

/// <summary>
/// The schedule of all projects (a Gantt chart). Each row has the project's colour, name and type on the left; a
/// capsule from its start to its end, with the done part in the project's colour and, when behind, the shortfall up to
/// the planned point in a soft orange; its milestones as squircle markers; and on the right the percentage done with
/// its state (behind in orange, ahead in green). Months are marked by lines, and today by a blue line with a date chip.
/// </summary>
public sealed class ScheduleChart : ChartElement
{
    private const double Header = 40, Foot = 10, BarHeight = 18, MarkerSize = 11, FadeLength = 48;
    private IReadOnlyList<ScheduleRow> _rows = Array.Empty<ScheduleRow>();
    private DateTime _today = DateTime.Today;
    private DateTime? _from, _to;
    private double _left = 250, _right = 120, _rowHeight = 46;

    private DateTime _d0, _d1;
    private double _w, _h;
    private readonly List<Row> _laid = new();
    private readonly List<(double X, FormattedText? Label, Point At)> _months = new();
    private (double X, Rect Chip, FormattedText Text, Point At)? _now;

    private sealed record Row(ScheduleRow Data, double Top, double Cy, double X0, double X1, double DoneRight, double PlanRight,
        PlanTone Tone, string State, List<(ChartMilestone M, Point At)> Marks, FormattedText Name, FormattedText Type,
        FormattedText Percent, FormattedText StateText);

    /// <summary>Raised with the project's id when its row or bar is clicked.</summary>
    public event Action<long>? ProjectClicked;

    /// <summary>Raised with the milestone's id when its marker is clicked.</summary>
    public event Action<long>? MilestoneClicked;

    public IReadOnlyList<ScheduleRow> Rows { get => _rows; set { _rows = value ?? Array.Empty<ScheduleRow>(); Changed(); } }

    public DateTime Today { get => _today; set { _today = value.Date; Changed(); } }

    /// <summary>The first day shown; when null, the first of the month of the earliest start (or today).</summary>
    public DateTime? From { get => _from; set { _from = value; Changed(); } }

    /// <summary>The day after the last day shown; when null, the month after the latest end, milestone or today.</summary>
    public DateTime? To { get => _to; set { _to = value; Changed(); } }

    /// <summary>Width of the names on the left (250).</summary>
    public double LeftWidth { get => _left; set { _left = value; Changed(); } }

    /// <summary>Width of the percentages on the right (120).</summary>
    public double RightWidth { get => _right; set { _right = value; Changed(); } }

    public double RowHeight { get => _rowHeight; set { _rowHeight = value; Changed(); } }

    private double TimelineRight => _w - _right;

    private double X(DateTime d) => _left + (d - _d0).TotalDays / Math.Max(1, (_d1 - _d0).TotalDays) * (TimelineRight - _left);

    private static DateTime MonthOf(DateTime d) => new(d.Year, d.Month, 1);

    private (DateTime From, DateTime To) Range()
    {
        var starts = _rows.Select(r => r.Start.Date).Append(_today).ToList();
        var ends = _rows.SelectMany(r => r.Milestones.Select(m => m.Date.Date).Append(r.End?.Date ?? r.Start.Date)).Append(_today).ToList();
        var from = _from?.Date ?? MonthOf(starts.Min());
        var to = _to?.Date ?? MonthOf(ends.Max()).AddMonths(1);
        return to > from ? (from, to) : (from, from.AddMonths(1));
    }

    protected override Size MeasureOverride(Size available) =>
        new(WidthFrom(available, 1272), Header + _rowHeight * _rows.Count + Foot);

    protected override void Build(Size size)
    {
        _laid.Clear();
        _months.Clear();
        _now = null;
        (_w, _h) = (size.Width, size.Height);
        (_d0, _d1) = Range();
        var right = TimelineRight;

        // Today, with its chip; month labels that would touch the chip are left out.
        Rect? chip = null;
        if (_today >= _d0 && _today <= _d1)
        {
            var x = X(_today);
            var t = Typeset(ChartText.Day(_today), 11, "Now", mono: true);
            var width = t.Width + 20;
            var box = new Rect(x - width / 2, 4, width, 20);
            chip = box;
            _now = (x, box, t, Origin(t, x, 18, Anchor.Middle));
        }
        var lastRight = double.NegativeInfinity;
        for (var m = _d0.Day == 1 ? _d0 : MonthOf(_d0).AddMonths(1); m <= _d1; m = m.AddMonths(1))
        {
            var x = X(m);
            FormattedText? label = null;
            var at = default(Point);
            if (m < _d1)
            {
                var name = m.ToString(m.Month == 1 || (m == _d0 && m.Year != _today.Year) ? "MMM yyyy" : "MMM", ChartText.Words);
                var t = Typeset(name, 11, "Faint", mono: true);
                at = Origin(t, x + 8, 18);
                var box = Box(t, at);
                if (box.Right <= right && box.Left >= lastRight + 8 && !(chip is { } c && Rect.Inflate(c, 6, 0).IntersectsWith(box)))
                {
                    label = t;
                    lastRight = box.Right;
                }
            }
            _months.Add((x, label, at));
        }

        for (var i = 0; i < _rows.Count; i++)
        {
            var r = _rows[i];
            var top = Header + i * _rowHeight;
            var cy = top + _rowHeight / 2;
            var x0 = X(r.Start);
            var x1 = r.End is { } end ? X(end) : right;
            if (x1 - x0 < BarHeight) x1 = x0 + BarHeight;
            var span = x1 - x0;
            var doneRight = r.End is null || r.Done <= 0 ? x0 : x0 + Math.Max(span * Math.Clamp(r.Done, 0, 100) / 100, BarHeight);
            var planRight = r.Planned is { } planned ? x0 + span * Math.Clamp(planned, 0, 100) / 100 : x0;
            var (state, tone) = ChartText.PlanState(r.Done, r.Planned);
            var marks = r.Milestones
                .OrderBy(m => m.State switch { MilestoneMark.Coming => 0, MilestoneMark.Reached => 1, MilestoneMark.Late => 2, _ => 3 })
                .Select(m => (m, new Point(X(m.Date), cy))).ToList();
            _laid.Add(new Row(r, top, cy, x0, x1, doneRight, planRight, tone, state, marks,
                Typeset(r.Name, 13, "Ink", weight: 600, maxWidth: Math.Max(20, _left - 22 - 12)),
                Typeset(r.Type, 10.5, "Faint", mono: true, maxWidth: Math.Max(20, _left - 22 - 12)),
                Typeset(ChartText.Percent(r.Done), 14, "Ink", weight: 700),
                Typeset(state, 10.5, ChartText.ToneInk(tone), mono: true)));
        }
    }

    protected override void Draw(DrawingContext dc, Size size)
    {
        var right = TimelineRight;
        if (HoverKey is (string kind, long id) && kind == "p" && ProjectClicked is not null &&
            _laid.FirstOrDefault(r => r.Data.Id == id) is { } hovered)
            dc.DrawGeometry(Paint("Hover"), null, Squircle.Shape(new Rect(-8, hovered.Top + 2, _w + 16, Math.Max(0, _rowHeight - 4)), 12));

        var monthLine = Stroke("LineSoft", 1);
        foreach (var (x, label, at) in _months)
        {
            VLine(dc, monthLine, x, 28, _h - 6);
            if (label is not null) dc.DrawText(label, at);
        }
        if (_now is { } now) VLine(dc, Stroke("Now", 1.4), now.X, 24, _h - 6);

        var surface = Paint("Surface");
        var hairline = Stroke("LineSoft", 1);
        for (var i = 0; i < _laid.Count; i++)
        {
            var r = _laid[i];
            var d = r.Data;
            dc.DrawGeometry(Paint(d.ColourKey), null, Squircle.Shape(new Rect(0, r.Cy - 6, 12, 12), 4.2));
            dc.DrawText(r.Name, Origin(r.Name, 22, r.Cy - 2));
            dc.DrawText(r.Type, Origin(r.Type, 22, r.Cy + 13));

            dc.PushClip(new RectangleGeometry(new Rect(_left - 8, r.Top, Math.Max(0, right - _left + 16), _rowHeight)));
            var bar = new Rect(r.X0, r.Cy - BarHeight / 2, r.X1 - r.X0, BarHeight);
            if (d.End is null)
            {
                // No end date: the track runs to the edge and fades out.
                var keep = Math.Clamp(1 - FadeLength / Math.Max(1, bar.Width), 0, 1);
                var fill = Fade("DotOff", keep);
                dc.DrawGeometry(fill, MakePen(Fade("Line", keep), 1), Squircle.Capsule(bar));
            }
            else dc.DrawGeometry(Paint("DotOff"), Stroke("Line", 1), Squircle.Capsule(bar));
            if (r.Tone == PlanTone.Behind && d.End is not null && r.PlanRight > r.X0)
                dc.DrawGeometry(Paint("AccentSoft"), Stroke("Accent", 1, 0.5),
                    Squircle.Capsule(new Rect(r.X0, bar.Y, Math.Max(BarHeight, r.PlanRight - r.X0), BarHeight)));
            if (r.DoneRight > r.X0)
                dc.DrawGeometry(Paint(d.ColourKey), null, Squircle.Capsule(new Rect(r.X0, bar.Y, r.DoneRight - r.X0, BarHeight)));
            foreach (var (m, at) in r.Marks)
            {
                var coming = m.State == MilestoneMark.Coming;
                var fill = coming ? surface : Paint(ChartText.MarkKey(m.State));
                var pen = coming ? Stroke("Faint", 1.5) : Stroke(ChartText.MarkKey(m.State), 1.5);
                dc.DrawGeometry(fill, pen, Marker(at, MarkerSize, 4));
            }
            dc.Pop();

            dc.DrawText(r.Percent, Origin(r.Percent, _w - 4, r.Cy - 1, Anchor.End));
            dc.DrawText(r.StateText, Origin(r.StateText, _w - 4, r.Cy + 14, Anchor.End));
            if (i < _laid.Count - 1) HLine(dc, hairline, 0, _w, r.Top + _rowHeight);
        }

        if (_now is { } chip)
        {
            dc.DrawGeometry(Paint("NowSoft"), null, Squircle.Shape(chip.Chip, 8));
            dc.DrawText(chip.Text, chip.At);
        }
    }

    /// <summary>A theme colour that holds until a point (0 to 1) of the shape's width, then fades out to the end.</summary>
    private Brush Fade(string key, double keep)
    {
        var c = ColourOf(key);
        var g = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
        g.GradientStops.Add(new GradientStop(c, 0));
        g.GradientStops.Add(new GradientStop(c, keep));
        g.GradientStops.Add(new GradientStop(WithAlpha(c, 0), 1));
        g.Freeze();
        return g;
    }

    protected override void OnHoverChanged()
    {
        if (ProjectClicked is not null) InvalidateVisual();
    }

    protected override Hit? HitAt(Point point)
    {
        foreach (var r in _laid)
        {
            if (point.Y < r.Top || point.Y >= r.Top + _rowHeight) continue;
            var d = r.Data;
            if (point.X >= _left - 8 && point.X <= TimelineRight + 8)
                for (var k = r.Marks.Count - 1; k >= 0; k--)
                {
                    var (m, at) = r.Marks[k];
                    if (Math.Abs(point.X - at.X) > MarkerSize / 2 + 2 || Math.Abs(point.Y - at.Y) > MarkerSize / 2 + 3) continue;
                    var mid = m.Id;
                    return new Hit(("m", mid), m.Name, $"{d.Name}\n{m.Detail ?? ChartText.Milestone(m.State, m.Date)}",
                        MilestoneClicked is null ? null : () => MilestoneClicked?.Invoke(mid));
                }
            var onBar = point.X >= r.X0 - 2 && point.X <= r.X1 + 2 && Math.Abs(point.Y - r.Cy) <= BarHeight / 2 + 3;
            var onName = point.X < _left - 8 || point.X > TimelineRight + 8;
            if (!onBar && !onName) return null;
            var id = d.Id;
            var span = $"{ChartText.Date(d.Start)} to {(d.End is { } end ? ChartText.Date(end) : "no end date")}";
            var detail = $"{ChartText.Percent(d.Done)} done, {(d.Planned is { } planned ? ChartText.Percent(planned) + " planned by today" : "no plan")}. {r.State}.\n{span}";
            return new Hit(("p", id), d.Name, detail, ProjectClicked is null ? null : () => ProjectClicked?.Invoke(id));
        }
        return null;
    }

    protected override string Summary()
    {
        if (_rows.Count == 0) return "No projects";
        var states = _rows.Select(r => ChartText.PlanState(r.Done, r.Planned).Tone).ToList();
        var behind = states.Count(t => t == PlanTone.Behind);
        var ahead = states.Count(t => t == PlanTone.Ahead);
        return $"{_rows.Count} projects; {behind} behind plan, {ahead} ahead; today {ChartText.Day(_today)}";
    }
}
