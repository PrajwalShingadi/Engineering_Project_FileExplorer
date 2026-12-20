using System.Globalization;
using System.Windows.Documents;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Shapes;

namespace ProjectFileTracker.Desktop;

/// <summary>
/// The time log as a timesheet: a week by task and day, a month as a calendar, or a year as a grid of days with the
/// utilization of each month. Below are the entries of the period, or of the day clicked. It shows the selected project,
/// or everything when "All projects" is chosen.
/// </summary>
public sealed class TimesheetView : DockPanel, IProjectView, IAllProjects
{
    private enum Range { Week, Month, Year }

    private const string Back = "\uE76B", Forward = "\uE76C", Bin = "\uE74D", ExportSign = "\uEDE1", Down = "\uE70D";
    private const int MostEntries = 300;
    private static readonly CultureInfo Words = CultureInfo.InvariantCulture;

    private readonly Session _session;
    private readonly Dictionary<Range, RadioButton> _ranges = new();
    private readonly TextBlock _label = new() { FontSize = 19, FontFamily = Ui.Font("DisplayFont"), FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
    private readonly TextBlock _total = new() { FontSize = 38, FontFamily = Ui.Font("FigureFont"), FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Bottom };
    private readonly TextBlock _share = Ui.Muted("", 12);
    private readonly Button _hours;
    private readonly ContentControl _bar = new();
    private readonly ContentControl _main = new();
    private readonly TextBlock _entriesHeading = Glance.Heading("");
    private readonly Button _wholePeriod;
    private readonly StackPanel _entries = new();
    private readonly Button _export;
    private Range _range = Range.Week;
    private DateOnly _anchor = Today;
    private DateOnly? _day;
    private Project? _project;
    private bool _everything;
    private bool _syncing;
    private List<TimeEntry> _list = new();
    private Dictionary<long, string> _names = new();

    public TimesheetView(Session session)
    {
        _session = session;
        Margin = new Thickness(14);

        // The period: week, month or year, back and forward, and what it is.
        var segments = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var r in Enum.GetValues<Range>())
        {
            var button = new RadioButton { Content = r.ToString(), Style = Ui.Look("Segment"), GroupName = "TimesheetRange", IsChecked = r == _range, FontSize = 12, MinWidth = 54 };
            var range = r;
            button.Checked += (_, _) => { if (!_syncing) Ui.Try(() => ShowRange(range)); };
            _ranges[r] = button;
            segments.Children.Add(button);
        }
        var switcher = Ui.Track(segments);
        switcher.Margin = new Thickness(0, 0, 10, 0);
        switcher.VerticalAlignment = VerticalAlignment.Center;
        var back = Ui.IconButton(Back, "Back", () => Move(-1));
        var forward = Ui.IconButton(Forward, "Forward", () => Move(1));
        var today = Ui.Button("Today", () => { _anchor = Today; _day = null; Show(); }, "Quiet");
        today.Margin = new Thickness(2, 0, 2, 0);
        today.VerticalAlignment = VerticalAlignment.Center;
        var log = Ui.Button("Log time…", Log, "Primary");
        log.ToolTip = "Time spent on a task, or on something else such as a meeting";
        log.Margin = new Thickness(8, 0, 0, 0);
        _export = Ui.Button("", ExportMenu, "Quiet");
        _export.Content = Glyphs(ExportSign, "Export", Down);
        _export.Foreground = Ui.Colour("Ink");
        _export.ToolTip = "Save the timesheet as an Excel workbook, or copy its rows";
        _export.Margin = new Thickness(8, 0, 0, 0);
        var top = new DockPanel();
        Ui.Dock(top, log, System.Windows.Controls.Dock.Right);
        Ui.Dock(top, _export, System.Windows.Controls.Dock.Right);
        var left = new StackPanel { Orientation = Orientation.Horizontal };
        left.Children.Add(switcher);
        left.Children.Add(back);
        left.Children.Add(today);
        left.Children.Add(forward);
        left.Children.Add(_label);
        top.Children.Add(left);

        // How much was logged, and how much of the working time that is.
        _share.Margin = new Thickness(12, 0, 0, 4);
        _share.VerticalAlignment = VerticalAlignment.Bottom;
        _share.TextTrimming = TextTrimming.CharacterEllipsis;
        _hours = Ui.Button("", () => TimeActions.WorkingWeek(_session), "Quiet");
        _hours.ToolTip = "The hours of your working week, Monday to Friday";
        _hours.Margin = new Thickness(6, 0, 0, 0);
        _hours.VerticalAlignment = VerticalAlignment.Bottom;
        var numbers = new DockPanel { Margin = new Thickness(0, 10, 0, 4) };
        Ui.Dock(numbers, _total, System.Windows.Controls.Dock.Left);
        Ui.Dock(numbers, _hours, System.Windows.Controls.Dock.Right);
        numbers.Children.Add(_share);

        var head = new DockPanel();
        Ui.Dock(head, top, System.Windows.Controls.Dock.Top);
        Ui.Dock(head, numbers, System.Windows.Controls.Dock.Top);
        head.Children.Add(_bar);
        var headCard = Ui.Card(head, 14);
        headCard.Margin = new Thickness(0, 0, 0, 12);
        Ui.Dock(this, headCard, System.Windows.Controls.Dock.Top);

        var mainCard = Ui.Card(_main, 14);
        mainCard.Margin = new Thickness(0, 0, 0, 12);
        Ui.Dock(this, mainCard, System.Windows.Controls.Dock.Top);

        _wholePeriod = Ui.Button("", () => { _day = null; Show(); }, "Quiet");
        _wholePeriod.Margin = new Thickness(0);
        _entriesHeading.VerticalAlignment = VerticalAlignment.Center;
        _entriesHeading.Margin = new Thickness(0);
        var entriesTop = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        Ui.Dock(entriesTop, _wholePeriod, System.Windows.Controls.Dock.Right);
        entriesTop.Children.Add(_entriesHeading);
        var entriesPart = new DockPanel();
        Ui.Dock(entriesPart, entriesTop, System.Windows.Controls.Dock.Top);
        entriesPart.Children.Add(new ScrollViewer { Content = _entries, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false });
        Children.Add(Ui.Card(entriesPart, 14));
    }

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Today);

    private double HoursPerDay => _session.Tracker.HoursPerWeek / 5;

    public void Reload(Project project)
    {
        if (_everything || _project?.Id != project.Id) _day = null;
        _project = project;
        _everything = false;
        Show();
    }

    public void ReloadAll()
    {
        if (!_everything) _day = null;
        _project = null;
        _everything = true;
        Show();
    }

    private (DateOnly From, DateOnly To) Period()
    {
        switch (_range)
        {
            case Range.Week:
                var monday = TimeService.Monday(_anchor);
                return (monday, monday.AddDays(6));
            case Range.Month:
                var first = new DateOnly(_anchor.Year, _anchor.Month, 1);
                return (first, first.AddMonths(1).AddDays(-1));
            default:
                return (new DateOnly(_anchor.Year, 1, 1), new DateOnly(_anchor.Year, 12, 31));
        }
    }

    private void ShowRange(Range range)
    {
        _range = range;
        if (_day is { } d) _anchor = d;
        Show();
    }

    private void Move(int step)
    {
        _anchor = _range switch
        {
            Range.Week => _anchor.AddDays(7 * step),
            Range.Month => _anchor.AddMonths(step),
            _ => _anchor.AddYears(step),
        };
        _day = null;
        Show();
    }

    /// <summary>A day clicked in the week or the month: its entries are shown below. Clicking it again shows the whole period.</summary>
    private void Choose(DateOnly day)
    {
        _day = _day == day ? null : day;
        Show();
    }

    /// <summary>A day or a month clicked in the year: that month opens, with the day chosen.</summary>
    private void OpenMonth(DateOnly day, bool chooseDay)
    {
        _range = Range.Month;
        _anchor = day;
        _day = chooseDay ? day : null;
        Show();
    }

    private void Show()
    {
        var t = _session.Tracker;
        var now = DateTime.UtcNow;
        var (from, to) = Period();
        if (_day is { } d && (d < from || d > to)) _day = null;
        _syncing = true;
        _ranges[_range].IsChecked = true;
        _syncing = false;

        _names = t.Projects.List().ToDictionary(p => p.Id, p => p.Name);
        _list = t.Time.Entries(_project?.Id, from, to, _everything);
        _label.Text = _range switch
        {
            Range.Week => $"Week {ISOWeek.GetWeekOfYear(from.ToDateTime(TimeOnly.MinValue))}  ·  " +
                          (from.Month == to.Month ? $"{from.Day}–{to.ToString("d MMM yyyy", Words)}" : $"{from.ToString("d MMM", Words)} – {to.ToString("d MMM yyyy", Words)}"),
            Range.Month => from.ToString("MMMM yyyy", Words),
            _ => from.Year.ToString(Words),
        };
        var minutes = _list.Sum(e => e.MinutesAt(now));
        var capacity = TimeService.Capacity(from, to, t.HoursPerWeek);
        var share = capacity > 0 ? 100 * minutes / 60.0 / capacity : 0;
        _total.Text = minutes == 0 ? "0 h" : TimeService.Hours(minutes);
        _share.Text = $"{share:0}% of {capacity:0.#} h working time  ·  {Glance.Count(TimeService.WorkingDays(from, to), "working day", "working days")}" +
                      $"  ·  {Glance.Count(_list.Count, "entry", "entries")}";
        _bar.Content = Glance.Bar(share, Ui.Colour("Meter"), 6);
        _hours.Content = $"{t.HoursPerWeek:0.##} h a week…";

        _main.Content = _range switch
        {
            Range.Week => WeekSheet(from, now),
            Range.Month => Calendar(from, to, now),
            _ => YearGrid(from.Year, now),
        };
        ShowEntries(now);
    }

    // ---- the week ----

    /// <summary>One row per task, one column per day, with the totals of each day and of the week.</summary>
    private UIElement WeekSheet(DateOnly monday, DateTime now)
    {
        var rows = TimeService.Sheet(_list, monday, 7, now);
        // The days share the width equally, up to a point; the task names take the rest.
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3, GridUnitType.Star), MinWidth = 150 });
        for (var i = 0; i < 7; i++) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 52, MaxWidth = 92 });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(72) });

        int NewRow()
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            return grid.RowDefinitions.Count - 1;
        }

        var head = NewRow();
        Put(grid, Small(_everything ? "Project  ·  task" : "Task", "Muted"), head, 0);
        for (var i = 0; i < 7; i++)
        {
            var day = monday.AddDays(i);
            var text = new TextBlock
            {
                Text = day.ToString("ddd", Words) + "\n" + day.ToString("d MMM", Words), FontSize = 11.5, TextAlignment = TextAlignment.Center,
                Foreground = Ui.Colour(day == Today ? "Accent" : "Muted"), FontWeight = day == Today ? FontWeights.SemiBold : FontWeights.Normal
            };
            Put(grid, Clickable(text, () => Choose(day), "Show the entries of this day"), head, i + 1);
        }
        Put(grid, Small("Total", "Muted", TextAlignment.Right), head, 8);

        var dayTotals = new int[7];
        foreach (var row in rows)
        {
            var r = NewRow();
            var where = _everything ? Where(row.ProjectId) + "  ·  " : "";
            var title = new TextBlock
            {
                Text = where + row.Title, FontSize = 12.5, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = where + row.Title,
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 5, 8, 5)
            };
            if (row.TaskId is null) title.Foreground = Ui.Colour("Muted");
            if (row.TaskId is { } taskId && _session.Tracker.Tasks.Exists(taskId))
                Put(grid, Clickable(title, () => _session.Go(row.ProjectId, TargetType.Task, taskId), "Open the task"), r, 0);
            else Put(grid, title, r, 0);
            for (var i = 0; i < 7; i++)
            {
                dayTotals[i] += row.Minutes[i];
                var day = monday.AddDays(i);
                var cell = Small(row.Minutes[i] > 0 ? TimeService.Decimal(row.Minutes[i]) : "·", row.Minutes[i] > 0 ? "Ink" : "Faint", TextAlignment.Center);
                // A day with time on it is tinted by how full it was, as in the month.
                FrameworkElement shown = cell;
                if (row.Minutes[i] > 0)
                {
                    cell.Margin = new Thickness(0, 3, 0, 3);
                    shown = new Border { Child = cell, Background = Heat(row.Minutes[i], false), CornerRadius = new CornerRadius(6), Margin = new Thickness(5, 2, 5, 2) };
                }
                Put(grid, Clickable(shown, () => Choose(day), null), r, i + 1);
            }
            var total = Small(TimeService.Decimal(row.Total), "Ink", TextAlignment.Right);
            total.FontWeight = FontWeights.SemiBold;
            Put(grid, total, r, 8);
        }
        if (rows.Count == 0)
        {
            var r = NewRow();
            var none = Ui.Muted("No time logged this week. Start the timer on a task, or log time by hand.", 12);
            none.Margin = new Thickness(0, 10, 0, 10);
            Grid.SetColumnSpan(none, 9);
            Put(grid, none, r, 0);
        }

        // The totals of each day, and the working time of each day to compare.
        var sum = NewRow();
        var line = new Border { Height = 1, Background = Ui.Colour("Line"), VerticalAlignment = VerticalAlignment.Top };
        Grid.SetColumnSpan(line, 9);
        Put(grid, line, sum, 0);
        Put(grid, Small("Total", "Ink", bold: true), sum, 0);
        for (var i = 0; i < 7; i++)
        {
            var cell = Small(dayTotals[i] > 0 ? TimeService.Decimal(dayTotals[i]) : "·", dayTotals[i] > 0 ? "Ink" : "Faint", TextAlignment.Center, true);
            Put(grid, cell, sum, i + 1);
        }
        Put(grid, Small(TimeService.Decimal(dayTotals.Sum()), "Ink", TextAlignment.Right, true), sum, 8);
        var target = NewRow();
        Put(grid, Small("Working time", "Muted"), target, 0);
        for (var i = 0; i < 7; i++)
        {
            var weekend = monday.AddDays(i).DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;
            Put(grid, Small(weekend ? "·" : HoursPerDay.ToString("0.#", Words), "Faint", TextAlignment.Center), target, i + 1);
        }
        Put(grid, Small(TimeService.Capacity(monday, monday.AddDays(6), _session.Tracker.HoursPerWeek).ToString("0.#", Words), "Faint", TextAlignment.Right), target, 8);

        // The chosen day and today stand out as columns.
        for (var i = 0; i < 7; i++)
        {
            var day = monday.AddDays(i);
            if (day != _day && day != Today) continue;
            var band = new Border
            {
                Background = Ui.Colour(day == _day ? "Chosen" : "LineSoft"), CornerRadius = new CornerRadius(6), Margin = new Thickness(2, 0, 2, 0)
            };
            Grid.SetRowSpan(band, grid.RowDefinitions.Count);
            Panel.SetZIndex(band, -1);
            Put(grid, band, 0, i + 1);
        }
        return new ScrollViewer { Content = grid, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = 300, Focusable = false };
    }

    // ---- the month ----

    /// <summary>A calendar of the month: each day with the time logged, coloured by how full the day was.</summary>
    private UIElement Calendar(DateOnly first, DateOnly last, DateTime now)
    {
        var daily = TimeService.Daily(_list, now);
        var panel = new StackPanel();
        var names = new UniformGrid { Columns = 7, Margin = new Thickness(0, 0, 0, 2) };
        for (var i = 0; i < 7; i++) names.Children.Add(Small(new DateOnly(2024, 1, 1).AddDays(i).ToString("ddd", Words), "Muted", TextAlignment.Center));
        panel.Children.Add(names);

        var days = new UniformGrid { Columns = 7 };
        var lead = ((int)first.DayOfWeek + 6) % 7;
        for (var i = 0; i < lead; i++) days.Children.Add(new Border());
        for (var day = first; day <= last; day = day.AddDays(1))
        {
            var minutes = daily.GetValueOrDefault(day);
            var weekend = day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;
            var number = new TextBlock
            {
                Text = day.Day.ToString(Words), FontSize = 12, Foreground = Ui.Colour(day == Today ? "Accent" : weekend ? "Faint" : "Muted"),
                FontWeight = day == Today ? FontWeights.Bold : FontWeights.Normal
            };
            var hours = new TextBlock
            {
                Text = minutes > 0 ? TimeService.Decimal(minutes) + " h" : "", FontSize = 12.5, FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom
            };
            var inside = new DockPanel();
            Ui.Dock(inside, number, System.Windows.Controls.Dock.Top);
            inside.Children.Add(hours);
            var chosen = day == _day;
            var cell = new Border
            {
                Child = inside, Height = 46, Margin = new Thickness(2), Padding = new Thickness(7, 4, 7, 4), CornerRadius = new CornerRadius(6),
                Background = minutes > 0 ? Heat(minutes, false) : Ui.Colour(weekend ? "Canvas" : "LineSoft"),
                BorderBrush = chosen ? Ui.Colour("Accent") : Brushes.Transparent, BorderThickness = new Thickness(1.5),
                Cursor = Cursors.Hand, ToolTip = $"{day.ToString("dddd d MMMM", Words)}: {(minutes > 0 ? TimeService.Hours(minutes) : "nothing logged")}"
            };
            var d = day;
            cell.MouseLeftButtonUp += (_, _) => Ui.Try(() => Choose(d));
            days.Children.Add(cell);
        }
        while (days.Children.Count % 7 != 0) days.Children.Add(new Border());
        panel.Children.Add(days);
        panel.Children.Add(Legend("Click a day to see its entries."));
        return panel;
    }

    // ---- the year ----

    /// <summary>Every day of the year as a small square, then the utilization of each month.</summary>
    private UIElement YearGrid(int year, DateTime now)
    {
        var daily = TimeService.Daily(_list, now);
        var panel = new StackPanel();

        var jan = new DateOnly(year, 1, 1);
        var dec = new DateOnly(year, 12, 31);
        var start = TimeService.Monday(jan);
        var weeks = (TimeService.Monday(dec).DayNumber - start.DayNumber) / 7 + 1;
        // The squares grow with the room there is, so that the year fills the card, from 12 to 22 points.
        const double box = 12;
        var grid = new Grid { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 4) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) });
        for (var w = 0; w < weeks; w++) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(box) });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(16) });
        for (var r = 0; r < 7; r++) grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(box) });
        var squares = new List<Rectangle>();
        panel.SizeChanged += (_, e) =>
        {
            if (!e.WidthChanged) return;
            var size = Math.Clamp(Math.Floor((e.NewSize.Width - 30) / weeks), box, 22);
            for (var w = 1; w <= weeks; w++) grid.ColumnDefinitions[w].Width = new GridLength(size);
            for (var r = 1; r <= 7; r++) grid.RowDefinitions[r].Height = new GridLength(size);
            foreach (var s in squares) s.Width = s.Height = size - 2;
        };
        foreach (var (row, name) in new[] { (0, "Mon"), (2, "Wed"), (4, "Fri") })
            Put(grid, new TextBlock { Text = name, FontSize = 9.5, Foreground = Ui.Colour("Faint"), VerticalAlignment = VerticalAlignment.Center }, row + 1, 0);
        for (var m = 1; m <= 12; m++)
        {
            var first = new DateOnly(year, m, 1);
            var label = new TextBlock { Text = first.ToString("MMM", Words), FontSize = 10, Foreground = Ui.Colour("Muted") };
            Grid.SetColumnSpan(label, 4);
            Put(grid, label, 0, (first.DayNumber - start.DayNumber) / 7 + 1);
        }
        for (var day = jan; day <= dec; day = day.AddDays(1))
        {
            var minutes = daily.GetValueOrDefault(day);
            var square = new Rectangle
            {
                Width = box - 2, Height = box - 2, RadiusX = 2, RadiusY = 2, Cursor = Cursors.Hand,
                Fill = minutes > 0 ? Heat(minutes, true) : Ui.Colour("LineSoft"),
                Stroke = day == Today ? Ui.Colour("Ink") : null, StrokeThickness = 1,
                ToolTip = $"{day.ToString("ddd d MMM yyyy", Words)}: {(minutes > 0 ? TimeService.Hours(minutes) : "nothing logged")}"
            };
            var d = day;
            squares.Add(square);
            square.MouseLeftButtonUp += (_, _) => Ui.Try(() => OpenMonth(d, true));
            Put(grid, square, ((int)day.DayOfWeek + 6) % 7 + 1, (day.DayNumber - start.DayNumber) / 7 + 1);
        }
        panel.Children.Add(grid);
        panel.Children.Add(Legend("Click a day or a month to open it."));

        // Month by month: the working time, the time logged, and the share of it, also for the year so far.
        var months = TimeService.Year(year, _list, _session.Tracker.HoursPerWeek, now);
        var table = new Grid { Margin = new Thickness(0, 12, 0, 0) };
        table.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) });
        for (var m = 0; m < 12; m++) table.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 46 });
        var labels = new[] { "", "Working days", "Working time", "Logged", "Utilization", "Year so far" };
        for (var r = 0; r < labels.Length; r++)
        {
            table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Put(table, Small(labels[r], r >= 4 ? "Ink" : "Muted", bold: r >= 4), r, 0);
        }
        var thisMonth = new DateOnly(Today.Year, Today.Month, 1);
        foreach (var month in months)
        {
            var first = new DateOnly(year, month.Month, 1);
            var c = month.Month;
            var future = first > thisMonth;
            var name = Small(first.ToString("MMM", Words), first == thisMonth ? "Accent" : "Muted", TextAlignment.Right, first == thisMonth);
            Put(table, Clickable(name, () => OpenMonth(first, false), "Open this month"), 0, c);
            Put(table, Small(month.WorkingDays.ToString(Words), "Muted", TextAlignment.Right), 1, c);
            Put(table, Small(month.TargetHours.ToString("0", Words), "Muted", TextAlignment.Right), 2, c);
            Put(table, Small(future && month.Minutes == 0 ? "" : TimeService.Decimal(month.Minutes), "Ink", TextAlignment.Right), 3, c);
            Put(table, Small(future && month.Minutes == 0 ? "" : $"{month.Percent:0}%", "Ink", TextAlignment.Right, true), 4, c);
            Put(table, Small(future ? "" : $"{month.YearPercent:0}%", "Muted", TextAlignment.Right), 5, c);
            if (first != thisMonth) continue;
            var band = new Border { Background = Ui.Colour("Chosen"), CornerRadius = new CornerRadius(6) };
            Grid.SetRowSpan(band, labels.Length);
            Panel.SetZIndex(band, -1);
            Put(table, band, 0, c);
        }
        panel.Children.Add(table);
        panel.Children.Add(new TextBlock
        {
            Text = $"Working time is Monday to Friday, {HoursPerDay.ToString("0.#", Words)} h a day. Holidays and leave are not taken off.",
            FontSize = 11, Foreground = Ui.Colour("Faint"), Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap
        });
        return panel;
    }

    // ---- the entries ----

    private void ShowEntries(DateTime now)
    {
        var shown = Shown();
        var minutes = shown.Sum(e => e.MinutesAt(now));
        var period = _range.ToString().ToLowerInvariant();
        _entriesHeading.Text = (_day is { } day ? $"Entries on {day.ToString("dddd d MMMM", Words)}" : $"Entries of the {period}")
                               + (minutes > 0 ? $"  ·  {TimeService.Hours(minutes)}" : "");
        _wholePeriod.Content = $"Show the whole {period}";
        _wholePeriod.Visibility = _day is null ? Visibility.Collapsed : Visibility.Visible;

        _entries.Children.Clear();
        if (shown.Count == 0)
        {
            _entries.Children.Add(Ui.Muted(_day is null ? $"No time logged in this {period}." : "No time logged on this day. Log time to add some.", 12));
            return;
        }
        foreach (var e in shown.Take(MostEntries)) _entries.Children.Add(EntryRow(e, now));
        if (shown.Count > MostEntries)
            _entries.Children.Add(Ui.Muted($"The first {MostEntries} of {shown.Count} entries are shown. Click a day or a month to see the others.", 12));
    }

    /// <summary>The entries of the day clicked, or of the whole period: oldest first, as in a timesheet.</summary>
    private List<TimeEntry> Shown() =>
        (_day is { } day ? _list.Where(e => e.WorkDate == day) : _list)
        .OrderBy(e => e.WorkDate).ThenBy(e => e.StartUtc ?? DateTime.MaxValue).ThenBy(e => e.Id).ToList();

    private UIElement EntryRow(TimeEntry e, DateTime now)
    {
        var row = new Grid { Margin = new Thickness(0, 1, 0, 1), Background = Brushes.Transparent };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(88) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(92) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        Put(row, Small(e.WorkDate.ToString("ddd d MMM", Words), "Muted"), 0, 0);
        var span = e.StartUtc is { } s
            ? $"{s.ToLocalTime().ToString("HH:mm", Words)} – {(e.EndUtc is { } end ? end.ToLocalTime().ToString("HH:mm", Words) : "now")}"
            : "";
        Put(row, Small(span, "Muted"), 0, 1);

        var where = _everything ? Where(e.ProjectId) + "  ·  " : "";
        var title = new TextBlock { FontSize = 12.5, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 4, 8, 4) };
        title.Inlines.Add(new Run(where) { Foreground = Ui.Colour("Muted") });
        title.Inlines.Add(new Run(e.TaskTitle) { Foreground = Ui.Colour(e.TaskId is null ? "Muted" : "Ink") });
        if (e.Note.Length > 0) title.Inlines.Add(new Run("  ·  " + e.Note) { Foreground = Ui.Colour("Faint") });
        title.ToolTip = where + e.TaskTitle + (e.Note.Length > 0 ? "\n" + e.Note : "");
        if (e.TaskId is { } taskId && _session.Tracker.Tasks.Exists(taskId))
            Put(row, Clickable(title, () => _session.Go(e.ProjectId, TargetType.Task, taskId), null), 0, 2);
        else Put(row, title, 0, 2);

        var hours = Small(TimeService.Hours(e.MinutesAt(now)) + (e.Running ? ", running" : ""), "Ink", TextAlignment.Right, true);
        hours.Margin = new Thickness(0, 0, 8, 0);
        Put(row, hours, 0, 3);
        Put(row, Ui.IconButton(Bin, e.Running ? "Discard the running timer" : "Delete this entry",
            () => { if (e.Running) TimeActions.Discard(_session); else TimeActions.DeleteEntry(_session, e); }), 0, 4);
        row.MouseEnter += (_, _) => row.Background = Ui.Colour("Hover");
        row.MouseLeave += (_, _) => row.Background = Brushes.Transparent;
        return row;
    }

    // ---- buttons ----

    private void Log()
    {
        var (from, to) = Period();
        var day = _day ?? (Today >= from && Today <= to ? Today : from);
        TimeActions.Log(_session, null, _project?.Id, _project?.Name, day, _everything);
    }

    private void Copy() =>
        TimeActions.Copy(_session, Shown(), _day is { } day ? day.ToString("dddd d MMMM", Words) : _label.Text.Replace("  ·  ", ", "));

    /// <summary>The name of the period shown, short: "Week 51", "December 2026" or "2026".</summary>
    private string PeriodName()
    {
        var (from, _) = Period();
        return _range switch
        {
            Range.Week => $"Week {ISOWeek.GetWeekOfYear(from.ToDateTime(TimeOnly.MinValue))}",
            Range.Month => from.ToString("MMMM yyyy", Words),
            _ => from.Year.ToString(Words),
        };
    }

    private void ExportMenu()
    {
        var (from, to) = Period();
        var menu = Ui.Menu();
        Ui.Entry(menu, $"{PeriodName()} to Excel…", () => Export(from, to));
        if (_day is { } day) Ui.Entry(menu, $"{day.ToString("ddd d MMM", Words)} to Excel…", () => Export(day, day));
        Ui.Entry(menu, "All time logged to Excel…", ExportAll);
        Ui.Entry(menu, "Choose dates…", () => TimeActions.ExportDates(_session, _project?.Id, _project?.Name, _everything, from, to));
        Ui.Line(menu);
        Ui.Entry(menu, "Copy rows of the entries below", Copy);
        menu.PlacementTarget = _export;
        menu.Placement = PlacementMode.Bottom;
        _export.ContextMenu = menu;
        menu.IsOpen = true;
    }

    private void Export(DateOnly from, DateOnly to) => TimeActions.Export(_session, _project?.Id, _project?.Name, _everything, from, to);

    private void ExportAll()
    {
        var all = _session.Tracker.Time.Entries(_project?.Id, DateOnly.MinValue, DateOnly.MaxValue, _everything);
        if (all.Count == 0) { Ui.Info("No time is logged yet."); return; }
        var last = all.Max(e => e.WorkDate);
        Export(all.Min(e => e.WorkDate), last > Today ? last : Today);
    }

    private static StackPanel Glyphs(string sign, string text, string after)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        panel.Children.Add(new TextBlock { Text = sign, FontFamily = Ui.Font("IconFont"), FontSize = 14, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 7, 0) });
        panel.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
        panel.Children.Add(new TextBlock { Text = after, FontFamily = Ui.Font("IconFont"), FontSize = 9, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(7, 1, 0, 0) });
        return panel;
    }

    // ---- small parts ----

    private string Where(long? projectId) => projectId is { } p ? _names.GetValueOrDefault(p, "Removed project") : "General";

    /// <summary>The colour of a day by how full it was: a quarter, half, most or all of a working day.</summary>
    private Brush Heat(int minutes, bool strong)
    {
        var share = minutes / 60.0 / Math.Max(HoursPerDay, 0.1);
        var level = share < 0.25 ? 0 : share < 0.5 ? 1 : share < 0.9 ? 2 : 3;
        var opacity = strong ? new[] { 0.25, 0.45, 0.7, 1.0 }[level] : new[] { 0.1, 0.18, 0.28, 0.4 }[level];
        var brush = new SolidColorBrush(((SolidColorBrush)Ui.Colour("Accent")).Color) { Opacity = opacity };
        brush.Freeze();
        return brush;
    }

    private UIElement Legend(string hint)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
        row.Children.Add(new TextBlock { Text = "Less", FontSize = 11, Foreground = Ui.Colour("Faint"), Margin = new Thickness(0, 0, 4, 0) });
        var day = HoursPerDay * 60;
        foreach (var minutes in new[] { 0, (int)(day * 0.1) + 1, (int)(day * 0.3) + 1, (int)(day * 0.6) + 1, (int)day + 1 })
            row.Children.Add(new Rectangle
            {
                Width = 10, Height = 10, RadiusX = 2, RadiusY = 2, Margin = new Thickness(1, 0, 1, 0), VerticalAlignment = VerticalAlignment.Center,
                Fill = minutes > 0 ? Heat(minutes, true) : Ui.Colour("LineSoft")
            });
        row.Children.Add(new TextBlock { Text = "More", FontSize = 11, Foreground = Ui.Colour("Faint"), Margin = new Thickness(4, 0, 16, 0) });
        row.Children.Add(new TextBlock { Text = hint, FontSize = 11, Foreground = Ui.Colour("Faint") });
        return row;
    }

    private static TextBlock Small(string text, string colour, TextAlignment align = TextAlignment.Left, bool bold = false) => new()
    {
        Text = text, FontSize = 12, Foreground = Ui.Colour(colour), TextAlignment = align, VerticalAlignment = VerticalAlignment.Center,
        Margin = new Thickness(0, 4, 0, 4), FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, TextTrimming = TextTrimming.CharacterEllipsis
    };

    private static Border Clickable(FrameworkElement content, Action click, string? hint)
    {
        var holder = new Border { Child = content, Background = Brushes.Transparent, Cursor = Cursors.Hand, CornerRadius = new CornerRadius(5), ToolTip = hint };
        holder.MouseEnter += (_, _) => holder.Background = Ui.Colour("Hover");
        holder.MouseLeave += (_, _) => holder.Background = Brushes.Transparent;
        holder.MouseLeftButtonUp += (_, _) => Ui.Try(click);
        return holder;
    }

    private static T Put<T>(Grid grid, T element, int row, int column) where T : UIElement
    {
        Grid.SetRow(element, row);
        Grid.SetColumn(element, column);
        grid.Children.Add(element);
        return element;
    }
}
