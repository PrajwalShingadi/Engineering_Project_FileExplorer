using System.Globalization;

namespace ProjectFileTracker.Desktop;

/// <summary>
/// A year on the Timesheet: every day a small squircle square, a column per week from Monday to Sunday, tinted by how
/// full the day was (the share of a working day logged on it). Today is outlined in the today colour. Clicking a day
/// or a month's name opens that month. Drawn in one pass, so a whole year stays quick.
/// </summary>
public sealed class YearDays : ChartElement
{
    private const double Left = 34, Top = 20, Gap = 3, Smallest = 11, Largest = 22;
    private static readonly CultureInfo Words = CultureInfo.InvariantCulture;

    /// <summary>How strong each level of fullness is: under a quarter, under a half, under 90% and a full day.</summary>
    public static readonly double[] Strengths = { 0.3, 0.5, 0.75, 1.0 };

    private int _year = DateTime.Today.Year;
    private IReadOnlyDictionary<DateOnly, int> _minutes = new Dictionary<DateOnly, int>();
    private double _dayMinutes = 480;
    private DateOnly _today = DateOnly.FromDateTime(DateTime.Today);

    private double _cell = 14;
    private DateOnly _start;
    private int _weeks;
    private readonly List<(string Key, double Alpha, Geometry Shape)> _layers = new();
    private Rect? _todayBox;
    private readonly List<(FormattedText Text, Point At, DateOnly First)> _months = new();

    /// <summary>Raised with the day when a day is clicked.</summary>
    public event Action<DateOnly>? DayClicked;

    /// <summary>Raised with the first day of the month when a month's name is clicked.</summary>
    public event Action<DateOnly>? MonthClicked;

    public int Year { get => _year; set { _year = value; Changed(); } }

    /// <summary>The minutes logged on each day.</summary>
    public IReadOnlyDictionary<DateOnly, int> Minutes { get => _minutes; set { _minutes = value ?? new Dictionary<DateOnly, int>(); Changed(); } }

    /// <summary>The minutes of a working day, for how full a day was.</summary>
    public double DayMinutes { get => _dayMinutes; set { _dayMinutes = Math.Max(1, value); Changed(); } }

    public DateOnly Today { get => _today; set { _today = value; Changed(); } }

    /// <summary>0 for nothing logged, then 1 to 4: under a quarter, under a half, under 90%, a full working day or more.</summary>
    public static int Level(int minutes, double dayMinutes)
    {
        if (minutes <= 0) return 0;
        var share = minutes / Math.Max(1, dayMinutes);
        return share < 0.25 ? 1 : share < 0.5 ? 2 : share < 0.9 ? 3 : 4;
    }

    private int Weeks()
    {
        var jan = new DateOnly(_year, 1, 1);
        var dec = new DateOnly(_year, 12, 31);
        return (TimeService.Monday(dec).DayNumber - TimeService.Monday(jan).DayNumber) / 7 + 1;
    }

    private double CellFor(double width) => Math.Clamp(Math.Floor((width - Left) / Math.Max(1, Weeks())), Smallest, Largest);

    protected override Size MeasureOverride(Size available)
    {
        var width = WidthFrom(available, Left + Weeks() * 14);
        return new Size(width, Top + 7 * CellFor(width));
    }

    private Rect Square(DateOnly day)
    {
        var column = (day.DayNumber - _start.DayNumber) / 7;
        var row = ((int)day.DayOfWeek + 6) % 7;
        return new Rect(Left + column * _cell, Top + row * _cell, _cell - Gap, _cell - Gap);
    }

    protected override void Build(Size size)
    {
        _layers.Clear();
        _months.Clear();
        _todayBox = null;
        _weeks = Weeks();
        _cell = CellFor(size.Width);
        var jan = new DateOnly(_year, 1, 1);
        var dec = new DateOnly(_year, 12, 31);
        _start = TimeService.Monday(jan);

        var groups = new Dictionary<int, GeometryGroup>();
        var radius = (_cell - Gap) * 0.36;
        var shape = Squircle.Shape(new Rect(0, 0, _cell - Gap, _cell - Gap), radius);
        for (var day = jan; day <= dec; day = day.AddDays(1))
        {
            var level = Level(_minutes.GetValueOrDefault(day), _dayMinutes);
            if (!groups.TryGetValue(level, out var group)) groups[level] = group = new GeometryGroup();
            var box = Square(day);
            group.Children.Add(new GeometryGroup { Children = { shape }, Transform = new TranslateTransform(box.X, box.Y) });
            if (day == _today) _todayBox = box;
        }
        foreach (var (level, group) in groups.OrderBy(g => g.Key))
        {
            group.Freeze();
            _layers.Add(level == 0 ? ("DotOff", 1, group) : ("Heat2", Strengths[level - 1], group));
        }

        var thisMonth = new DateOnly(_today.Year, _today.Month, 1);
        for (var m = 1; m <= 12; m++)
        {
            var first = new DateOnly(_year, m, 1);
            var x = Left + (first.DayNumber - _start.DayNumber) / 7 * _cell;
            var t = Typeset(first.ToString("MMM", Words), 10.5, first == thisMonth ? "Now" : "Faint", mono: true, weight: first == thisMonth ? 500 : 400);
            _months.Add((t, Origin(t, x, Top - 7), first));
        }
    }

    protected override void Draw(DrawingContext dc, Size size)
    {
        foreach (var (key, alpha, shape) in _layers) dc.DrawGeometry(Paint(key, alpha), null, shape);
        if (_todayBox is { } box)
        {
            var ring = new Rect(box.X - 1.5, box.Y - 1.5, box.Width + 3, box.Height + 3);
            Squircle.Draw(dc, null, Stroke("Now", 1.4), ring, ring.Width * 0.36);
        }
        foreach (var (row, name) in new[] { (0, "Mon"), (2, "Wed"), (4, "Fri") })
        {
            var t = Typeset(name, 10, "Faint", mono: true);
            dc.DrawText(t, Origin(t, 0, Top + row * _cell + (_cell - Gap) / 2 + 3.5));
        }
        foreach (var (t, at, _) in _months) dc.DrawText(t, at);
    }

    protected override Hit? HitAt(Point point)
    {
        if (point.Y < Top)
        {
            foreach (var (t, at, first) in _months)
                if (point.X >= at.X - 2 && point.X <= at.X + t.Width + 2)
                    return new Hit(("month", first), first.ToString("MMMM yyyy", Words), "Open this month",
                        MonthClicked is null ? null : () => MonthClicked?.Invoke(first));
            return null;
        }
        var column = (int)Math.Floor((point.X - Left) / _cell);
        var row = (int)Math.Floor((point.Y - Top) / _cell);
        if (point.X < Left || column < 0 || column >= _weeks || row < 0 || row > 6) return null;
        var day = _start.AddDays(column * 7 + row);
        if (day.Year != _year) return null;
        var minutes = _minutes.GetValueOrDefault(day);
        return new Hit(day, day.ToString("ddd d MMM yyyy", Words), minutes > 0 ? TimeService.Hours(minutes) : "Nothing logged",
            DayClicked is null ? null : () => DayClicked?.Invoke(day));
    }

    protected override string Summary()
    {
        var total = _minutes.Where(m => m.Key.Year == _year).Sum(m => m.Value);
        var days = _minutes.Count(m => m.Key.Year == _year && m.Value > 0);
        return $"{(total > 0 ? TimeService.Hours(total) : "Nothing")} logged in {_year}, on {Glance.Count(days, "day", "days")}";
    }
}
