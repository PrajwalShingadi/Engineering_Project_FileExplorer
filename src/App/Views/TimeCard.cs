using System.Globalization;

namespace ProjectFileTracker.Desktop;

/// <summary>
/// The time summary of the Overview: how much time was logged in a week or a month, how much of the working time that is,
/// and on which tasks. It can be copied into a timesheet.
/// </summary>
public sealed class TimeCard : Border
{
    private readonly Session _session;
    private readonly ComboBox _period = new() { Width = 120, Margin = new Thickness(8, 0, 0, 0) };
    private readonly TextBlock _total = new() { FontSize = 21, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Bottom };
    private readonly TextBlock _share = Ui.Muted("", 12);
    private readonly ContentControl _bar = new();
    private readonly StackPanel _rows = new();
    private readonly Button _hours;
    private (long? Project, bool Everything, string Name) _scope;
    private List<TimeEntry> _entries = new();

    public TimeCard(Session session)
    {
        _session = session;
        Background = Ui.Colour("Surface");
        BorderBrush = Ui.Colour("Line");
        BorderThickness = new Thickness(1);
        CornerRadius = new CornerRadius(12);
        Padding = new Thickness(14);

        // One line for the heading and the buttons, one for the total, then the bar and the time per task.
        var heading = Glance.Heading("Time spent");
        heading.Margin = new Thickness(0);
        heading.VerticalAlignment = VerticalAlignment.Center;
        var log = Ui.Button("Log time…", () => TimeActions.Log(_session, null, _scope.Everything ? null : _scope.Project, _scope.Name), "Quiet");
        log.ToolTip = "Time not spent on one task, such as a meeting";
        log.Margin = new Thickness(0, 0, 2, 0);
        var copy = Ui.Button("Copy", Copy, "Quiet");
        copy.ToolTip = "Copy the entries as rows for a timesheet or Excel: date, project, task, hours, note";
        copy.Margin = new Thickness(0, 0, 4, 0);
        var top = new DockPanel { Margin = new Thickness(0, 0, 0, 2) };
        Ui.Dock(top, _period, System.Windows.Controls.Dock.Right);
        Ui.Dock(top, copy, System.Windows.Controls.Dock.Right);
        Ui.Dock(top, log, System.Windows.Controls.Dock.Right);
        top.Children.Add(heading);

        _share.VerticalAlignment = VerticalAlignment.Bottom;
        _share.Margin = new Thickness(10, 0, 0, 4);
        _share.TextWrapping = TextWrapping.NoWrap;
        _share.TextTrimming = TextTrimming.CharacterEllipsis;
        _hours = Ui.Button("", () => TimeActions.WorkingWeek(_session), "Quiet");
        _hours.ToolTip = "The hours of your working week";
        _hours.Margin = new Thickness(6, 0, 0, 0);
        _hours.VerticalAlignment = VerticalAlignment.Bottom;
        var numbers = new DockPanel();
        Ui.Dock(numbers, _total, System.Windows.Controls.Dock.Left);
        Ui.Dock(numbers, _hours, System.Windows.Controls.Dock.Right);
        numbers.Children.Add(_share);

        var body = new DockPanel();
        Ui.Dock(body, top, System.Windows.Controls.Dock.Top);
        Ui.Dock(body, numbers, System.Windows.Controls.Dock.Top);
        Ui.Dock(body, _bar, System.Windows.Controls.Dock.Top);
        body.Children.Add(new ScrollViewer { Content = _rows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = 84, Focusable = false });
        Child = body;

        foreach (var p in TimeService.Periods(DateOnly.FromDateTime(DateTime.Today))) _period.Items.Add(p.Name);
        _period.SelectedIndex = 0;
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
        return periods.FirstOrDefault(p => p.Name == _period.SelectedItem as string, periods[0]);
    }

    private void Again()
    {
        var t = _session.Tracker;
        var (_, from, to) = Period();
        var (project, everything, _) = _scope;
        _entries = t.Time.Entries(project, from, to, everything);
        var totals = t.Time.Totals(project, from, to, everything);
        var minutes = totals.Sum(x => x.Minutes);
        var capacity = TimeService.Capacity(from, to, t.HoursPerWeek);
        var share = capacity > 0 ? 100 * minutes / 60.0 / capacity : 0;
        _total.Text = minutes == 0 ? "0 h" : TimeService.Hours(minutes);
        _share.Text = $"{share:0}% of {capacity:0.#} h working time  ·  {Glance.Count(totals.Count, "item", "items")}";
        _bar.Content = Glance.Bar(share, Ui.Colour("Accent"), 6);
        _hours.Content = $"{t.HoursPerWeek:0.##} h a week…";

        var names = t.Projects.List().ToDictionary(p => p.Id, p => p.Name);
        _rows.Children.Clear();
        if (totals.Count == 0)
            _rows.Children.Add(Ui.Muted("No time logged in this period. Start the timer on a task, or log time by hand.", 12));
        foreach (var total in totals)
        {
            var line = new DockPanel { Margin = new Thickness(0, 2, 0, 2), Background = Brushes.Transparent };
            var hours = new TextBlock { Text = TimeService.Hours(total.Minutes), FontSize = 12, Foreground = Ui.Colour("Muted"), Margin = new Thickness(10, 0, 0, 0) };
            Ui.Dock(line, hours, System.Windows.Controls.Dock.Right);
            var where = everything ? (total.ProjectId is { } p ? names.GetValueOrDefault(p, "Removed project") : "General") + "  ·  " : "";
            var title = new TextBlock { Text = where + total.Title, FontSize = 12.5, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = where + total.Title };
            if (total.TaskId is null) title.Foreground = Ui.Colour("Muted");
            line.Children.Add(title);
            if (total.TaskId is { } taskId && t.Tasks.Exists(taskId))
            {
                line.Cursor = System.Windows.Input.Cursors.Hand;
                line.MouseLeftButtonUp += (_, _) => _session.Go(total.ProjectId, TargetType.Task, taskId);
            }
            _rows.Children.Add(line);
        }
    }

    /// <summary>One row per entry, tab-separated, so that it pastes into Excel or a timesheet as columns.</summary>
    private void Copy()
    {
        if (_entries.Count == 0) { Ui.Info("No time logged in this period."); return; }
        var names = _session.Tracker.Projects.List().ToDictionary(p => p.Id, p => p.Name);
        var now = DateTime.UtcNow;
        var lines = new List<string> { "Date\tProject\tTask\tHours\tNote" };
        foreach (var e in _entries.OrderBy(e => e.WorkDate).ThenBy(e => e.Id))
            lines.Add(string.Join("\t", e.WorkDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                e.ProjectId is { } p ? names.GetValueOrDefault(p, "Removed project") : "General",
                Clean(e.TaskTitle), TimeService.Decimal(e.MinutesAt(now)), Clean(e.Note)));
        Ui.Copy(string.Join("\r\n", lines));
        Ui.Info($"Copied {Glance.Count(_entries.Count, "entry", "entries")} of {Period().Name.ToLowerInvariant()}. Paste them into Excel or a timesheet.");
    }

    private static string Clean(string text) => text.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');
}
