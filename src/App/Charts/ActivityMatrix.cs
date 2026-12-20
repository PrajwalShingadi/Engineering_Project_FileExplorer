namespace ProjectFileTracker.Desktop;

/// <summary>One project's row of the activity matrix: its hours in each week, in the order of the matrix's weeks.</summary>
public sealed record ActivityRow(long Id, string Code, string Name, string ColourKey, IReadOnlyList<double> Hours);

/// <summary>
/// Activity: projects by weeks. Each cell is a squircle; a week with hours takes the project's colour, stronger the
/// more hours were logged (the pattern only: the exact hours are in the tip). Row labels and a few week labels in
/// mono. The matrix keeps its own size (21 unit cells) and sits at the left of the space it is given.
/// </summary>
public sealed class ActivityMatrix : ChartElement
{
    private const double LabelBelow = 22;
    private IReadOnlyList<DateTime> _weeks = Array.Empty<DateTime>();
    private IReadOnlyList<ActivityRow> _rows = Array.Empty<ActivityRow>();
    private double _cell = 21, _gap = 4.5, _labelWidth = 40, _radius = 7.5, _full;
    private int _labelEvery = 4;

    /// <summary>Raised with the project's id and the week's first day when a cell is clicked.</summary>
    public event Action<long, DateTime>? CellClicked;

    /// <summary>The first day of each week, left to right.</summary>
    public IReadOnlyList<DateTime> Weeks { get => _weeks; set { _weeks = value ?? Array.Empty<DateTime>(); Changed(); } }

    public IReadOnlyList<ActivityRow> Rows { get => _rows; set { _rows = value ?? Array.Empty<ActivityRow>(); Changed(); } }

    public double CellSize { get => _cell; set { _cell = value; Changed(); } }

    public double Gap { get => _gap; set { _gap = value; Changed(); } }

    /// <summary>Space for the row labels on the left (40).</summary>
    public double LabelWidth { get => _labelWidth; set { _labelWidth = value; Changed(); } }

    public double Radius { get => _radius; set { _radius = value; Changed(); } }

    /// <summary>Hours in a week that give the full colour; 0 takes the most hours of any cell.</summary>
    public double FullHours { get => _full; set { _full = Math.Max(0, value); Changed(); } }

    /// <summary>A week label under every so many columns (4).</summary>
    public int LabelEvery { get => _labelEvery; set { _labelEvery = Math.Max(1, value); Changed(); } }

    private double Pitch => _cell + _gap;

    private double Full()
    {
        if (_full > 0) return _full;
        var most = _rows.SelectMany(r => r.Hours).DefaultIfEmpty(0).Max();
        return most > 0 ? most : 1;
    }

    private Rect Cell(int row, int column) => new(_labelWidth + column * Pitch, row * Pitch, _cell, _cell);

    protected override Size MeasureOverride(Size available) =>
        new(_labelWidth + Math.Max(0, _weeks.Count * Pitch - _gap), _rows.Count * Pitch + LabelBelow);

    protected override void Build(Size size) { }

    protected override void Draw(DrawingContext dc, Size size)
    {
        var full = Full();
        var off = Paint("DotOff");
        for (var r = 0; r < _rows.Count; r++)
        {
            var row = _rows[r];
            var label = Typeset(row.Code, 11, "Muted", mono: true, maxWidth: Math.Max(10, _labelWidth - 4));
            dc.DrawText(label, Origin(label, 0, r * Pitch + _cell / 2 + 4));
            for (var c = 0; c < _weeks.Count; c++)
            {
                var shape = Squircle.Shape(Cell(r, c), _radius);
                dc.DrawGeometry(off, null, shape);
                var v = c < row.Hours.Count ? row.Hours[c] : 0;
                if (v <= 0) continue;
                // Shade steps of 2 %, so that the brushes can be kept.
                var shade = Math.Round((0.18 + 0.82 * Math.Min(v / full, 1)) * 50) / 50;
                dc.DrawGeometry(Paint(row.ColourKey, shade), null, shape);
            }
        }
        var baseline = _rows.Count * Pitch + 16;
        for (var c = 0; c < _weeks.Count; c += _labelEvery)
        {
            var t = Typeset(ChartText.Day(_weeks[c]), 10.5, "Faint", mono: true);
            dc.DrawText(t, Origin(t, _labelWidth + c * Pitch, baseline));
        }
        if (HoverKey is ValueTuple<int, int> hover && hover.Item1 < _rows.Count && hover.Item2 < _weeks.Count)
            Squircle.Draw(dc, null, Stroke("Muted", 1.2), Rect.Inflate(Cell(hover.Item1, hover.Item2), 2, 2), _radius + 2);
    }

    protected override void OnHoverChanged() => InvalidateVisual();

    protected override Hit? HitAt(Point point)
    {
        if (point.X < _labelWidth) return null;
        var c = (int)Math.Floor((point.X - _labelWidth + _gap / 2) / Pitch);
        var r = (int)Math.Floor((point.Y + _gap / 2) / Pitch);
        if (r < 0 || r >= _rows.Count || c < 0 || c >= _weeks.Count) return null;
        var row = _rows[r];
        var week = _weeks[c];
        var v = c < row.Hours.Count ? row.Hours[c] : 0;
        var id = row.Id;
        return new Hit((r, c), $"{row.Code} · {row.Name}", $"Week of {ChartText.Day(week)}: {(v > 0 ? ChartText.Hours(v) : "no time logged")}",
            CellClicked is null ? null : () => CellClicked?.Invoke(id, week));
    }

    protected override string Summary()
    {
        if (_rows.Count == 0 || _weeks.Count == 0) return "No activity";
        var cells = _rows.SelectMany(r => r.Hours.Take(_weeks.Count).Select((v, c) => (r, v, c))).ToList();
        var weeks = _weeks.Count == 1 ? "1 week" : $"{_weeks.Count} weeks";
        if (cells.Count == 0 || cells.Max(x => x.v) <= 0) return $"{_rows.Count} projects over {weeks}; no time logged";
        var best = cells.MaxBy(x => x.v);
        return $"{_rows.Count} projects over {weeks}; most: {best.r.Code}, week of {ChartText.Day(_weeks[best.c])}, {ChartText.Hours(best.v)}";
    }
}
