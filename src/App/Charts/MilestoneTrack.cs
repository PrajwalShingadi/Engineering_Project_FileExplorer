namespace ProjectFileTracker.Desktop;

/// <summary>What the labels under a milestone track say: the milestones' names, or their dates.</summary>
public enum TrackLabels { Names, Dates }

/// <summary>
/// Milestones on a dotted line, with today. Dots up to today are in ink, later ones grey. Each milestone is a
/// squircle marker on the nearest dot: reached in ink, due in amber, missed in orange, coming in grey. Labels go under
/// the first milestone, today and the last; a label that would touch another is left out (today wins).
/// </summary>
public sealed class MilestoneTrack : ChartElement
{
    private const double Inset = 4, LineY = 32, Pitch = 7.85, DotRadius = 1.6, MarkerSize = 10, MarkerRadius = 3.6, LabelBase = 56;
    private IReadOnlyList<ChartMilestone> _milestones = Array.Empty<ChartMilestone>();
    private DateTime _today = DateTime.Today;
    private DateTime? _from, _to;
    private TrackLabels _labels = TrackLabels.Names;
    private Geometry _passed = Geometry.Empty, _ahead = Geometry.Empty;
    private readonly List<(ChartMilestone M, Point At)> _marks = new();
    private Point? _todayMark;
    private readonly List<(FormattedText Text, Point At)> _texts = new();

    /// <summary>Raised with the milestone's id when its marker is clicked.</summary>
    public event Action<long>? MilestoneClicked;

    public IReadOnlyList<ChartMilestone> Milestones { get => _milestones; set { _milestones = value ?? Array.Empty<ChartMilestone>(); Changed(); } }

    public DateTime Today { get => _today; set { _today = value.Date; Changed(); } }

    /// <summary>The start of the line; when null, the earlier of today and the first milestone.</summary>
    public DateTime? From { get => _from; set { _from = value; Changed(); } }

    /// <summary>The end of the line; when null, the later of today and the last milestone.</summary>
    public DateTime? To { get => _to; set { _to = value; Changed(); } }

    public TrackLabels Labels { get => _labels; set { _labels = value; Changed(); } }

    private (DateTime From, DateTime To) Range()
    {
        var dates = _milestones.Select(m => m.Date.Date).Append(_today).ToList();
        var from = _from?.Date ?? dates.Min();
        var to = _to?.Date ?? dates.Max();
        return to > from ? (from, to) : (from, from.AddDays(1));
    }

    protected override Size MeasureOverride(Size available) => new(WidthFrom(available, 212), 64);

    protected override void Build(Size size)
    {
        _marks.Clear();
        _texts.Clear();
        _todayMark = null;
        var length = Math.Max(1, size.Width - 2 * Inset);
        var n = Math.Max(2, (int)Math.Round(length / Pitch) + 1);
        var step = length / (n - 1);
        var (from, to) = Range();
        var span = (to - from).TotalDays;
        int Index(DateTime d) => (int)Math.Round(Math.Clamp((d.Date - from).TotalDays / span, 0, 1) * (n - 1));
        double X(int i) => Inset + i * step;

        var todayIndex = _today < from ? -1 : _today > to ? n : Index(_today);
        var passed = new List<Point>();
        var ahead = new List<Point>();
        for (var i = 0; i < n; i++) (i <= todayIndex ? passed : ahead).Add(new Point(X(i), LineY));
        _passed = Dots(passed, DotRadius);
        _ahead = Dots(ahead, DotRadius);

        // Coming first, so that a reached, missed or due marker on the same dot stays on top.
        foreach (var m in _milestones.OrderBy(m => m.State switch { MilestoneMark.Coming => 0, MilestoneMark.Reached => 1, MilestoneMark.Late => 2, _ => 3 }))
            _marks.Add((m, new Point(X(Index(m.Date)), LineY)));
        var atToday = todayIndex >= 0 && todayIndex < n
            ? _marks.Where(k => Math.Abs(k.At.X - X(todayIndex)) < 0.5).Select(k => (ChartMilestone?)k.M).LastOrDefault()
            : null;
        if (todayIndex >= 0 && todayIndex < n && atToday is null) _todayMark = new Point(X(todayIndex), LineY);

        // Labels, today first; one that would touch a label already placed is left out.
        var placed = new List<Rect>();
        void Label(string text, string key, double x)
        {
            var t = Typeset(text, 10, key, mono: true);
            var left = Math.Clamp(x - t.Width / 2, 0, Math.Max(0, size.Width - t.Width));
            var at = new Point(left, LabelBase - t.Baseline);
            var box = Box(t, at);
            if (placed.Any(p => Rect.Inflate(p, 4, 0).IntersectsWith(box))) return;
            placed.Add(box);
            _texts.Add((t, at));
        }
        if (todayIndex >= 0 && todayIndex < n)
            Label("Today", atToday is { } m0 ? ChartText.MarkInk(m0.State, "Now") : "Now", X(todayIndex));
        var byDate = _milestones.OrderBy(m => m.Date).ToList();
        if (byDate.Count > 0)
        {
            string Name(ChartMilestone m) => _labels == TrackLabels.Dates ? ChartText.Day(m.Date) : m.ShortName ?? m.Name;
            Label(Name(byDate[0]), ChartText.MarkInk(byDate[0].State, "Faint"), X(Index(byDate[0].Date)));
            if (byDate.Count > 1) Label(Name(byDate[^1]), ChartText.MarkInk(byDate[^1].State, "Faint"), X(Index(byDate[^1].Date)));
        }
    }

    protected override void Draw(DrawingContext dc, Size size)
    {
        dc.DrawGeometry(Paint("Ink"), null, _passed);
        dc.DrawGeometry(Paint("DotMid"), null, _ahead);
        if (_todayMark is { } now) dc.DrawGeometry(Paint("Now"), null, Marker(now, 6));
        foreach (var (m, at) in _marks)
            dc.DrawGeometry(Paint(ChartText.MarkKey(m.State)), null, Marker(at, MarkerSize, MarkerRadius));
        foreach (var (t, at) in _texts) dc.DrawText(t, at);
    }

    protected override Hit? HitAt(Point point)
    {
        if (Math.Abs(point.Y - LineY) > 10) return null;
        // The marker drawn last (on top) wins.
        for (var i = _marks.Count - 1; i >= 0; i--)
        {
            var (m, at) = _marks[i];
            if (Math.Abs(point.X - at.X) > MarkerSize / 2 + 2) continue;
            var id = m.Id;
            return new Hit(("m", id), m.Name, m.Detail ?? ChartText.Milestone(m.State, m.Date),
                MilestoneClicked is null ? null : () => MilestoneClicked?.Invoke(id));
        }
        return null;
    }

    protected override string Summary()
    {
        if (_milestones.Count == 0) return "No milestones";
        var counts = new[] { MilestoneMark.Reached, MilestoneMark.DueSoon, MilestoneMark.Late, MilestoneMark.Coming }
            .Select(s => (s, n: _milestones.Count(m => m.State == s)))
            .Where(p => p.n > 0)
            .Select(p => $"{p.n} {p.s.ToString().ToLowerInvariant()}");
        var next = _milestones.Where(m => m.State is MilestoneMark.DueSoon or MilestoneMark.Coming).OrderBy(m => m.Date).FirstOrDefault();
        return string.Join(", ", counts) + (next is null ? "" : $". Next: {next.Name}, {ChartText.Day(next.Date)}");
    }
}
