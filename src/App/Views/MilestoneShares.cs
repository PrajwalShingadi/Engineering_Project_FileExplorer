namespace ProjectFileTracker.Desktop;

/// <summary>One part of the project on the share bar: a milestone, or (Id null) the share not given to a milestone yet.</summary>
/// <param name="Share">Its share of the project, in percent.</param>
/// <param name="Earned">How much of its share it has earned, in percent of the project.</param>
/// <param name="Detail">The second line of its tip, such as "Target 20 Dec 2026".</param>
public sealed record SharePart(long? Id, string Name, double Share, double Earned, MilestoneMark State, string Detail);

/// <summary>
/// The project split into its milestones: one capsule per milestone, as long as its share and filled as far as it has
/// earned (orange when it is late). The share not given to a milestone yet is a dashed capsule at the end. A tick shows
/// where the work was planned to be by today. Under each part go its name and "12 of 30%". A click on a part chooses
/// its milestone.
/// </summary>
public sealed class MilestoneShares : ChartElement
{
    private const double Gap = 4, BarTop = 4, BarHeight = 10, NameBase = 31, ShareBase = 46, MinPart = 10;
    private IReadOnlyList<SharePart> _parts = Array.Empty<SharePart>();
    private double? _planned;
    private long? _chosen;
    private readonly List<Laid> _laid = new();
    private double _tickX = -1;

    private sealed record Laid(SharePart Part, Rect Bar, FormattedText? Name, FormattedText? Share, FormattedText? ChosenName);

    /// <summary>Raised with the milestone's id when its part is clicked.</summary>
    public event Action<long>? MilestoneClicked;

    public IReadOnlyList<SharePart> Parts { get => _parts; set { _parts = value ?? Array.Empty<SharePart>(); Changed(); } }

    /// <summary>Percentage planned by today; null draws no tick.</summary>
    public double? Planned { get => _planned; set { _planned = value; Changed(); } }

    /// <summary>The chosen milestone: its name is drawn in ink and its part outlined.</summary>
    public long? Chosen
    {
        get => _chosen;
        set
        {
            if (_chosen == value) return;
            _chosen = value;
            Repaint();
        }
    }

    protected override Size MeasureOverride(Size available) => new(WidthFrom(available, 480), 52);

    protected override void Build(Size size)
    {
        _laid.Clear();
        _tickX = -1;
        if (_parts.Count == 0) return;
        var room = Math.Max(0, size.Width - Gap * (_parts.Count - 1));
        var total = Math.Max(1, _parts.Sum(p => Math.Max(0, p.Share)));
        // Every part gets at least a small capsule, so that a milestone with no share can still be seen and clicked.
        var widths = _parts.Select(p => Math.Max(MinPart, room * Math.Max(0, p.Share) / total)).ToList();
        var sum = widths.Sum();
        if (sum > room && sum > 0) widths = widths.Select(w => w * room / sum).ToList();

        var x = 0.0;
        var before = 0.0; // share of the parts to the left
        for (var i = 0; i < _parts.Count; i++)
        {
            var p = _parts[i];
            var w = widths[i];
            var bar = new Rect(x, BarTop, w, BarHeight);
            FormattedText? name = null, share = null, chosen = null;
            if (w >= 36)
            {
                var label = Math.Max(10, w - 6);
                name = Typeset(p.Name, 12, p.Id is null ? "Faint" : "Muted", weight: 500, maxWidth: label);
                chosen = p.Id is null ? null : Typeset(p.Name, 12, "Ink", weight: 600, maxWidth: label);
                share = Typeset(p.Id is null ? $"{p.Share:0}%" : $"{p.Earned:0.#} of {p.Share:0}%", 10.5, "Faint", mono: true, maxWidth: label);
            }
            _laid.Add(new Laid(p, bar, name, share, chosen));
            if (_planned is { } planned && _tickX < 0 && planned <= before + p.Share && p.Share > 0)
                _tickX = bar.X + bar.Width * Math.Clamp((planned - before) / p.Share, 0, 1);
            before += Math.Max(0, p.Share);
            x += w + Gap;
        }
        if (_planned is not null && _tickX < 0 && _laid.Count > 0) _tickX = _laid[^1].Bar.Right;
    }

    protected override void Draw(DrawingContext dc, Size size)
    {
        foreach (var l in _laid)
        {
            var p = l.Part;
            var shape = Squircle.Capsule(l.Bar);
            if (p.Id is null)
            {
                // Not given to a milestone: an empty, dashed capsule.
                dc.DrawGeometry(null, Stroke("Faint", 1.2, dash: 3, gap: 3), Squircle.Capsule(Rect.Inflate(l.Bar, -0.6, -0.6)));
            }
            else
            {
                dc.DrawGeometry(Paint("DotOff"), null, shape);
                var earned = p.Share <= 0 ? (p.State == MilestoneMark.Reached ? 1 : 0) : Math.Clamp(p.Earned / p.Share, 0, 1);
                if (earned > 0)
                {
                    var fill = new Rect(l.Bar.X, l.Bar.Y, Math.Max(Math.Min(BarHeight, l.Bar.Width), l.Bar.Width * earned), BarHeight);
                    dc.DrawGeometry(Paint(p.State == MilestoneMark.Late ? "Accent" : "Ink"), null, Squircle.Capsule(fill));
                }
                var on = p.Id == _chosen;
                var hovered = HoverKey is long id && id == p.Id;
                if (on || hovered)
                    dc.DrawGeometry(null, Stroke(on ? "Ink" : "Faint", 1.2), Squircle.Capsule(Rect.Inflate(l.Bar, 2, 2)));
            }
            var name = p.Id is not null && p.Id == _chosen ? l.ChosenName ?? l.Name : l.Name;
            if (name is not null) dc.DrawText(name, Origin(name, l.Bar.X + 1, NameBase));
            if (l.Share is not null) dc.DrawText(l.Share, Origin(l.Share, l.Bar.X + 1, ShareBase));
        }
        if (_tickX >= 0)
        {
            var x = Math.Clamp(_tickX, 1.5, Math.Max(1.5, size.Width - 1.5));
            var height = BarTop * 2 + BarHeight;
            // A rim in the card's colour, so that the tick reads on the fill too.
            dc.DrawGeometry(Paint("Surface"), null, Squircle.Capsule(new Rect(x - 2, 0, 4, height)));
            dc.DrawGeometry(Paint("Ink"), null, Squircle.Capsule(new Rect(x - 1, 0.5, 2, height - 1)));
        }
    }

    protected override void OnHoverChanged() => InvalidateVisual();

    protected override Hit? HitAt(Point point)
    {
        if (point.Y > ShareBase + 6) return null;
        foreach (var l in _laid)
        {
            if (point.X < l.Bar.X - Gap / 2 || point.X > l.Bar.Right + Gap / 2) continue;
            var p = l.Part;
            if (p.Id is not { } id) return new Hit("free", p.Name, p.Detail);
            return new Hit(id, p.Name, p.Detail, MilestoneClicked is null ? null : () => MilestoneClicked?.Invoke(id));
        }
        return null;
    }

    protected override string Summary()
    {
        var milestones = _parts.Where(p => p.Id is not null).ToList();
        if (milestones.Count == 0) return "No milestones";
        var earned = milestones.Sum(p => p.Earned);
        var free = _parts.Where(p => p.Id is null).Sum(p => p.Share);
        return $"{Glance.Count(milestones.Count, "milestone", "milestones")}, {earned:0.#}% earned" +
               (free > 0 ? $", {free:0}% not given to a milestone" : "");
    }
}
