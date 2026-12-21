using System.Globalization;
using System.Windows.Documents;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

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
    private const int MostEntries = 300, ChartDays = 28, StackWeeks = 8;
    private static readonly CultureInfo Words = CultureInfo.InvariantCulture;

    private readonly Session _session;
    private readonly Dictionary<Range, RadioButton> _ranges = new();
    private readonly TextBlock _label = PanelParts.Label("", 15, "Ink", 600);
    private readonly TextBlock _total = new() { VerticalAlignment = VerticalAlignment.Bottom, FontFamily = Ui.Font("UiFont") };
    private readonly Button _hours;
    private readonly ContentControl _bar = new() { Margin = new Thickness(0, 10, 0, 16) };
    private readonly ContentControl _main = new();
    private readonly TextBlock _entriesHeading = PanelParts.Title("");
    private readonly TextBlock _entriesTotal = PanelParts.Mono("", 12, "Faint");
    private readonly Button _wholePeriod;
    private readonly StackPanel _entries = new();
    private readonly Button _export;

    // The charts above the sheet: hours per day of the last four weeks, and with All projects the hours per week by project.
    private readonly DayBars _days = new() { Caption = "Hours per day, last 4 weeks", ChartHeight = 170 };
    private readonly TextBlock _daysFigure = new() { FontFamily = Ui.Font("UiFont"), Margin = new Thickness(0, 8, 0, 6) };
    private readonly TextBlock _daysNote = PanelParts.Mono("", 11.5, "Faint");
    private readonly WeekStacks _stacks = new() { Caption = "Hours per week by project", ChartHeight = 196 };
    private readonly StackPanel _legend = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly FrameworkElement _workload;
    private readonly ColumnDefinition _workloadColumn = new() { Width = new GridLength(0) };
    private readonly ColumnDefinition _gutter = new() { Width = new GridLength(0) };

    private Range _range = Range.Week;
    private DateOnly _anchor = Today;
    private DateOnly? _day;
    private Project? _project;
    private bool _everything;
    private bool _syncing;
    private List<TimeEntry> _list = new();
    private Dictionary<long, string> _names = new();
    private Dictionary<long, (string Name, string Code, string Hue)> _projects = new();

    public TimesheetView(Session session)
    {
        _session = session;
        var page = new StackPanel { Margin = new Thickness(14) };

        // ---- time spent, and the workload with All projects ----
        var log = Ui.Button("Log time…", Log, "Primary");
        log.ToolTip = "Time spent on a task, or on something else such as a meeting";
        log.Margin = new Thickness(0);
        var daysBody = new StackPanel();
        daysBody.Children.Add(PanelParts.Head(PanelParts.Title("Time spent"), right: new UIElement[] { log }));
        var figure = new DockPanel();
        _daysNote.VerticalAlignment = VerticalAlignment.Bottom;
        _daysNote.Margin = new Thickness(12, 0, 0, 10);
        DockPanel.SetDock(_daysNote, System.Windows.Controls.Dock.Right);
        figure.Children.Add(_daysNote);
        figure.Children.Add(_daysFigure);
        daysBody.Children.Add(figure);
        _days.Margin = new Thickness(-8, 4, 0, 0);
        _days.DayClicked += d => Ui.Try(() => FromChart(DateOnly.FromDateTime(d)));
        daysBody.Children.Add(_days);
        var timeCard = Ui.Card(daysBody, 22);

        var stackBody = new StackPanel();
        stackBody.Children.Add(PanelParts.Head(PanelParts.Title("Workload"), new UIElement[] { _legend },
            new UIElement[] { PanelParts.Label($"Last {StackWeeks} weeks", 12, "Faint") }));
        _stacks.Margin = new Thickness(-8, 18, 0, 0);
        _stacks.WeekClicked += d => Ui.Try(() => OpenWeek(DateOnly.FromDateTime(d)));
        stackBody.Children.Add(_stacks);
        _workload = (FrameworkElement)Ui.Card(stackBody, 22);

        var charts = new Grid { Margin = new Thickness(0, 0, 0, 14) };
        charts.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3, GridUnitType.Star) });
        charts.ColumnDefinitions.Add(_gutter);
        charts.ColumnDefinitions.Add(_workloadColumn);
        Grid.SetColumn(timeCard, 0);
        Grid.SetColumn(_workload, 2);
        charts.Children.Add(timeCard);
        charts.Children.Add(_workload);
        page.Children.Add(charts);

        // ---- the sheet: week, month or year; back and forward; what it is ----
        var segments = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var r in Enum.GetValues<Range>())
        {
            var button = new RadioButton { Content = r.ToString(), Style = Ui.Look("Segment"), GroupName = "TimesheetRange", IsChecked = r == _range, FontSize = 12.5, MinWidth = 56 };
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
        back.Margin = forward.Margin = new Thickness(0);
        var today = Ui.Button("Today", () => { _anchor = Today; _day = null; Show(); }, "Quiet");
        today.Margin = new Thickness(2, 0, 2, 0);
        today.VerticalAlignment = VerticalAlignment.Center;
        _export = Ui.Button("", ExportMenu);
        _export.Content = Glyphs(ExportSign, "Export", Down);
        _export.ToolTip = "Save the timesheet as an Excel workbook, or copy its rows";
        _export.Margin = new Thickness(8, 0, 0, 0);
        _label.Margin = new Thickness(12, 0, 0, 0);
        var head = new DockPanel();
        Ui.Dock(head, _export, System.Windows.Controls.Dock.Right);
        var left = new StackPanel { Orientation = Orientation.Horizontal };
        left.Children.Add(switcher);
        left.Children.Add(back);
        left.Children.Add(today);
        left.Children.Add(forward);
        Ui.Dock(head, left, System.Windows.Controls.Dock.Left);
        head.Children.Add(_label);

        // How much was logged in the period, and how much of the working time that is.
        _hours = Ui.Button("", () => TimeActions.WorkingWeek(_session), "Quiet");
        _hours.ToolTip = "The hours of your working week, Monday to Friday";
        _hours.Margin = new Thickness(6, 0, 0, 0);
        _hours.VerticalAlignment = VerticalAlignment.Bottom;
        var numbers = new DockPanel { Margin = new Thickness(0, 16, 0, 0) };
        Ui.Dock(numbers, _hours, System.Windows.Controls.Dock.Right);
        _total.TextTrimming = TextTrimming.CharacterEllipsis;
        numbers.Children.Add(_total);

        var sheet = new StackPanel();
        sheet.Children.Add(head);
        sheet.Children.Add(numbers);
        sheet.Children.Add(_bar);
        sheet.Children.Add(_main);
        var sheetCard = Ui.Card(sheet, 22);
        sheetCard.Margin = new Thickness(0, 0, 0, 14);
        page.Children.Add(sheetCard);

        // ---- the entries of the period, or of the day clicked ----
        _wholePeriod = Ui.Button("", () => { _day = null; Show(); }, "Quiet");
        _wholePeriod.Margin = new Thickness(0);
        _entriesTotal.Margin = new Thickness(10, 0, 0, 0);
        var entriesTop = PanelParts.Head(_entriesHeading, new UIElement[] { _entriesTotal }, new UIElement[] { _wholePeriod });
        entriesTop.Margin = new Thickness(0, 0, 0, 8);
        var entriesPart = new StackPanel();
        entriesPart.Children.Add(entriesTop);
        entriesPart.Children.Add(_entries);
        page.Children.Add(Ui.Card(entriesPart, 22));

        Children.Add(new ScrollViewer
        {
            Content = page, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false
        });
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
        _total.Inlines.Clear();
        _total.Inlines.Add(new Run(minutes == 0 ? "0 h" : TimeService.Hours(minutes))
            { FontSize = 30, FontWeight = FontWeight.FromOpenTypeWeight(650), Foreground = Ui.Colour("Ink") });
        _total.Inlines.Add(new Run($"  {share:0}% of {capacity:0.#} h working time")
            { FontSize = 15, FontWeight = FontWeights.Medium, Foreground = Ui.Colour("Muted") });
        _total.Inlines.Add(new Run($"   {Glance.Count(TimeService.WorkingDays(from, to), "working day", "working days")}  ·  {Glance.Count(_list.Count, "entry", "entries")}")
            { FontSize = 11.5, FontFamily = Ui.Font("MonoFont"), Foreground = Ui.Colour("Faint") });
        _bar.Content = new BulletBar
        {
            Done = share, FillKey = "Meter", Behind = false, BarHeight = 6, TipTitle = "Working time",
            TipDetail = $"{share:0}% of {capacity:0.#} h logged"
        };
        _hours.Content = $"{t.HoursPerWeek:0.##} h a week…";
        _projects = PanelParts.Projects(t);
        ShowCharts(now);

        _main.Content = _range switch
        {
            Range.Week => WeekSheet(from, now),
            Range.Month => Calendar(from, to, now),
            _ => YearGrid(from.Year, now),
        };
        ShowEntries(now);
    }

    // ---- the charts ----

    /// <summary>Hours per day of the last four weeks, in the same scope as the sheet; with All projects, the workload.</summary>
    private void ShowCharts(DateTime now)
    {
        var t = _session.Tracker;
        var monday = TimeService.Monday(Today);
        var from = monday.AddDays(7 - ChartDays);
        var days = t.Charts.HoursByDay(_everything ? null : _project?.Id, from, monday.AddDays(6), _everything, now);
        _days.Today = DateTime.Today;
        _days.Days = days.Select(d => new DayHours(d.Day.ToDateTime(TimeOnly.MinValue), d.Minutes / 60.0)).ToList();
        var week = days.Where(d => d.Day >= monday).Sum(d => d.Minutes);
        var weekShare = t.HoursPerWeek > 0 ? 100 * week / 60.0 / t.HoursPerWeek : 0;
        _daysFigure.Inlines.Clear();
        _daysFigure.Inlines.Add(new Run(week == 0 ? "0 h" : TimeService.Hours(week))
            { FontSize = 30, FontWeight = FontWeight.FromOpenTypeWeight(650), Foreground = Ui.Colour("Ink") });
        _daysFigure.Inlines.Add(new Run($"  this week · {weekShare:0}% of {t.HoursPerWeek:0.#} h")
            { FontSize = 15, FontWeight = FontWeights.Medium, Foreground = Ui.Colour("Muted") });
        var four = days.Sum(d => d.Minutes);
        _daysNote.Text = $"4 weeks  {(four == 0 ? "0 h" : TimeService.Hours(four))}";

        _workload.Visibility = _everything ? Visibility.Visible : Visibility.Collapsed;
        _workloadColumn.Width = _everything ? new GridLength(2, GridUnitType.Star) : new GridLength(0);
        _gutter.Width = new GridLength(_everything ? 14 : 0);
        if (!_everything) return;
        var weeks = t.Charts.HoursByWeekAndProject(monday.AddDays(-7 * (StackWeeks - 1)), monday.AddDays(6), now);
        StackPart Part(ProjectMinutes p)
        {
            var (name, code, hue) = p.ProjectId is { } id && _projects.TryGetValue(id, out var found) ? found
                : (p.ProjectId is null ? "General" : "Removed project", "–", "Faint");
            return new StackPart($"{code} · {name}", hue, p.Minutes / 60.0, p.ProjectId ?? 0);
        }
        _stacks.WorkingHours = t.HoursPerWeek;
        _stacks.Today = DateTime.Today;
        _stacks.Weeks = weeks.Select(w => new WeekStack(w.Monday.ToDateTime(TimeOnly.MinValue), w.Projects.Select(Part).ToList())).ToList();
        _legend.Children.Clear();
        foreach (var id in weeks.SelectMany(w => w.Projects).Select(p => p.ProjectId).Distinct().Take(6))
        {
            var tag = PanelParts.TagFor(_projects, id);
            tag.Margin = new Thickness(0, 0, 12, 0);
            _legend.Children.Add(tag);
        }
    }

    /// <summary>A day clicked on the chart: it is chosen below, in the week, month or year that holds it.</summary>
    private void FromChart(DateOnly day)
    {
        _anchor = day;
        _day = day;
        Show();
    }

    /// <summary>A week clicked on the workload: it opens as a week.</summary>
    private void OpenWeek(DateOnly monday)
    {
        _range = Range.Week;
        _anchor = monday;
        _day = null;
        Show();
    }

    // ---- the week ----

    /// <summary>One row per task, one column per day, with the totals of each day and of the week.</summary>
    private UIElement WeekSheet(DateOnly monday, DateTime now)
    {
        var rows = TimeService.Sheet(_list, monday, 7, now);
        // The days share the width equally, up to a point; the task names take the rest.
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3, GridUnitType.Star), MinWidth = 150 });
        for (var i = 0; i < 7; i++) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 54, MaxWidth = 96 });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(76) });

        int NewRow(bool line = true)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto, MinHeight = 40 });
            var r = grid.RowDefinitions.Count - 1;
            if (line)
            {
                var hair = PanelParts.Hairline();
                hair.VerticalAlignment = VerticalAlignment.Top;
                Grid.SetColumnSpan(hair, 9);
                Put(grid, hair, r, 0);
            }
            return r;
        }

        var head = NewRow(false);
        Put(grid, Small(_everything ? "Project  ·  task" : "Task", "Faint"), head, 0);
        for (var i = 0; i < 7; i++)
        {
            var day = monday.AddDays(i);
            var key = day == Today ? "Now" : day == _day ? "Ink" : "Muted";
            var text = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 6) };
            var name = PanelParts.Label(day.ToString("ddd", Words), 12, key, day == Today || day == _day ? 600 : 500);
            name.HorizontalAlignment = HorizontalAlignment.Center;
            var date = PanelParts.Mono(day.ToString("d MMM", Words), 11, day == Today ? "Now" : "Faint");
            date.HorizontalAlignment = HorizontalAlignment.Center;
            text.Children.Add(name);
            text.Children.Add(date);
            Put(grid, PanelParts.Hover(text, () => Choose(day), "Show the entries of this day"), head, i + 1);
        }
        Put(grid, Small("Total", "Faint", TextAlignment.Right), head, 8);

        var dayTotals = new int[7];
        foreach (var row in rows)
        {
            var r = NewRow();
            var title = new DockPanel { Margin = new Thickness(6, 6, 8, 6), VerticalAlignment = VerticalAlignment.Center };
            if (_everything)
            {
                var tag = PanelParts.TagFor(_projects, row.ProjectId);
                tag.Margin = new Thickness(0, 0, 10, 0);
                Ui.Dock(title, tag, System.Windows.Controls.Dock.Left);
            }
            var words = PanelParts.Label(row.Title, 13, row.TaskId is null ? "Muted" : "Ink");
            words.ToolTip = (_everything ? Where(row.ProjectId) + "  ·  " : "") + row.Title;
            title.Children.Add(words);
            if (row.TaskId is { } taskId && _session.Tracker.Tasks.Exists(taskId))
                Put(grid, PanelParts.Hover(title, () => _session.Go(row.ProjectId, TargetType.Task, taskId), "Open the task"), r, 0);
            else Put(grid, title, r, 0);
            for (var i = 0; i < 7; i++)
            {
                dayTotals[i] += row.Minutes[i];
                var day = monday.AddDays(i);
                var some = row.Minutes[i] > 0;
                var cell = PanelParts.Mono(some ? TimeService.Decimal(row.Minutes[i]) : "·", 12, some ? "Ink" : "Faint", some ? 500 : 400);
                cell.HorizontalAlignment = HorizontalAlignment.Center;
                // A day with time on it is tinted by how full it was, as in the month.
                var shown = new SquircleBorder
                {
                    Child = cell, CornerRadius = new CornerRadius(9), Margin = new Thickness(5, 5, 5, 5), Padding = new Thickness(0, 5, 0, 6),
                    Background = some ? Heat(row.Minutes[i], false) : Brushes.Transparent, Cursor = System.Windows.Input.Cursors.Hand,
                    ToolTip = some ? $"{day.ToString("ddd d MMM", Words)}: {TimeService.Hours(row.Minutes[i])}" : null
                };
                shown.MouseLeftButtonUp += (_, _) => Ui.Try(() => Choose(day));
                Put(grid, shown, r, i + 1);
            }
            var total = PanelParts.Mono(TimeService.Decimal(row.Total), 12, "Ink", 600);
            total.HorizontalAlignment = HorizontalAlignment.Right;
            Put(grid, total, r, 8);
        }
        if (rows.Count == 0)
        {
            var r = NewRow();
            var none = PanelParts.Label("No time logged this week. Start the timer on a task, or log time by hand.", 12.5, "Muted");
            none.Margin = new Thickness(6, 12, 0, 12);
            Grid.SetColumnSpan(none, 9);
            Put(grid, none, r, 0);
        }

        // The totals of each day, and the working time of each day to compare.
        var sum = NewRow();
        var line = PanelParts.Hairline("Line");
        line.VerticalAlignment = VerticalAlignment.Top;
        Grid.SetColumnSpan(line, 9);
        Put(grid, line, sum, 0);
        Put(grid, Small("Total", "Ink", bold: true), sum, 0);
        for (var i = 0; i < 7; i++)
        {
            var cell = PanelParts.Mono(dayTotals[i] > 0 ? TimeService.Decimal(dayTotals[i]) : "·", 12, dayTotals[i] > 0 ? "Ink" : "Faint", 600);
            cell.HorizontalAlignment = HorizontalAlignment.Center;
            Put(grid, cell, sum, i + 1);
        }
        var week = PanelParts.Mono(TimeService.Decimal(dayTotals.Sum()), 12.5, "Ink", 600);
        week.HorizontalAlignment = HorizontalAlignment.Right;
        Put(grid, week, sum, 8);
        var target = NewRow(false);
        Put(grid, Small("Working time", "Faint"), target, 0);
        for (var i = 0; i < 7; i++)
        {
            var weekend = monday.AddDays(i).DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;
            var cell = PanelParts.Mono(weekend ? "·" : HoursPerDay.ToString("0.#", Words), 11.5, "Faint");
            cell.HorizontalAlignment = HorizontalAlignment.Center;
            Put(grid, cell, target, i + 1);
        }
        var capacity = PanelParts.Mono(TimeService.Capacity(monday, monday.AddDays(6), _session.Tracker.HoursPerWeek).ToString("0.#", Words), 11.5, "Faint");
        capacity.HorizontalAlignment = HorizontalAlignment.Right;
        Put(grid, capacity, target, 8);

        // The chosen day and today stand out as columns: today in the today tint, the chosen day in the chosen grey.
        for (var i = 0; i < 7; i++)
        {
            var day = monday.AddDays(i);
            if (day != _day && day != Today) continue;
            var band = new SquircleBorder
            {
                Background = Ui.Colour(day == _day ? "Chosen" : "NowSoft"), CornerRadius = new CornerRadius(12), Margin = new Thickness(2, 0, 2, 0)
            };
            Grid.SetRowSpan(band, grid.RowDefinitions.Count);
            Panel.SetZIndex(band, -1);
            Put(grid, band, 0, i + 1);
        }
        return grid;
    }

    // ---- the month ----

    /// <summary>A calendar of the month: each day with the time logged, tinted by how full the day was.</summary>
    private UIElement Calendar(DateOnly first, DateOnly last, DateTime now)
    {
        var daily = TimeService.Daily(_list, now);
        var panel = new StackPanel();
        var names = new UniformGrid { Columns = 7, Margin = new Thickness(0, 0, 0, 4) };
        for (var i = 0; i < 7; i++)
        {
            var name = PanelParts.Label(new DateOnly(2024, 1, 1).AddDays(i).ToString("ddd", Words), 12, i >= 5 ? "Faint" : "Muted", 500);
            name.Margin = new Thickness(12, 0, 0, 0);
            names.Children.Add(name);
        }
        panel.Children.Add(names);

        var days = new UniformGrid { Columns = 7 };
        var lead = ((int)first.DayOfWeek + 6) % 7;
        for (var i = 0; i < lead; i++) days.Children.Add(new Border());
        for (var day = first; day <= last; day = day.AddDays(1))
        {
            var minutes = daily.GetValueOrDefault(day);
            var weekend = day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;
            var isToday = day == Today;
            var number = PanelParts.Mono(day.Day.ToString(Words), 11.5, isToday ? "Now" : weekend ? "Faint" : "Muted", isToday ? 600 : 400);
            number.VerticalAlignment = VerticalAlignment.Top;
            var hours = PanelParts.Mono(minutes > 0 ? TimeService.Decimal(minutes) + " h" : "", 13, "Ink", 600);
            hours.HorizontalAlignment = HorizontalAlignment.Right;
            hours.VerticalAlignment = VerticalAlignment.Bottom;
            var inside = new DockPanel();
            Ui.Dock(inside, number, System.Windows.Controls.Dock.Top);
            inside.Children.Add(hours);
            var chosen = day == _day;
            var cell = new SquircleBorder
            {
                Child = inside, Height = 58, Margin = new Thickness(3), Padding = new Thickness(10, 7, 10, 7), CornerRadius = new CornerRadius(12),
                Background = minutes > 0 ? Heat(minutes, false) : weekend ? Brushes.Transparent : Ui.Colour("Sunk"),
                BorderBrush = Ui.Colour(chosen ? "Ink" : isToday ? "Now" : "LineSoft"),
                BorderThickness = chosen || isToday ? 1.5 : minutes > 0 ? 0 : 1,
                Cursor = System.Windows.Input.Cursors.Hand,
                ToolTip = $"{day.ToString("dddd d MMMM", Words)}: {(minutes > 0 ? TimeService.Hours(minutes) : "nothing logged")}"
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
        var squares = new YearDays
        {
            Year = year, Minutes = daily, DayMinutes = HoursPerDay * 60, Today = Today, Caption = $"Time logged each day of {year}",
            Margin = new Thickness(0, 0, 0, 6)
        };
        squares.DayClicked += d => Ui.Try(() => OpenMonth(d, true));
        squares.MonthClicked += d => Ui.Try(() => OpenMonth(d, false));
        panel.Children.Add(squares);
        panel.Children.Add(Legend("Click a day or a month to open it."));

        // Month by month: the working time, the time logged, and the share of it, also for the year so far.
        var months = TimeService.Year(year, _list, _session.Tracker.HoursPerWeek, now);
        var table = new Grid { Margin = new Thickness(0, 18, 0, 0) };
        table.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(104) });
        for (var m = 0; m < 12; m++) table.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 46 });
        var labels = new[] { "", "Working days", "Working time", "Logged", "Utilization", "Year so far" };
        for (var r = 0; r < labels.Length; r++)
        {
            table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto, MinHeight = r == 0 ? 34 : 30 });
            if (r > 0)
            {
                var hair = PanelParts.Hairline();
                hair.VerticalAlignment = VerticalAlignment.Top;
                Grid.SetColumnSpan(hair, 13);
                Put(table, hair, r, 0);
            }
            Put(table, Small(labels[r], r >= 4 ? "Ink" : "Muted", bold: r >= 4), r, 0);
        }
        var thisMonth = new DateOnly(Today.Year, Today.Month, 1);
        foreach (var month in months)
        {
            var first = new DateOnly(year, month.Month, 1);
            var c = month.Month;
            var future = first > thisMonth;
            var now1 = first == thisMonth;
            var name = PanelParts.Mono(first.ToString("MMM", Words), 11.5, now1 ? "Now" : "Muted", now1 ? 600 : 500);
            name.HorizontalAlignment = HorizontalAlignment.Right;
            name.Margin = new Thickness(0, 4, 8, 4);
            Put(table, PanelParts.Hover(name, () => OpenMonth(first, false), "Open this month"), 0, c);
            Put(table, Figure(month.WorkingDays.ToString(Words), "Muted"), 1, c);
            Put(table, Figure(month.TargetHours.ToString("0", Words), "Muted"), 2, c);
            Put(table, Figure(future && month.Minutes == 0 ? "" : TimeService.Decimal(month.Minutes), "Ink"), 3, c);
            Put(table, Figure(future && month.Minutes == 0 ? "" : $"{month.Percent:0}%", "Ink", 600), 4, c);
            Put(table, Figure(future ? "" : $"{month.YearPercent:0}%", "Muted"), 5, c);
            if (!now1) continue;
            var band = new SquircleBorder { Background = Ui.Colour("NowSoft"), CornerRadius = new CornerRadius(10) };
            Grid.SetRowSpan(band, labels.Length);
            Panel.SetZIndex(band, -1);
            Put(table, band, 0, c);
        }
        panel.Children.Add(table);
        var note = PanelParts.Label($"Working time is Monday to Friday, {HoursPerDay.ToString("0.#", Words)} h a day. Holidays and leave are not taken off.", 11.5, "Faint");
        note.TextWrapping = TextWrapping.Wrap;
        note.Margin = new Thickness(0, 10, 0, 0);
        panel.Children.Add(note);
        return panel;
    }

    private static TextBlock Figure(string text, string key, int weight = 400)
    {
        var t = PanelParts.Mono(text, 12, key, weight);
        t.HorizontalAlignment = HorizontalAlignment.Right;
        t.Margin = new Thickness(0, 4, 8, 4);
        return t;
    }

    // ---- the entries ----

    private void ShowEntries(DateTime now)
    {
        var shown = Shown();
        var minutes = shown.Sum(e => e.MinutesAt(now));
        var period = _range.ToString().ToLowerInvariant();
        _entriesHeading.Text = _day is { } day ? $"Entries on {day.ToString("dddd d MMMM", Words)}" : $"Entries of the {period}";
        _entriesTotal.Text = minutes > 0 ? TimeService.Hours(minutes) : "";
        _wholePeriod.Content = $"Show the whole {period}";
        _wholePeriod.Visibility = _day is null ? Visibility.Collapsed : Visibility.Visible;

        _entries.Children.Clear();
        if (shown.Count == 0)
        {
            var none = PanelParts.Label(_day is null ? $"No time logged in this {period}." : "No time logged on this day. Log time to add some.", 12.5, "Muted");
            none.Margin = new Thickness(0, 8, 0, 4);
            _entries.Children.Add(none);
            return;
        }
        foreach (var e in shown.Take(MostEntries)) _entries.Children.Add(EntryRow(e, now));
        if (shown.Count > MostEntries)
        {
            var more = PanelParts.Label($"The first {MostEntries} of {shown.Count} entries are shown. Click a day or a month to see the others.", 12, "Faint");
            more.Margin = new Thickness(0, 10, 0, 0);
            _entries.Children.Add(more);
        }
    }

    /// <summary>The entries of the day clicked, or of the whole period: oldest first, as in a timesheet.</summary>
    private List<TimeEntry> Shown() =>
        (_day is { } day ? _list.Where(e => e.WorkDate == day) : _list)
        .OrderBy(e => e.WorkDate).ThenBy(e => e.StartUtc ?? DateTime.MaxValue).ThenBy(e => e.Id).ToList();

    /// <summary>One entry: date and clock times in mono, the task, the time spent, and delete. A hairline above it.</summary>
    private UIElement EntryRow(TimeEntry e, DateTime now)
    {
        var row = new Grid { MinHeight = 42 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(112) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var date = PanelParts.Mono(e.WorkDate.ToString("ddd d MMM", Words), 12, e.WorkDate == Today ? "Now" : "Muted");
        date.Margin = new Thickness(8, 0, 0, 0);
        Put(row, date, 0, 0);
        var span = e.StartUtc is { } s
            ? $"{s.ToLocalTime().ToString("HH:mm", Words)} – {(e.EndUtc is { } end ? end.ToLocalTime().ToString("HH:mm", Words) : "now")}"
            : "";
        Put(row, PanelParts.Mono(span, 12, "Faint"), 0, 1);

        var where = _everything ? Where(e.ProjectId) + "  ·  " : "";
        var title = new DockPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 6, 8, 6) };
        if (_everything)
        {
            var tag = PanelParts.TagFor(_projects, e.ProjectId);
            tag.Margin = new Thickness(0, 0, 10, 0);
            Ui.Dock(title, tag, System.Windows.Controls.Dock.Left);
        }
        var words = new TextBlock { FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        words.Inlines.Add(new Run(e.TaskTitle) { Foreground = Ui.Colour(e.TaskId is null ? "Muted" : "Ink") });
        if (e.Note.Length > 0) words.Inlines.Add(new Run("  ·  " + e.Note) { Foreground = Ui.Colour("Faint") });
        words.ToolTip = where + e.TaskTitle + (e.Note.Length > 0 ? "\n" + e.Note : "");
        title.Children.Add(words);
        if (e.TaskId is { } taskId && _session.Tracker.Tasks.Exists(taskId))
            Put(row, PanelParts.Hover(title, () => _session.Go(e.ProjectId, TargetType.Task, taskId), "Open the task"), 0, 2);
        else Put(row, title, 0, 2);

        var hours = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
        if (e.Running)
        {
            var live = PanelParts.Chip("Running", "AccentDark", "Accent");
            live.Margin = new Thickness(0, 0, 10, 0);
            hours.Children.Add(live);
        }
        hours.Children.Add(PanelParts.Mono(TimeService.Hours(e.MinutesAt(now)), 12.5, "Ink", 600));
        Put(row, hours, 0, 3);
        Put(row, Ui.IconButton(Bin, e.Running ? "Discard the running timer" : "Delete this entry",
            () => { if (e.Running) TimeActions.Discard(_session); else TimeActions.DeleteEntry(_session, e); }), 0, 4);

        var holder = new DockPanel();
        Ui.Dock(holder, PanelParts.Hairline(), System.Windows.Controls.Dock.Top);
        holder.Children.Add(PanelParts.Hover(row, null, null, 10));
        return holder;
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
        panel.Children.Add(new TextBlock { Text = sign, FontFamily = Ui.Font("IconFont"), FontSize = 14, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
        panel.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
        panel.Children.Add(new TextBlock { Text = after, FontFamily = Ui.Font("IconFont"), FontSize = 9, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 1, 0, 0) });
        return panel;
    }

    // ---- small parts ----

    private string Where(long? projectId) => projectId is { } p ? _names.GetValueOrDefault(p, "Removed project") : "General";

    /// <summary>
    /// The tint of a day by how full it was: a quarter, half, most or all of a working day. The hour colour of the
    /// theme (Meter, the ink of figures; hours are not good or bad news), soft in the week and the month, strong in the year and its legend.
    /// </summary>
    private Brush Heat(int minutes, bool strong)
    {
        var level = YearDays.Level(minutes, HoursPerDay * 60);
        if (level == 0) return Ui.Colour(strong ? "DotOff" : "Sunk");
        var opacity = strong ? YearDays.Strengths[level - 1] : new[] { 0.12, 0.22, 0.34, 0.5 }[level - 1];
        var brush = new SolidColorBrush(((SolidColorBrush)Ui.Colour("Meter")).Color) { Opacity = opacity };
        brush.Freeze();
        return brush;
    }

    private UIElement Legend(string hint)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
        var less = PanelParts.Label("Less", 11.5, "Faint");
        less.Margin = new Thickness(0, 0, 6, 0);
        row.Children.Add(less);
        var day = HoursPerDay * 60;
        foreach (var minutes in new[] { 0, (int)(day * 0.1) + 1, (int)(day * 0.3) + 1, (int)(day * 0.6) + 1, (int)day + 1 })
            row.Children.Add(new SquircleBorder
            {
                Width = 11, Height = 11, CornerRadius = new CornerRadius(4), Margin = new Thickness(1.5, 0, 1.5, 0), VerticalAlignment = VerticalAlignment.Center,
                Background = Heat(minutes, true)
            });
        var more = PanelParts.Label("More", 11.5, "Faint");
        more.Margin = new Thickness(6, 0, 18, 0);
        row.Children.Add(more);
        row.Children.Add(PanelParts.Label(hint, 11.5, "Faint"));
        return row;
    }

    private static TextBlock Small(string text, string colour, TextAlignment align = TextAlignment.Left, bool bold = false)
    {
        var t = PanelParts.Label(text, 12, colour, bold ? 600 : 400);
        t.TextAlignment = align;
        t.Margin = new Thickness(6, 4, 0, 4);
        return t;
    }

    private static T Put<T>(Grid grid, T element, int row, int column) where T : UIElement
    {
        Grid.SetRow(element, row);
        Grid.SetColumn(element, column);
        grid.Children.Add(element);
        return element;
    }
}
