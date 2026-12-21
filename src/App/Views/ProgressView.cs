using System.Windows.Documents;
using System.Windows.Input;

namespace ProjectFileTracker.Desktop;

/// <summary>
/// How far the work is. With one project: the percentage done as a dot readout with where it stands against plan, a
/// bullet bar with a tick where the work should be by today, progress against plan week by week, and each milestone
/// with its share, its bar, where it stands and its tasks. With All projects: the schedule of every project, then one
/// row per project, the most behind first. A row, a bar or a milestone opens that project's progress.
/// </summary>
public sealed class ProgressView : DockPanel, IProjectView, IAllProjects, ISelects
{
    private readonly Session _session;

    // ---- one project ----
    private readonly FrameworkElement _onePart;
    private readonly DotFigure _figure = new() { Caption = "Done", VerticalAlignment = VerticalAlignment.Bottom };
    private readonly ContentControl _chip = new() { Focusable = false, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _basis = Label("", 12, "Faint");
    private readonly BulletBar _bullet = new() { BarHeight = 8, TipTitle = "Progress", Margin = new Thickness(0, 18, 0, 0) };
    private readonly TextBlock _planned = Label("", 12, "Muted");
    private readonly TextBlock _logged = Label("", 12, "Ink", 500, mono: true);
    private readonly TextBlock _summary = Label("", 12, "Muted");
    private readonly ProgressChart _chart = new() { Caption = "Progress against plan", Margin = new Thickness(-6, 10, 0, 0) };
    private readonly TextBlock _noPlan = Label("", 12.5, "Muted");
    private readonly MilestoneShares _shares = new() { Caption = "Shares of the project", Margin = new Thickness(0, 4, 0, 12) };
    private readonly StackPanel _list = new() { Focusable = true, Background = Brushes.Transparent };
    private readonly StackPanel _detail = new();
    private readonly NotesPanel _notes;
    private readonly Dictionary<long, Border> _rows = new();
    private List<long> _order = new();
    private Dictionary<long, int> _minutes = new();
    private List<ProjectTask> _tasks = new();
    private Project? _project;
    private long? _selected;

    // ---- all projects ----
    private readonly FrameworkElement _allPart;
    private readonly ScheduleChart _schedule = new() { Caption = "Schedule", Margin = new Thickness(0, 12, 0, 0) };
    private readonly TextBlock _allNote = Label("", 12, "Faint", mono: true);
    private readonly StackPanel _projectRows = new();
    private readonly List<Grid> _grids = new(); // the rows of the project table, for fitting them to the width
    private Grid? _columns;                     // the names of its columns
    private FrameworkElement? _table;
    private Dictionary<long, long> _milestoneProjects = new();
    private bool _everything;

    // The project table: name, bar, percent, state, trend, next milestone, tasks, chevron. When the window is narrow,
    // the trend goes first, then the next milestone, then the state.
    private static readonly double[] Widths = { 240, -1, 64, 132, 166, 226, 104, 24 };
    private const int StateColumn = 3, TrendColumn = 4, NextColumn = 5;

    public ProgressView(Session session)
    {
        _session = session;
        Margin = new Thickness(14);
        _notes = new NotesPanel(session);
        _summary.TextWrapping = TextWrapping.Wrap;
        _summary.TextTrimming = TextTrimming.None;
        _noPlan.TextWrapping = TextWrapping.Wrap;
        _noPlan.TextTrimming = TextTrimming.None;
        _noPlan.Margin = new Thickness(0, 14, 0, 0);
        _noPlan.VerticalAlignment = VerticalAlignment.Top;
        _planned.ToolTip = "From the milestones' target dates: the shares of the milestones due by today. The tick on the bar shows it.";

        _onePart = OnePart();
        _allPart = AllPart();
        _allPart.Visibility = Visibility.Collapsed;
        var holder = new Grid();
        holder.Children.Add(_onePart);
        holder.Children.Add(_allPart);
        Children.Add(holder);

        _chart.MilestoneClicked += id => Choose(id);
        _shares.MilestoneClicked += id =>
        {
            Choose(id);
            _list.Focus();
        };
        _schedule.ProjectClicked += Open;
        _schedule.MilestoneClicked += OpenMilestone;
        _list.KeyDown += (_, e) =>
        {
            var at = _selected is { } id ? _order.IndexOf(id) : -1;
            if (e.Key == Key.Down && _order.Count > 0) { e.Handled = true; Choose(_order[Math.Min(at + 1, _order.Count - 1)]); }
            else if (e.Key == Key.Up && _order.Count > 0) { e.Handled = true; Choose(_order[Math.Max(at - 1, 0)]); }
            else if (e.Key == Key.Enter && at >= 0) { e.Handled = true; Ui.Try(() => Edit(Selected())); }
        };
    }

    // ---- the parts of the screen ----

    /// <summary>One project: the readout and progress against plan side by side, then the milestones and the chosen one.</summary>
    private FrameworkElement OnePart()
    {
        var title = new DockPanel();
        Ui.Dock(title, _chip, Dock.Right);
        title.Children.Add(Label("Progress", 15, "Ink", 600));
        _basis.Margin = new Thickness(0, 2, 0, 0);
        var figure = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 18, 0, 0) };
        figure.Children.Add(_figure);
        var done = Label("done", 13, "Muted", 500);
        done.VerticalAlignment = VerticalAlignment.Bottom;
        done.Margin = new Thickness(12, 0, 0, -3);
        figure.Children.Add(done);
        var foot = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
        Ui.Dock(foot, _logged, Dock.Right);
        foot.Children.Add(_planned);
        _summary.Margin = new Thickness(0, 12, 0, 0);
        var readout = Stack(title, _basis, figure, _bullet, foot, _summary);

        var chartBody = new Grid();
        chartBody.Children.Add(_chart);
        chartBody.Children.Add(_noPlan);
        var chartCard = Stack(Head("Progress against plan", Legend(), Label("Done is the day it was marked done", 12, "Faint")), chartBody);

        var top = new Grid { Margin = new Thickness(0, 0, 0, 14) };
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(360) });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var tile = Ui.Card(readout, 20);
        var chart = Ui.Card(chartCard, 20);
        Grid.SetColumn(chart, 2);
        top.Children.Add(tile);
        top.Children.Add(chart);

        var add = Ui.Button("+  Add milestone", () => Edit(null), "Primary");
        add.Margin = new Thickness(0);
        var listPart = new DockPanel();
        Ui.Dock(listPart, Head("Milestones", null, add), Dock.Top);
        Ui.Dock(listPart, _shares, Dock.Top);
        listPart.Children.Add(new ScrollViewer { Content = _list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false });
        var detail = new DockPanel();
        Ui.Dock(detail, _detail, Dock.Top);
        detail.Children.Add(_notes);

        var page = new DockPanel();
        Ui.Dock(page, top, Dock.Top);
        page.Children.Add(Ui.Split(Ui.Card(listPart, 20), Ui.Card(detail, 20), 1.6, 1));
        // A short window scrolls, so that the milestones keep room.
        return Ui.Roomy(page, 0, 860);
    }

    /// <summary>All projects: the schedule, then a row for each project.</summary>
    private FrameworkElement AllPart()
    {
        var schedule = Ui.Card(Stack(Head("Schedule", MarkLegend(), _allNote), _schedule), 20);

        var columns = _columns = RowGrid();
        columns.Margin = new Thickness(10, 14, 10, 6);
        Cell(columns, Caption("Project"), 0);
        Cell(columns, Caption("Done against plan"), 1).Margin = new Thickness(16, 0, 0, 0);
        var percent = Cell(columns, Caption("Done"), 2);
        percent.HorizontalAlignment = HorizontalAlignment.Right;
        Cell(columns, Caption("State"), StateColumn).Margin = new Thickness(16, 0, 0, 0);
        Cell(columns, Caption("Trend"), TrendColumn).Margin = new Thickness(16, 0, 0, 0);
        Cell(columns, Caption("Next milestone"), NextColumn).Margin = new Thickness(16, 0, 0, 0);
        var tasks = Cell(columns, Caption("Tasks"), 6);
        tasks.HorizontalAlignment = HorizontalAlignment.Right;
        var table = Stack(Head("Projects", null, Label("Most behind first", 12, "Faint")), columns, _projectRows);
        _table = table;
        table.SizeChanged += (_, e) => Fit(e.NewSize.Width);
        var projects = Ui.Card(table, 20);
        projects.Margin = new Thickness(0, 14, 0, 0);

        return new ScrollViewer
        {
            Content = Stack(schedule, projects), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false
        };
    }

    // ---- one project ----

    private Project Current => _project ?? throw new InvalidOperationException("Choose a project first.");

    private Milestone Selected() => _selected is { } id
        ? _session.Tracker.Milestones.Get(id) : throw new InvalidOperationException("Select a milestone first.");

    public void Reload(Project project)
    {
        _everything = false;
        _allPart.Visibility = Visibility.Collapsed;
        _onePart.Visibility = Visibility.Visible;
        if (_project?.Id != project.Id) _selected = null;
        _project = project;
        var today = DateOnly.FromDateTime(DateTime.Today);
        var p = _session.Tracker.Milestones.Progress(project.Id, today);
        _minutes = _session.Tracker.Time.MinutesByTask(project.Id);
        _tasks = _session.Tracker.Tasks.List(project.Id);

        // The readout.
        _figure.Text = ChartText.Percent(p.Percent);
        _chip.Content = p.Planned is { } plan ? PlanChip(p.Percent, plan) : Glance.Chip("No plan", "No plan", 12);
        _basis.Text = p.Basis;
        _bullet.Done = p.Percent;
        _bullet.Planned = p.Planned;
        _planned.Text = p.Planned is { } planned ? $"{ChartText.Percent(planned)} planned by today" : "No target dates yet";
        var logged = _minutes.Values.Sum();
        _logged.Text = logged > 0 ? TimeService.Hours(logged) + " logged" : "";
        var lines = new List<string>();
        if (p.Milestones.Count == 0) lines.Add("Add milestones to weigh the parts of the project.");
        else
        {
            if (p.AssignedPercent < 100) lines.Add($"{100 - p.AssignedPercent}% of the project is not given to a milestone yet, so progress cannot reach 100%.");
            if (p.TasksWithoutMilestone > 0) lines.Add($"{Glance.Count(p.TasksWithoutMilestone, "task has", "tasks have")} no milestone and do not count.");
            if (p.Planned is null) lines.Add("Give milestones a target date to see whether the project is on plan.");
        }
        _summary.Text = string.Join("\n", lines);
        _summary.Visibility = lines.Count == 0 ? Visibility.Collapsed : Visibility.Visible;

        ShowChart(project, p, today);

        // The shares of the project.
        var parts = p.Milestones.Select(m =>
        {
            var mark = MarkOf(ChartService.State(m.Milestone, today));
            return new SharePart(m.Milestone.Id, m.Milestone.Name, m.Milestone.Percent, m.Earned, mark,
                $"{m.Earned:0.#} of {m.Milestone.Percent}% earned\n{When(m.Milestone, mark, today)}");
        }).ToList();
        if (p.Milestones.Count > 0 && p.AssignedPercent < 100)
            parts.Add(new SharePart(null, "Not given to a milestone", 100 - p.AssignedPercent, 0, MilestoneMark.Coming,
                $"{100 - p.AssignedPercent}% of the project is in no milestone yet"));
        _shares.Parts = parts;
        _shares.Planned = p.Planned;
        _shares.Visibility = p.Milestones.Count == 0 ? Visibility.Collapsed : Visibility.Visible;

        // The milestones.
        _list.Children.Clear();
        _rows.Clear();
        _order = p.Milestones.Select(m => m.Milestone.Id).ToList();
        foreach (var m in p.Milestones)
        {
            var row = Row(m, today);
            _rows[m.Milestone.Id] = row;
            _list.Children.Add(row);
        }
        if (p.Milestones.Count == 0)
        {
            var empty = Label("No milestones yet. A milestone is a part of the project with a share in percent, such as \"Design approval, 30%\". " +
                              "Its tasks fill it up; marking it reached gives the whole share.", 12.5, "Muted");
            empty.TextWrapping = TextWrapping.Wrap;
            empty.TextTrimming = TextTrimming.None;
            _list.Children.Add(empty);
        }
        if (_selected is { } s && !_rows.ContainsKey(s)) _selected = null;
        Mark();
        ShowDetail(p, today);
    }

    public void Select(long id)
    {
        if (_everything) return;
        Choose(_rows.ContainsKey(id) ? id : null);
    }

    /// <summary>
    /// Progress against plan, one point a week, from the project's start (or an earlier milestone) to its last milestone,
    /// or four weeks on when no milestone has a date. Done is rebuilt from the days tasks were marked done in the app.
    /// Planned is the share of the milestones due by the end of each week, as the plan state counts it, so that the gap
    /// at today is the same number as the chip.
    /// </summary>
    private void ShowChart(Project project, Progress p, DateOnly today)
    {
        if (p.Planned is null)
        {
            _chart.Visibility = Visibility.Collapsed;
            _noPlan.Visibility = Visibility.Visible;
            _noPlan.Text = p.Milestones.Count == 0
                ? "No plan yet. Add milestones with target dates to compare the work with a plan."
                : "No plan yet. Give the milestones target dates to compare the work with a plan.";
            return;
        }
        _chart.Visibility = Visibility.Visible;
        _noPlan.Visibility = Visibility.Collapsed;
        var charts = _session.Tracker.Charts;
        var milestones = p.Milestones.Select(m => m.Milestone).ToList();
        var dates = milestones.SelectMany(m => new[] { m.TargetDate, m.ReachedDate }).OfType<DateOnly>().ToList();
        var added = DateOnly.FromDateTime(project.CreatedRecordedAt.ToLocalTime());
        var from = dates.Count > 0 && dates.Min() < added ? dates.Min() : added;
        if (from > today) from = today;
        var to = dates.Count > 0 ? dates.Max() : today.AddDays(28);
        if (to < today) to = today;
        if (to.DayNumber - from.DayNumber < 21) to = from.AddDays(21);
        if (to.DayNumber - from.DayNumber > 104 * 7) from = to.AddDays(-104 * 7);

        var history = charts.ProgressHistory(project.Id, from, to, today).ToDictionary(h => h.Monday);
        var corners = charts.PlannedCurve(project.Id);
        double PlannedBy(DateOnly day) => corners.LastOrDefault(c => c.Date <= day)?.Percent ?? 0;
        var weeks = new List<ProgressWeek>();
        for (var monday = TimeService.Monday(from); monday <= to; monday = monday.AddDays(7))
            weeks.Add(history.TryGetValue(monday, out var h)
                ? new ProgressWeek(Day(monday), h.Planned ?? PlannedBy(h.At), h.Percent)
                : new ProgressWeek(Day(monday), PlannedBy(monday.AddDays(6)), null));
        _chart.Today = Day(today);
        _chart.Weeks = weeks;
        _chart.Milestones = milestones.Where(m => (m.ReachedDate ?? m.TargetDate) is not null).Select(m =>
        {
            var mark = MarkOf(ChartService.State(m, today));
            return new ChartMilestone(m.Id, m.Name, Day((m.ReachedDate ?? m.TargetDate)!.Value), mark,
                Detail: $"{m.Percent}% of the project\n{When(m, mark, today)}");
        }).ToList();
    }

    // ---- the milestones ----

    private Border Row(MilestoneProgress m, DateOnly today)
    {
        var state = MilestoneService.State(m, today);
        var mark = MarkOf(ChartService.State(m.Milestone, today));
        var filled = m.Milestone.ReachedDate is not null ? 100 : m.TotalTasks == 0 ? 0 : 100.0 * m.DoneTasks / m.TotalTasks;

        var chips = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        chips.Children.Add(Glance.Chip(state));
        var share = Glance.Chip($"{m.Milestone.Percent}% of project", "Share");
        share.Margin = new Thickness(0);
        chips.Children.Add(share);
        var top = new DockPanel();
        Ui.Dock(top, chips, Dock.Right);
        var marker = Marker(mark);
        marker.Margin = new Thickness(0, 0, 10, 0);
        Ui.Dock(top, marker, Dock.Left);
        top.Children.Add(Label(m.Milestone.Name, 13.5, "Ink", 600));

        var tasks = m.TotalTasks == 0 ? "No tasks yet" : $"{m.DoneTasks} of {m.TotalTasks} tasks done";
        var bar = new BulletBar
        {
            Done = filled, Behind = mark == MilestoneMark.Late, BarHeight = 6, Margin = new Thickness(20, 8, 0, 6),
            TipTitle = m.Milestone.Name, TipDetail = m.Milestone.ReachedDate is not null ? "Reached" : tasks
        };

        var facts = new TextBlock { FontSize = 12, Foreground = Ui.Colour("Muted"), TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(20, 0, 0, 0) };
        facts.Inlines.Add(new Run(tasks));
        facts.Inlines.Add(new Run("  ·  "));
        facts.Inlines.Add(Mono(When(m.Milestone, mark, today), ChartText.MarkInk(mark, "Muted")));
        facts.Inlines.Add(new Run("  ·  earned "));
        facts.Inlines.Add(Mono($"{m.Earned:0.#} of {m.Milestone.Percent}%", "Muted"));
        var minutes = Logged(m.Milestone.Id);
        if (minutes > 0)
        {
            facts.Inlines.Add(new Run("  ·  "));
            facts.Inlines.Add(Mono(TimeService.Hours(minutes) + " logged", "Muted"));
        }

        var face = new SquircleBorder
        {
            Child = Stack(top, bar, facts), Padding = new Thickness(12, 10, 12, 10), CornerRadius = new CornerRadius(14),
            Background = Brushes.Transparent
        };
        var row = new Border
        {
            Child = face, Padding = new Thickness(0, 3, 0, 3), Background = Brushes.Transparent, Cursor = Cursors.Hand,
            BorderBrush = Ui.Colour("LineSoft"), BorderThickness = new Thickness(0, 0, 0, 1)
        };
        var id = m.Milestone.Id;
        row.MouseEnter += (_, _) => { if (_selected != id) face.Background = Ui.Colour("Hover"); };
        row.MouseLeave += (_, _) => { if (_selected != id) face.Background = Brushes.Transparent; };
        row.MouseLeftButtonDown += (_, e) =>
        {
            Choose(id);
            _list.Focus();
            if (e.ClickCount == 2) Ui.Try(() => Edit(Selected()));
        };
        row.MouseRightButtonDown += (_, _) => Choose(id);
        row.ContextMenu = Ui.Menu();
        row.ContextMenuOpening += (_, _) => Ui.Try(() =>
        {
            var menu = row.ContextMenu;
            menu.Items.Clear();
            Ui.Entry(menu, "Edit…", () => Edit(_session.Tracker.Milestones.Get(id)), "Enter");
            var reached = _session.Tracker.Milestones.Get(id).ReachedDate is not null;
            Ui.Entry(menu, reached ? "Mark not reached" : "Mark reached today", () => SetReached(id, !reached));
            Ui.Entry(menu, "View history", () => _session.ShowHistory(TargetType.Milestone, id, m.Milestone.Name));
        });
        return row;
    }

    /// <summary>The time logged on the tasks of a milestone.</summary>
    private int Logged(long milestoneId) =>
        _tasks.Where(x => x.MilestoneId == milestoneId).Sum(x => _minutes.GetValueOrDefault(x.Id));

    private static string Days(DateOnly d, DateOnly today)
    {
        var days = d.DayNumber - today.DayNumber;
        return days switch { < -1 => $"{-days} days late", -1 => "1 day late", 0 => "today", 1 => "tomorrow", _ => $"in {days} days" };
    }

    /// <summary>"Reached 28 Nov 2026", "Target 20 Dec 2026 (in 6 days)" or "No target date".</summary>
    private static string When(Milestone m, MilestoneMark mark, DateOnly today) =>
        m.ReachedDate is { } r ? ChartText.Milestone(MilestoneMark.Reached, Day(r))
        : m.TargetDate is { } d ? $"Target {ChartText.Date(Day(d))} ({Days(d, today)})"
        : "No target date";

    private void Choose(long? id)
    {
        _selected = id;
        Mark();
        if (_project is not null)
        {
            var today = DateOnly.FromDateTime(DateTime.Today);
            ShowDetail(_session.Tracker.Milestones.Progress(_project.Id, today), today);
        }
        if (id is { } i && _rows.TryGetValue(i, out var row)) row.BringIntoView();
    }

    private void Mark()
    {
        foreach (var (id, row) in _rows)
            if (row.Child is SquircleBorder face) face.Background = id == _selected ? Ui.Colour("Chosen") : Brushes.Transparent;
        _shares.Chosen = _selected;
    }

    // ---- the selected milestone ----

    private void ShowDetail(Progress p, DateOnly today)
    {
        _detail.Children.Clear();
        if (_selected is not { } id || p.Milestones.FirstOrDefault(x => x.Milestone.Id == id) is not { } m)
        {
            _detail.Children.Add(Label("No milestone selected", 15, "Ink", 600));
            var hint = Label("Select a milestone to see its tasks and notes.", 12.5, "Muted");
            hint.Margin = new Thickness(0, 4, 0, 0);
            _detail.Children.Add(hint);
            _notes.Clear("Milestone notes");
            return;
        }
        var mark = MarkOf(ChartService.State(m.Milestone, today));
        var title = Label(m.Milestone.Name, 18, "Ink", 600);
        title.TextWrapping = TextWrapping.Wrap;
        title.TextTrimming = TextTrimming.None;
        _detail.Children.Add(title);
        var chips = new WrapPanel { Margin = new Thickness(0, 8, 0, 6) };
        chips.Children.Add(Glance.Chip(MilestoneService.State(m, today)));
        chips.Children.Add(Glance.Chip($"{m.Milestone.Percent}% of project", "Share"));
        _detail.Children.Add(chips);
        var when = Label(When(m.Milestone, mark, today) + $"  ·  earned {m.Earned:0.#} of {m.Milestone.Percent}%", 11.5,
            ChartText.MarkInk(mark, "Muted"), mono: true);
        when.Margin = new Thickness(0, 0, 0, 12);
        _detail.Children.Add(when);

        var actions = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        if (m.Milestone.ReachedDate is null) actions.Children.Add(Ui.Button("✓  Mark reached today", () => SetReached(id, true), "Primary"));
        else actions.Children.Add(Ui.Button("Mark not reached", () => SetReached(id, false)));
        actions.Children.Add(Ui.Button("Edit…", () => Edit(Selected())));
        _detail.Children.Add(actions);

        var mine = _tasks.Where(x => x.MilestoneId == id).ToList();
        var minutes = Logged(id);
        var head = new DockPanel { Margin = new Thickness(0, 4, 0, 2) };
        if (mine.Count > 0)
            Ui.Dock(head, Label($"{m.DoneTasks} of {m.TotalTasks} done" + (minutes > 0 ? $" · {TimeService.Hours(minutes)}" : ""), 11.5, "Muted", mono: true), Dock.Right);
        head.Children.Add(Label("Tasks", 12, "Muted", 500));
        _detail.Children.Add(head);
        if (mine.Count == 0)
        {
            var none = Label("No tasks in this milestone yet. Add one below, or mark the milestone reached when it is done.", 12, "Muted");
            none.TextWrapping = TextWrapping.Wrap;
            none.TextTrimming = TextTrimming.None;
            _detail.Children.Add(none);
        }
        var tasks = new StackPanel { Margin = new Thickness(0, 2, 0, 0) };
        foreach (var task in mine)
        {
            var line = new DockPanel { Margin = new Thickness(0, 0, 0, 0), Background = Brushes.Transparent, MinHeight = 32 };
            var taskId = task.Id;
            var done = task.Status == WorkStatus.Done;
            var box = new CheckBox
            {
                IsChecked = done, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0), Focusable = false,
                ToolTip = done ? "Mark as not done" : "Mark as done"
            };
            box.Click += (_, _) => Ui.Try(() =>
            {
                _session.Tracker.Tasks.SetStatus(taskId, done ? WorkStatus.NotStarted : WorkStatus.Done);
                _selected = id;
                Dispatcher.BeginInvoke(new Action(() => Ui.Try(_session.Refresh)));
            });
            Ui.Dock(line, box, Dock.Left);
            var status = TaskService.Words(task.Status);
            var late = task.IsOverdueOn(today);
            var chip = Glance.Chip(late ? TaskService.When(task, today) : status, late ? "Late" : status, 10.5);
            chip.Margin = new Thickness(8, 0, 0, 0);
            Ui.Dock(line, chip, Dock.Right);
            if (_minutes.GetValueOrDefault(taskId) is var spent and > 0)
            {
                var time = Label(TimeService.Hours(spent), 11.5, "Muted", mono: true);
                time.Margin = new Thickness(8, 0, 0, 0);
                Ui.Dock(line, time, Dock.Right);
            }
            var name = Label(task.Title, 12.5, task.IsOpen ? "Ink" : "Muted");
            name.Cursor = Cursors.Hand;
            name.ToolTip = "Open on the Tasks tab";
            name.TextDecorations = task.IsOpen ? null : TextDecorations.Strikethrough;
            name.MouseLeftButtonUp += (_, _) => _session.Go(m.Milestone.ProjectId, TargetType.Task, taskId);
            line.Children.Add(name);
            tasks.Children.Add(new Border
            {
                Child = line, BorderBrush = Ui.Colour("LineSoft"), BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(0, 2, 0, 2)
            });
        }
        _detail.Children.Add(new ScrollViewer { Content = tasks, MaxHeight = 170, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false });
        var quick = new TextBox();
        var milestoneId = id;
        void AddTask()
        {
            if (quick.Text.Trim().Length == 0) return;
            _session.Tracker.Tasks.Create(Current.Id, quick.Text, "", null, WorkStatus.NotStarted, milestoneId);
            _selected = milestoneId;
            _session.Refresh();
        }
        quick.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Ui.Try(AddTask); } };
        var adding = Ui.Hinted(quick, "Add a task to this milestone and press Enter");
        adding.Margin = new Thickness(0, 8, 0, 0);
        _detail.Children.Add(adding);
        _detail.Children.Add(new Border { Height = 1, Background = Ui.Colour("LineSoft"), Margin = new Thickness(0, 14, 0, 12) });
        _notes.SetTarget(Current.Id, TargetType.Milestone, id, "Milestone notes");
    }

    // ---- changes ----

    private void SetReached(long id, bool reached)
    {
        var m = _session.Tracker.Milestones.Get(id);
        _session.Tracker.Milestones.Update(id, m.Name, m.Percent, m.TargetDate, reached ? DateOnly.FromDateTime(DateTime.Today) : null);
        _selected = id;
        _session.Refresh();
    }

    private void Edit(Milestone? m)
    {
        var project = Current;
        var others = _session.Tracker.Milestones.List(project.Id).Where(x => x.Id != m?.Id).Sum(x => x.Percent);
        var dialog = new FormDialog(m is null ? "Add milestone" : "Edit milestone");
        var name = dialog.AddText("Name", m?.Name ?? "");
        var share = dialog.AddText($"Share of the whole project, in percent ({100 - others}% is free)", m?.Percent.ToString() ?? (100 - others).ToString());
        var target = dialog.AddDate("Target date (optional)", m?.TargetDate);
        var reached = m is null ? null : dialog.AddDate("Reached on (leave empty if not reached)", m.ReachedDate);
        long? made = null;
        if (dialog.Run(() =>
            {
                if (!int.TryParse(share.Text.Trim().TrimEnd('%'), out var percent)) throw new ArgumentException("Enter the share as a whole number.");
                if (m is null) made = _session.Tracker.Milestones.Add(project.Id, name.Text, percent, Ui.Date(target)).Id;
                else _session.Tracker.Milestones.Update(m.Id, name.Text, percent, Ui.Date(target), Ui.Date(reached!));
            }))
        {
            _selected = made ?? m?.Id;
            _session.Refresh();
        }
    }

    // ---- all projects ----

    /// <summary>
    /// Every project: the schedule, then one row per project with its bullet bar, state, trend, next milestone and
    /// tasks, the most behind first. Projects without a plan come last.
    /// </summary>
    public void ReloadAll()
    {
        _everything = true;
        _onePart.Visibility = Visibility.Collapsed;
        _allPart.Visibility = Visibility.Visible;
        var t = _session.Tracker;
        var today = DateOnly.FromDateTime(DateTime.Today);
        var projects = t.Projects.List();
        var byId = projects.ToDictionary(p => p.Id);
        var hues = projects.Select((p, i) => (p.Id, Key: ProjectHues.Key(i))).ToDictionary(x => x.Id, x => x.Key);
        var schedule = t.Charts.Schedule(today);
        _milestoneProjects = schedule.SelectMany(r => r.Milestones.Select(m => (m.Id, r.ProjectId))).ToDictionary(x => x.Id, x => x.ProjectId);

        // A project without a plan is given its own percentage as planned: the schedule takes a number there.
        _schedule.Today = Day(today);
        _schedule.Rows = schedule.Select(r => new ScheduleRow(r.ProjectId, r.Name, byId[r.ProjectId].ProjectType, hues[r.ProjectId],
            Day(r.Start), r.End is { } end ? Day(end) : null, r.Percent, r.Planned ?? r.Percent,
            r.Milestones.Where(m => (m.ReachedDate ?? m.TargetDate) is not null).Select(m =>
            {
                var mark = MarkOf(m.State);
                var date = Day((m.ReachedDate ?? m.TargetDate)!.Value);
                return new ChartMilestone(m.Id, m.Name, date, mark, Detail: $"{m.Share}% of the project\n{ChartText.Milestone(mark, date)}");
            }).ToList())).ToList();
        var tones = schedule.Where(r => r.Planned is not null).Select(r => ChartText.PlanState(r.Percent, r.Planned!.Value).Tone).ToList();
        var words = new List<string> { Glance.Count(schedule.Count, "project", "projects") };
        if (tones.Count(x => x == PlanTone.Behind) is var behind and > 0) words.Add($"{behind} behind plan");
        if (tones.Count(x => x == PlanTone.Ahead) is var ahead and > 0) words.Add($"{ahead} ahead");
        _allNote.Text = string.Join("  ·  ", words);

        var tasks = t.Tasks.All().Where(x => x.ProjectId is not null && x.IsOpen).ToLookup(x => x.ProjectId!.Value);
        _projectRows.Children.Clear();
        _grids.Clear();
        if (_columns is not null) _grids.Add(_columns);
        var ordered = schedule
            .OrderBy(r => r.Planned is null ? 1 : 0)
            .ThenByDescending(r => r.Planned is { } p ? Math.Round(p) - Math.Round(r.Percent) : 0)
            .ThenBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        foreach (var r in ordered)
        {
            var open = tasks[r.ProjectId].ToList();
            _projectRows.Children.Add(ProjectRow(r, byId[r.ProjectId], hues[r.ProjectId], open.Count, open.Count(x => x.IsOverdueOn(today)), today));
        }
        if (schedule.Count == 0) _projectRows.Children.Add(Label("No projects yet.", 12.5, "Muted"));
        Fit(_table?.ActualWidth ?? 0);
    }

    private UIElement ProjectRow(Core.Services.ScheduleRow r, Project project, string hue, int open, int overdue, DateOnly today)
    {
        var id = r.ProjectId;
        var g = RowGrid();
        _grids.Add(g);

        var name = new DockPanel { VerticalAlignment = VerticalAlignment.Center };
        var swatch = Swatch(hue);
        swatch.Margin = new Thickness(0, 0, 9, 0);
        Ui.Dock(name, swatch, Dock.Left);
        name.Children.Add(Label(r.Name, 13.5, "Ink", 600));
        var type = Label($"{project.ProjectType}  ·  {ProjectHues.Code(r.Name)}", 11, "Faint", mono: true);
        type.Margin = new Thickness(19, 3, 0, 0);
        Cell(g, Stack(name, type), 0).VerticalAlignment = VerticalAlignment.Center;

        var bar = new BulletBar { Done = r.Percent, Planned = r.Planned, BarHeight = 8, TipTitle = r.Name };
        bar.Clicked += () => Open(id);
        var under = Label(r.Planned is { } planned ? $"{ChartText.Percent(planned)} planned by today" : "No target dates", 11, "Faint", mono: true);
        under.Margin = new Thickness(0, 5, 0, 0);
        var barCell = Cell(g, Stack(bar, under), 1);
        barCell.Margin = new Thickness(16, 0, 0, 0);
        barCell.VerticalAlignment = VerticalAlignment.Center;

        var percent = Label(ChartText.Percent(r.Percent), 17, "Ink", 600);
        percent.HorizontalAlignment = HorizontalAlignment.Right;
        Typography.SetNumeralAlignment(percent, FontNumeralAlignment.Tabular);
        Cell(g, percent, 2);

        var chip = r.Planned is { } plan ? PlanChip(r.Percent, plan) : Glance.Chip("No plan", "No plan", 12);
        chip.Margin = new Thickness(16, 0, 0, 0);
        chip.HorizontalAlignment = HorizontalAlignment.Left;
        Cell(g, chip, StateColumn);

        var start = r.Start;
        var end = r.End is { } last && last > today ? last : today.AddDays(28);
        var corners = _session.Tracker.Charts.PlannedCurve(id);
        var spark = new Sparkline
        {
            ChartHeight = 38, Start = Day(start), End = Day(end), Today = Day(today), PlannedToday = r.Planned,
            Behind = r.Planned is { } p0 && ChartText.PlanState(r.Percent, p0).Tone == PlanTone.Behind,
            Planned = Steps(corners, end),
            Done = _session.Tracker.Charts.ProgressHistory(id, start, today, today).Select(h => new PlanPoint(Day(h.At), h.Percent)).ToList(),
            Caption = r.Name + ", progress against plan", Margin = new Thickness(16, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center
        };
        spark.Clicked += () => Open(id);
        Cell(g, spark, TrendColumn);

        var next = r.Milestones.Where(m => m.ReachedDate is null)
            .OrderBy(m => m.TargetDate is null ? 1 : 0).ThenBy(m => m.TargetDate).FirstOrDefault();
        var nextCell = new StackPanel { Margin = new Thickness(16, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        if (next is not null)
        {
            var mark = MarkOf(next.State);
            nextCell.Children.Add(Label(next.Name, 12.5, "Ink", 500));
            var when = next.TargetDate is { } d ? $"Target {ChartText.Date(Day(d))} ({Days(d, today)})" : "No target date";
            var whenText = Label(when, 11, ChartText.MarkInk(mark, "Faint"), mono: true);
            whenText.Margin = new Thickness(0, 3, 0, 0);
            nextCell.Children.Add(whenText);
        }
        else nextCell.Children.Add(Label(r.Milestones.Count == 0 ? "No milestones" : "All milestones reached", 12.5, "Muted"));
        Cell(g, nextCell, NextColumn);

        var counts = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
        var openText = Label($"{open} open", 12, open > 0 ? "Ink" : "Faint", 500, mono: true);
        openText.HorizontalAlignment = HorizontalAlignment.Right;
        counts.Children.Add(openText);
        if (overdue > 0)
        {
            var late = Label($"{overdue} overdue", 11, "LateInk", 500, mono: true);
            late.HorizontalAlignment = HorizontalAlignment.Right;
            late.Margin = new Thickness(0, 3, 0, 0);
            counts.Children.Add(late);
        }
        Cell(g, counts, 6);
        var chevron = Label("›", 18, "Faint");
        chevron.HorizontalAlignment = HorizontalAlignment.Right;
        Cell(g, chevron, 7);

        var face = new SquircleBorder
        {
            Child = g, Padding = new Thickness(10, 12, 10, 12), CornerRadius = new CornerRadius(14), Background = Brushes.Transparent
        };
        var row = new Border
        {
            Child = face, Padding = new Thickness(0, 2, 0, 2), Background = Brushes.Transparent, Cursor = Cursors.Hand,
            BorderBrush = Ui.Colour("LineSoft"), BorderThickness = new Thickness(0, 1, 0, 0)
        };
        AutomationName(row, $"{r.Name}: {ChartText.Percent(r.Percent)} done. Opens its progress.");
        row.MouseEnter += (_, _) => face.Background = Ui.Colour("Hover");
        row.MouseLeave += (_, _) => face.Background = Brushes.Transparent;
        row.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            Open(id);
        };
        return row;
    }

    /// <summary>The planned line as the plan counts it: each milestone's share comes due on its target date.</summary>
    private static List<PlanPoint> Steps(List<Core.Services.PlanPoint> corners, DateOnly end)
    {
        var points = new List<PlanPoint>();
        for (var i = 0; i < corners.Count; i++)
        {
            if (i > 0) points.Add(new PlanPoint(Day(corners[i].Date.AddDays(-1)), corners[i - 1].Percent));
            points.Add(new PlanPoint(Day(corners[i].Date), corners[i].Percent));
        }
        if (corners.Count > 0 && corners[^1].Date < end) points.Add(new PlanPoint(Day(end), corners[^1].Percent));
        return points;
    }

    /// <summary>Leaves out the trend, then the next milestone, then the state, when the table is too narrow for them.</summary>
    private void Fit(double width)
    {
        if (width <= 0) return;
        // What the table needs with every column: the fixed ones, and the bar at its narrowest.
        var needed = Widths.Where(w => w > 0).Sum() + 136 + 16 + 20;
        var trend = width >= needed;
        var next = width >= needed - Widths[TrendColumn];
        var state = width >= needed - Widths[TrendColumn] - Widths[NextColumn];
        foreach (var g in _grids)
            foreach (var (column, shown) in new[] { (TrendColumn, trend), (NextColumn, next), (StateColumn, state) })
            {
                g.ColumnDefinitions[column].Width = new GridLength(shown ? Widths[column] : 0);
                foreach (UIElement child in g.Children)
                    if (Grid.GetColumn(child) == column) child.Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
            }
    }

    private static Grid RowGrid()
    {
        var g = new Grid();
        foreach (var w in Widths)
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = w < 0 ? new GridLength(1, GridUnitType.Star) : new GridLength(w) });
        g.ColumnDefinitions[1].MinWidth = 136;
        return g;
    }

    private void Open(long projectId) => _session.Go(projectId, TargetType.Milestone, 0);

    private void OpenMilestone(long milestoneId)
    {
        if (_milestoneProjects.TryGetValue(milestoneId, out var projectId)) _session.Go(projectId, TargetType.Milestone, milestoneId);
    }

    // ---- small parts ----

    private static DateTime Day(DateOnly d) => d.ToDateTime(TimeOnly.MinValue);

    private static MilestoneMark MarkOf(MilestoneState state) => state switch
    {
        MilestoneState.Reached => MilestoneMark.Reached,
        MilestoneState.Late => MilestoneMark.Late,
        MilestoneState.DueSoon => MilestoneMark.DueSoon,
        _ => MilestoneMark.Coming
    };

    /// <summary>Where a project stands against its plan, as a chip: behind in orange, ahead in green, otherwise grey.</summary>
    private static FrameworkElement PlanChip(double done, double planned)
    {
        var (text, tone) = ChartText.PlanState(done, planned);
        return Glance.Chip(text, tone switch { PlanTone.Behind => "Behind", PlanTone.Ahead => "On track", _ => "Not started" }, 12);
    }

    /// <summary>A milestone's marker, as the charts draw it: reached in ink, due in amber, late in orange, coming as an outline.</summary>
    private static SquircleBorder Marker(MilestoneMark mark) => new()
    {
        Width = 10, Height = 10, CornerRadius = new CornerRadius(3.6), VerticalAlignment = VerticalAlignment.Center,
        Background = mark == MilestoneMark.Coming ? Ui.Colour("Surface") : Ui.Colour(ChartText.MarkKey(mark)),
        BorderBrush = mark == MilestoneMark.Coming ? Ui.Colour("Faint") : null, BorderThickness = mark == MilestoneMark.Coming ? 1.5 : 0
    };

    /// <summary>A project's colour, as a small squircle.</summary>
    private static SquircleBorder Swatch(string key) => new()
    {
        Width = 10, Height = 10, CornerRadius = new CornerRadius(3.6), Background = Ui.Colour(key), VerticalAlignment = VerticalAlignment.Center
    };

    private static TextBlock Label(string text, double size, string key, int weight = 400, bool mono = false) => new()
    {
        Text = text, FontSize = size, Foreground = Ui.Colour(key), FontWeight = FontWeight.FromOpenTypeWeight(weight),
        FontFamily = Ui.Font(mono ? "MonoFont" : "UiFont"), TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center
    };

    private static TextBlock Caption(string text) => Label(text, 11, "Faint", 500, mono: true);

    private static Run Mono(string text, string key) => new(text) { FontFamily = Ui.Font("MonoFont"), FontSize = 11.5, Foreground = Ui.Colour(key) };

    private static StackPanel Stack(params UIElement[] items)
    {
        var stack = new StackPanel();
        foreach (var i in items) stack.Children.Add(i);
        return stack;
    }

    private static T Cell<T>(Grid grid, T element, int column) where T : UIElement
    {
        Grid.SetColumn(element, column);
        grid.Children.Add(element);
        return element;
    }

    private static void AutomationName(DependencyObject element, string name) =>
        System.Windows.Automation.AutomationProperties.SetName(element, name);

    /// <summary>A card's title row: the title, an optional legend beside it, and something on the right.</summary>
    private static DockPanel Head(string title, UIElement? legend, FrameworkElement? right)
    {
        var head = new DockPanel { LastChildFill = false, MinHeight = 30 };
        if (right is not null)
        {
            right.VerticalAlignment = VerticalAlignment.Center;
            Ui.Dock(head, right, Dock.Right);
        }
        Ui.Dock(head, Label(title, 15, "Ink", 600), Dock.Left);
        if (legend is not null) Ui.Dock(head, legend, Dock.Left);
        return head;
    }

    /// <summary>The legend of progress against plan: the done line and the dashed planned line.</summary>
    private static StackPanel Legend()
    {
        var legend = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(16, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        foreach (var (key, dashed, word) in new[] { ("Accent", false, "Marked done"), ("Muted", true, "Planned") })
        {
            legend.Children.Add(new System.Windows.Shapes.Line
            {
                X1 = 0, X2 = 16, Y1 = 0, Y2 = 0, Stroke = Ui.Colour(key), StrokeThickness = 2, Margin = new Thickness(0, 0, 6, 0),
                StrokeDashArray = dashed ? new DoubleCollection { 2, 1.5 } : null, VerticalAlignment = VerticalAlignment.Center
            });
            var label = Label(word, 12, "Muted");
            label.Margin = new Thickness(0, 0, 14, 0);
            legend.Children.Add(label);
        }
        return legend;
    }

    /// <summary>The legend of the milestone markers on the schedule.</summary>
    private static StackPanel MarkLegend()
    {
        var legend = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(16, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        foreach (var (mark, word) in new[] { (MilestoneMark.Reached, "Reached"), (MilestoneMark.DueSoon, "Due soon"), (MilestoneMark.Late, "Late"), (MilestoneMark.Coming, "Coming") })
        {
            var marker = Marker(mark);
            marker.Width = marker.Height = 9;
            marker.CornerRadius = new CornerRadius(3.4);
            marker.Margin = new Thickness(0, 0, 6, 0);
            legend.Children.Add(marker);
            var label = Label(word, 12, "Muted");
            label.Margin = new Thickness(0, 0, 14, 0);
            legend.Children.Add(label);
        }
        return legend;
    }
}
