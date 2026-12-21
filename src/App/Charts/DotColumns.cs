namespace ProjectFileTracker.Desktop;

/// <summary>Part of a dot column: so many dots in one colour, stacked on the part below.</summary>
public sealed record DotSegment(int Count, string ColourKey);

/// <summary>One column of dots, filled from the bottom by its segments.</summary>
/// <param name="Label">Shown under the column in mono ("M", "SS").</param>
/// <param name="Today">The label is drawn in the today colour.</param>
/// <param name="Tip">The tip's first line ("Mon 14 Dec"); with no tip and no label the column shows no tip.</param>
/// <param name="TipDetail">The tip's other lines ("3 h").</param>
/// <param name="Tag">Anything the screen needs back when the column is clicked, such as the day.</param>
public sealed record DotColumn(IReadOnlyList<DotSegment> Segments, string? Label = null, bool Today = false,
    string? Tip = null, string? TipDetail = null, object? Tag = null);

/// <summary>
/// Columns of dots stacked from the bottom: progress per week, hours per day, mails per week, or (with three dots
/// per column) tasks and progress per project. Unlit dots are drawn in DotOff, so each column shows its full height.
/// Columns are spread evenly across the width; with more than one dot per column, each sits in the middle of an
/// equal share of the width.
/// </summary>
public sealed class DotColumns : ChartElement
{
    private const double LabelSpace = 18;
    private IReadOnlyList<DotColumn> _columns = Array.Empty<DotColumn>();
    private int _rows = 9, _per = 1;
    private double _pitch = 8.2, _radius = 2.6;
    private string _offKey = "DotOff";
    private readonly List<(string Key, Geometry Dots)> _layers = new();
    private readonly List<(double Left, double Right, double LabelX)> _slots = new();

    /// <summary>Raised when a column is clicked. Columns show a hand cursor only while someone listens.</summary>
    public event Action<DotColumn>? ColumnClicked;

    public IReadOnlyList<DotColumn> Columns { get => _columns; set { _columns = value ?? Array.Empty<DotColumn>(); Changed(); } }

    /// <summary>Dots in each column (9 on the project tiles, 10 on the All projects tiles).</summary>
    public int Rows { get => _rows; set { _rows = Math.Max(1, value); Changed(); } }

    /// <summary>Dots side by side in a column: 1, or 3 for the per-project groups.</summary>
    public int DotsPerColumn { get => _per; set { _per = Math.Max(1, value); Changed(); } }

    public double Pitch { get => _pitch; set { _pitch = value; Changed(); } }

    public double DotRadius { get => _radius; set { _radius = value; Changed(); } }

    public string OffKey { get => _offKey; set { _offKey = value; Repaint(); } }

    private bool HasLabels => _columns.Any(c => !string.IsNullOrEmpty(c.Label));

    protected override Size MeasureOverride(Size available) =>
        new(WidthFrom(available, 212), _rows * _pitch + (HasLabels ? LabelSpace : 0));

    protected override void Build(Size size)
    {
        _layers.Clear();
        _slots.Clear();
        var n = _columns.Count;
        if (n == 0) return;
        var w = size.Width;
        var byKey = new Dictionary<string, List<Point>> { [_offKey] = new() };
        for (var i = 0; i < n; i++)
        {
            var centres = new List<double>();
            double left, right, labelX;
            if (_per <= 1)
            {
                // The first column at the left edge, the last at the right edge, the rest evenly between.
                var gap = n > 1 ? (w - n * _pitch) / (n - 1) : 0;
                var step = _pitch + gap;
                var cx = i * step + _pitch / 2;
                centres.Add(cx);
                (left, right, labelX) = (cx - step / 2, cx + step / 2, cx);
            }
            else
            {
                var share = w / n;
                var x0 = i * share + (share - _per * _pitch) / 2;
                for (var c = 0; c < _per; c++) centres.Add(x0 + c * _pitch + _pitch / 2);
                (left, right, labelX) = (i * share, (i + 1) * share, x0 + _per * _pitch / 2);
            }
            _slots.Add((left, right, labelX));

            var fills = new List<string>(_rows);
            foreach (var s in _columns[i].Segments)
                for (var k = 0; k < s.Count && fills.Count < _rows; k++) fills.Add(s.ColourKey);
            foreach (var cx in centres)
                for (var y = 0; y < _rows; y++)
                {
                    var key = y < fills.Count ? fills[y] : _offKey;
                    if (!byKey.TryGetValue(key, out var list)) byKey[key] = list = new List<Point>();
                    list.Add(new Point(cx, (_rows - 1 - y) * _pitch + _pitch / 2));
                }
        }
        foreach (var (key, points) in byKey) _layers.Add((key, Dots(points, _radius)));
    }

    protected override void Draw(DrawingContext dc, Size size)
    {
        foreach (var (key, dots) in _layers) dc.DrawGeometry(Paint(key), null, dots);
        var baseline = _rows * _pitch + LabelSpace - 2;
        for (var i = 0; i < _slots.Count && i < _columns.Count; i++)
        {
            if (_columns[i].Label is not { Length: > 0 } label) continue;
            var t = Typeset(label, 10.5, _columns[i].Today ? "Now" : "Faint", mono: true);
            dc.DrawText(t, Origin(t, _slots[i].LabelX, baseline, Anchor.Middle));
        }
    }

    protected override Hit? HitAt(Point point)
    {
        for (var i = 0; i < _slots.Count && i < _columns.Count; i++)
        {
            if (point.X < _slots[i].Left || point.X >= _slots[i].Right) continue;
            var column = _columns[i];
            var title = column.Tip ?? column.Label;
            if (string.IsNullOrEmpty(title)) return null;
            var detail = column.TipDetail ?? (column.Tip is null ? Count(column).ToString(ChartText.Words) : null);
            return new Hit(i, title, detail, ColumnClicked is null ? null : () => ColumnClicked?.Invoke(column));
        }
        return null;
    }

    private static int Count(DotColumn c) => c.Segments.Sum(s => s.Count);

    protected override string Summary() => string.Join("; ", _columns
        .Where(c => !string.IsNullOrEmpty(c.Tip ?? c.Label))
        .Select(c => $"{c.Tip ?? c.Label} {c.TipDetail ?? Count(c).ToString(ChartText.Words)}"));
}
