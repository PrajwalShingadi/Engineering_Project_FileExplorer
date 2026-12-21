using System.Globalization;
using System.Windows.Documents;

namespace ProjectFileTracker.Desktop;

/// <summary>
/// The time summary of the Overview, as the "Time spent" card: how much time was logged in a period and how much of the
/// working time that is, the hours of each day of the last four weeks, and the time per task. The Timesheet tab shows
/// more. The card is a squircle inside a plain holder, so that the Overview can place it as before.
/// </summary>
public sealed class TimeCard : Border
{
    private readonly Session _session;
    private readonly ComboBox _period = DialogFrame.Tall(new ComboBox { Width = 130, Margin = new Thickness(8, 0, 0, 0) });
    private readonly TextBlock _total = new() { FontFamily = Ui.Font("UiFont"), VerticalAlignment = VerticalAlignment.Bottom, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly DayBars _days = new() { Caption = "Hours per day, last 4 weeks", ChartHeight = 150, Margin = new Thickness(-8, 10, 0, 4) };
    private readonly StackPanel _rows = new();
    private readonly Button _hours;
    private (long? Project, bool Everything, string Name) _scope;

    public TimeCard(Session session)
    {
        _session = session;
        var log = Ui.Button("Log time…", () => TimeActions.Log(_session, null, _scope.Project, _scope.Name, null, _scope.Everything));
        log.ToolTip = "Time spent on a task, or on something else such as a meeting";
        log.Margin = new Thickness(0);
        var sheet = Ui.Button("Timesheet", () => _session.OpenTimesheet(), "Quiet");
        sheet.ToolTip = "Day by day, month by month, and copying into a timesheet";
        sheet.Margin = new Thickness(4, 0, 0, 0);
        var top = PanelParts.Head(PanelParts.Title("Time spent"), right: new UIElement[] { log, sheet, _period });

        _hours = Ui.Button("", () => TimeActions.WorkingWeek(_session), "Quiet");
        _hours.ToolTip = "The hours of your working week";
        _hours.Margin = new Thickness(6, 0, 0, 0);
        _hours.VerticalAlignment = VerticalAlignment.Bottom;
        var numbers = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
        Ui.Dock(numbers, _hours, System.Windows.Controls.Dock.Right);
        numbers.Children.Add(_total);
        _days.DayClicked += _ => Ui.Try(() => _session.OpenTimesheet());

        var body = new StackPanel();
        top.Margin = new Thickness(22, 20, 22, 0);
        numbers.Margin = new Thickness(22, 10, 22, 0);
        _days.Margin = new Thickness(14, 10, 22, 6);
        body.Children.Add(top);
        body.Children.Add(numbers);
        body.Children.Add(_days);
        body.Children.Add(new ScrollViewer { Content = _rows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = 3 * 47, Focusable = false });
        Child = new SquircleBorder
        {
            Background = Ui.Colour("Surface"), BorderBrush = Ui.Colour("LineSoft"), BorderThickness = 1, CornerRadius = new CornerRadius(22),
            Padding = new Thickness(0, 0, 0, 6), ClipContent = true, Child = body
        };

        foreach (var p in TimeService.Periods(DateOnly.FromDateTime(DateTime.Today))) _period.Items.Add(p.Name);
        _period.SelectedItem = "This week";
        _period.SelectionChanged += (_, _) => Ui.Try(Again);
    }

    /// <summary>Shows the time of one project, of general work (<paramref name="projectId"/> null), or of everything.</summary>
    public void Show(long? projectId, bool everything, string name)
    {
        _scope = (projectId, everything, name);
        Again();
    }

    private (string Name, DateOnly From, DateOnly To) Period()
    {
        var periods = TimeService.Periods(DateOnly.FromDateTime(DateTime.Today));
        return periods.FirstOrDefault(p => p.Name == _period.SelectedItem as string, periods[1]);
    }

    private void Again()
    {
        var t = _session.Tracker;
        var (name, from, to) = Period();
        var (project, everything, _) = _scope;
        var totals = t.Time.Totals(project, from, to, everything);
        var minutes = totals.Sum(x => x.Minutes);
        var capacity = TimeService.Capacity(from, to, t.HoursPerWeek);
        var share = capacity > 0 ? 100 * minutes / 60.0 / capacity : 0;
        _total.Inlines.Clear();
        _total.Inlines.Add(new Run(minutes == 0 ? "0 h" : TimeService.Hours(minutes))
            { FontSize = 30, FontWeight = FontWeight.FromOpenTypeWeight(650), Foreground = Ui.Colour("Ink") });
        _total.Inlines.Add(new Run($"  {name.ToLowerInvariant()} · {share:0}% of {capacity:0.#} h")
            { FontSize = 15, FontWeight = FontWeights.Medium, Foreground = Ui.Colour("Muted") });
        _hours.Content = $"{t.HoursPerWeek:0.##} h a week…";

        var today = DateOnly.FromDateTime(DateTime.Today);
        var monday = TimeService.Monday(today);
        var days = t.Charts.HoursByDay(everything ? null : project, monday.AddDays(-21), monday.AddDays(6), everything);
        _days.Today = DateTime.Today;
        _days.Days = days.Select(d => new DayHours(d.Day.ToDateTime(TimeOnly.MinValue), d.Minutes / 60.0)).ToList();

        var projects = PanelParts.Projects(t);
        _rows.Children.Clear();
        if (totals.Count == 0)
        {
            var none = PanelParts.Label("No time logged in this period. Start the timer on a task, or log time by hand.", 12.5, "Muted");
            none.TextWrapping = TextWrapping.Wrap;
            none.Margin = new Thickness(22, 10, 22, 10);
            _rows.Children.Add(none);
        }
        var most = totals.Count == 0 ? 1 : Math.Max(1, totals.Max(x => x.Minutes));
        foreach (var total in totals)
        {
            var line = new DockPanel { Margin = new Thickness(22, 12, 22, 12), Background = Brushes.Transparent };
            var hours = PanelParts.Mono(TimeService.Hours(total.Minutes), 12.5, "Ink", 500);
            hours.Width = 92;
            hours.TextAlignment = TextAlignment.Right;
            Ui.Dock(line, hours, System.Windows.Controls.Dock.Right);
            var bar = new BulletBar
            {
                Done = 100.0 * total.Minutes / most, FillKey = "Accent", Behind = false, Width = 110, VerticalAlignment = VerticalAlignment.Center,
                TipTitle = total.Title, TipDetail = $"{TimeService.Hours(total.Minutes)}, {100.0 * total.Minutes / Math.Max(1, minutes):0}% of the time"
            };
            Ui.Dock(line, bar, System.Windows.Controls.Dock.Right);
            if (everything)
            {
                var tag = PanelParts.TagFor(projects, total.ProjectId);
                tag.Margin = new Thickness(0, 0, 10, 0);
                Ui.Dock(line, tag, System.Windows.Controls.Dock.Left);
            }
            var where = everything ? (total.ProjectId is { } p ? projects.TryGetValue(p, out var f) ? f.Name : "Removed project" : "General") + "  ·  " : "";
            var title = PanelParts.Label(total.Title, 13.5, total.TaskId is null ? "Muted" : "Ink");
            title.ToolTip = where + total.Title;
            title.Margin = new Thickness(0, 0, 12, 0);
            line.Children.Add(title);
            var row = new DockPanel();
            Ui.Dock(row, PanelParts.Hairline(), System.Windows.Controls.Dock.Top);
            if (total.TaskId is { } taskId && t.Tasks.Exists(taskId))
                row.Children.Add(PanelParts.Hover(line, () => _session.Go(total.ProjectId, TargetType.Task, taskId), "Open the task", 12));
            else row.Children.Add(line);
            _rows.Children.Add(row);
        }
    }
}
