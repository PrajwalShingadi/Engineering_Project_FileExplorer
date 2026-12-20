namespace ProjectFileTracker.Desktop;

/// <summary>
/// A bullet bar for lists and rows: a grey capsule track, the done part in ink (orange when behind), and a tick where
/// the work should be by now. Without a planned value it is a plain share bar (as for the hours of a task).
/// </summary>
public sealed class BulletBar : ChartElement
{
    private const double Overhang = 3;
    private double _done;
    private double? _planned;
    private bool? _behind;
    private string? _fillKey, _tipTitle, _tipDetail;
    private double _barHeight = 6;

    /// <summary>Raised when the bar is clicked; it shows a hand cursor only while someone listens.</summary>
    public event Action? Clicked;

    /// <summary>Percentage done, 0 to 100.</summary>
    public double Done { get => _done; set { _done = value; Changed(); } }

    /// <summary>Percentage planned by now; null draws no tick.</summary>
    public double? Planned { get => _planned; set { _planned = value; Changed(); } }

    /// <summary>Behind plan; when null it is worked out from done and planned (<see cref="ChartText.PlanState"/>).</summary>
    public bool? Behind { get => _behind; set { _behind = value; Repaint(); } }

    /// <summary>The fill's colour key, in place of ink or orange (for example Accent for the hours of a task).</summary>
    public string? FillKey { get => _fillKey; set { _fillKey = value; Repaint(); } }

    /// <summary>Height of the track, 6 to 8.</summary>
    public double BarHeight { get => _barHeight; set { _barHeight = Math.Clamp(value, 2, 16); Changed(); } }

    /// <summary>The tip's first line; "Progress" when null.</summary>
    public string? TipTitle { get => _tipTitle; set { _tipTitle = value; Describe(); } }

    /// <summary>The tip's second line; "38% done, 46% planned" when null.</summary>
    public string? TipDetail { get => _tipDetail; set { _tipDetail = value; Describe(); } }

    private bool IsBehind => _behind ?? (_planned is { } p && ChartText.PlanState(_done, p).Tone == PlanTone.Behind);

    protected override Size MeasureOverride(Size available) => new(WidthFrom(available, 90), _barHeight + 2 * Overhang);

    protected override void Build(Size size) { }

    protected override void Draw(DrawingContext dc, Size size)
    {
        var w = size.Width;
        var track = new Rect(0, Overhang, w, _barHeight);
        dc.DrawGeometry(Paint("DotOff"), null, Squircle.Capsule(track));
        if (_done > 0)
        {
            var fill = new Rect(0, Overhang, Math.Max(_barHeight, w * Math.Clamp(_done, 0, 100) / 100), _barHeight);
            dc.DrawGeometry(Paint(_fillKey ?? (IsBehind ? "Accent" : "Ink")), null, Squircle.Capsule(fill));
        }
        if (_planned is { } planned)
        {
            var x = Math.Clamp(w * Math.Clamp(planned, 0, 100) / 100, 1.5, Math.Max(1.5, w - 1.5));
            // A rim in the card's colour, so that the tick reads on the fill too.
            dc.DrawGeometry(Paint("Surface"), null, Squircle.Capsule(new Rect(x - 2, 0, 4, size.Height)));
            dc.DrawGeometry(Paint("Ink"), null, Squircle.Capsule(new Rect(x - 1, 0.5, 2, Math.Max(0, size.Height - 1))));
        }
    }

    protected override Hit? HitAt(Point point) =>
        new("bar", _tipTitle ?? "Progress", Words(), Clicked is null ? null : () => Clicked?.Invoke());

    private string Words() => _tipDetail ?? (_planned is { } p
        ? $"{ChartText.Percent(_done)} done, {ChartText.Percent(p)} planned"
        : $"{ChartText.Percent(_done)}");

    protected override string Summary() => (_tipTitle is null ? "" : _tipTitle + ": ") + Words();
}
