using System.Text.RegularExpressions;

namespace ProjectFileTracker.Desktop;

/// <summary>
/// A project at a glance, read like an instrument panel (docs/ui_plan.md): five tiles (progress against plan, tasks,
/// the next milestone, time this week, mails), then progress against plan and what needs attention, the time spent,
/// the project's top folders and the latest entries of its timeline, and the general notes and dates. The project's
/// name, facts and notice are in the project bar above; this screen's buttons are put there too (<see cref="Actions"/>).
/// With All projects chosen it shows every project instead (OverviewAll.cs).
/// </summary>
/// <remarks>The screen is built once per reload. The bigger charts are kept and given new data.</remarks>
public sealed partial class OverviewView : DockPanel, IProjectView, IAllProjects, ISelects
{
    private const double Gap = 14;
    private readonly Session _session;
    private readonly ScrollViewer _scroll;
    private readonly Grid _actions = new();
    private readonly StackPanel _projectActions = new() { Orientation = Orientation.Horizontal };

    // One project
    private readonly UIElement _projectPart;
    private readonly Grid _tiles = new();
    private readonly ContentControl _progressBody = new() { Focusable = false, IsTabStop = false };
    private readonly Segmented _progressRange = Ui.Segmented("Weeks", "Project");
    private readonly ProgressChart _progressChart = new() { Caption = "Progress against plan" };
    private readonly StackPanel _attention = new();
    private readonly TextBlock _attentionCount = Parts.Note("");
    private readonly Segmented _period = Ui.Segmented("Week", "Last week", "Month");
    private readonly TextBlock _timeTotal = new();
    private readonly Button _hours;
    private readonly DayBars _days = new() { Caption = "Hours per day, last 4 weeks", ChartHeight = 170 };
    private readonly StackPanel _timeRows = new();
    private readonly ContentControl _folders = new() { Focusable = false, IsTabStop = false };
    private readonly StackPanel _latest = new();
    private readonly StackPanel _notes = new();
    private readonly TextBlock _description = new() { TextWrapping = TextWrapping.Wrap, FontSize = 13, Margin = new Thickness(0, 2, 0, 0) };
    private readonly StackPanel _about = new() { Margin = new Thickness(0, 0, 0, 12) };
    private readonly StackPanel _dates = new();
    private readonly NotesPanel _dateNotes;
    private readonly SquircleBorder _dateNotesHolder;
    private readonly Button _correctDate;
    private Project? _project;
    private long? _selectedDate;
    private List<ProjectFileTracker.Core.Services.PlanPoint> _curve = new();

    /// <summary>Set by the window: what the All projects buttons do.</summary>
    public Action? NewProject { get; init; }
    public Action? AddExisting { get; init; }
    public Action<ContextMenu>? Settings { get; init; }

    public OverviewView(Session session)
    {
        _session = session;
        _dateNotes = new NotesPanel(session);

        // The buttons in the project bar: one set for a project, one for All projects.
        var open = Ui.CapsuleButton("Open project folder", () => Ui.Open(Current.RootPath), "\uE8A7", primary: true);
        var locate = Ui.CapsuleButton("Locate folder…", Locate);
        locate.ToolTip = "Use this if the project folder was moved or the drive letter changed";
        var more = Ui.More("More", menu => Ui.Entry(menu, "Remove from app…", Remove));
        foreach (var b in new FrameworkElement[] { open, locate, more })
        {
            b.Margin = new Thickness(_projectActions.Children.Count == 0 ? 0 : 10, 0, 0, 0);
            _projectActions.Children.Add(b);
        }
        _actions.Children.Add(_projectActions);
        _actions.Children.Add(_allActions);
        BuildAllActions();

        _hours = Ui.CapsuleButton("", () => TimeActions.WorkingWeek(_session), small: true);
        _hours.Style = Ui.Look("Quiet");
        _hours.ToolTip = "The hours of your working week";
        _correctDate = Ui.CapsuleButton("Correct date…", CorrectDate, small: true);

        _projectPart = ProjectPart();
        _allPart = AllPart();
        var page = new Grid { Margin = new Thickness(Gap, Gap, 2, Gap) };
        page.Children.Add(_projectPart);
        page.Children.Add(_allPart);
        // The scroll bar takes the 12 px beside the page, so the cards end 20 px from the window's edge, as above.
        _scroll = new ScrollViewer
        {
            Content = page, VerticalScrollBarVisibility = ScrollBarVisibility.Visible, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Focusable = false
        };
        Children.Add(_scroll);

        _dateNotesHolder = new SquircleBorder
        {
            Child = _dateNotes, Background = Ui.Colour("Sunk"), BorderBrush = Ui.Colour("LineSoft"), BorderThickness = 1,
            CornerRadius = new CornerRadius(20), Padding = new Thickness(16, 14, 16, 14), Margin = new Thickness(22, 12, 22, 20),
            Visibility = Visibility.Collapsed
        };
        _progressRange.SelectedIndex = 1;
        _progressRange.Changed += _ => { if (_project is { } p) ShowProgress(p, Today); };
        _period.Changed += _ => { if (_project is { } p) ShowTime(p); };
        _progressChart.WeekClicked += _ => Go(TargetType.Milestone, 0);
        _progressChart.MilestoneClicked += id => Go(TargetType.Milestone, id);
        _days.DayClicked += _ => _session.OpenTimesheet();
    }

    /// <summary>This screen's buttons, for the project bar: Open project folder, Locate folder… and More; with All projects, New project.</summary>
    public UIElement Actions => _actions;

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Today);

    private Project Current => _project ?? throw new InvalidOperationException("Choose a project first.");

    private void Go(TargetType type, long id)
    {
        if (_project is { } p) _session.Go(p.Id, type, id);
    }

    // ---- building the page ----

    private UIElement ProjectPart()
    {
        var part = new StackPanel();
        part.Children.Add(TileRow(_tiles));

        // Progress against plan, and what needs attention.
        var legend = Parts.Legend((Parts.LegendLine("Accent", false), "Done"), (Parts.LegendLine("Muted", true), "Planned"));
        _progressRange.ToolTip = "The weeks around today, or the whole project";
        var progress = Parts.Card("Progress against plan", legend, _progressRange, _progressBody, new Thickness(8, 8, 14, 14));
        var attention = Parts.Card("Needs attention", null, _attentionCount, new FillScroll { Content = _attention, Cap = 230 }, new Thickness(0, 8, 0, 8));
        part.Children.Add(Spaced(new CardRow().Add(progress, 808, 520).Add(attention, 498, 340)));

        // Time spent, folders and the latest entries of the timeline.
        var log = Ui.CapsuleButton("Log time…", () => TimeActions.Log(_session, null, Current.Id, Current.Name), small: true);
        log.ToolTip = "Time spent on a task, or on something else such as a meeting";
        log.Margin = new Thickness(0, 0, 8, 0);
        var timeHead = new StackPanel { Orientation = Orientation.Horizontal };
        timeHead.Children.Add(log);
        timeHead.Children.Add(_period);
        var big = new DockPanel { Margin = new Thickness(22, 6, 22, 0) };
        _hours.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(_hours, Dock.Right);
        big.Children.Add(_hours);
        big.Children.Add(_timeTotal);
        var timeBody = new StackPanel();
        timeBody.Children.Add(big);
        _days.Margin = new Thickness(10, 10, 14, 4);
        timeBody.Children.Add(_days);
        timeBody.Children.Add(_timeRows);
        var time = Parts.Card("Time spent", null, timeHead, timeBody, new Thickness(0, 0, 0, 6));
        var folders = Parts.Card("Folders", null, Parts.Note("Open on the map"), _folders, new Thickness(16, 14, 16, 16));
        var latest = Parts.Card("Latest", null, Parts.Note("Timeline"), _latest, new Thickness(22, 12, 22, 12));
        part.Children.Add(Spaced(new CardRow().Add(time, 548, 430).Add(folders, 372, 300).Add(latest, 372, 300)));

        // General notes and dates.
        var write = Ui.CapsuleButton("Write note…", WriteNote, small: true);
        var notesBody = new StackPanel();
        notesBody.Children.Add(_about);
        notesBody.Children.Add(_notes);
        var warning = Parts.Label("Notes are stored without encryption. Do not keep passwords here.", 12, "Faint");
        warning.TextWrapping = TextWrapping.Wrap;
        warning.Margin = new Thickness(0, 4, 0, 0);
        notesBody.Children.Add(warning);
        var notes = Parts.Card("General notes", null, write, notesBody, new Thickness(22, 12, 22, 18));
        var add = Ui.CapsuleButton("Add date…", () => EditDate(null), small: true);
        _correctDate.Margin = new Thickness(0, 0, 8, 0);
        _correctDate.Visibility = Visibility.Collapsed;
        var dateHead = new StackPanel { Orientation = Orientation.Horizontal };
        dateHead.Children.Add(_correctDate);
        dateHead.Children.Add(add);
        var dateBody = new StackPanel();
        dateBody.Children.Add(Parts.Label("Inputs received, outputs given, Q&A submitted", 12, "Faint"));
        ((FrameworkElement)dateBody.Children[0]).Margin = new Thickness(22, 0, 22, 6);
        dateBody.Children.Add(_dates);
        var dateAll = new StackPanel();
        dateAll.Children.Add(dateBody);
        dateAll.Children.Add(_dateNotesHolderSlot);
        var dates = Parts.Card("Dates", null, dateHead, dateAll, new Thickness(0, 6, 0, 0));
        var last = new CardRow().Add(notes, 888, 380).Add(dates, 860, 380);
        part.Children.Add(last);
        return part;
    }

    private readonly ContentControl _dateNotesHolderSlot = new() { Focusable = false, IsTabStop = false };

    /// <summary>A row of cards with the gap under it.</summary>
    private static FrameworkElement Spaced(FrameworkElement row)
    {
        row.Margin = new Thickness(0, 0, 0, Gap);
        return row;
    }

    /// <summary>Five tiles side by side, sharing the width, 14 px apart.</summary>
    private static UIElement TileRow(Grid holder)
    {
        holder.Margin = new Thickness(0, 0, 0, Gap);
        return holder;
    }

    private static void PlaceTiles(Grid holder, IReadOnlyList<UIElement> tiles)
    {
        holder.Children.Clear();
        holder.ColumnDefinitions.Clear();
        for (var i = 0; i < tiles.Count; i++)
        {
            if (i > 0) holder.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Gap) });
            holder.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            Grid.SetColumn(tiles[i], holder.ColumnDefinitions.Count - 1);
            holder.Children.Add(tiles[i]);
        }
    }

    // ---- one project ----

    public void Reload(Project project)
    {
        var again = _project?.Id == project.Id;
        _project = project;
        _everything = false;
        _projectPart.Visibility = _projectActions.Visibility = Visibility.Visible;
        _allPart.Visibility = _allActions.Visibility = Visibility.Collapsed;
        if (!again)
        {
            _selectedDate = null;
            _scroll.ScrollToTop();
        }
        var t = _session.Tracker;
        var today = Today;
        var s = t.Summaries.Summary(project.Id, today);
        _curve = t.Charts.PlannedCurve(project.Id);
        ShowTiles(project, s, today);
        ShowProgress(project, today);
        ShowAttention(_attention, s.Attention, false);
        _attentionCount.Text = s.Attention.Count == 0 ? "" : Glance.Count(s.Attention.Count, "item", "items");
        ShowTime(project);
        ShowFolders(project);
        ShowLatest(project);
        ShowNotes(project);
        ShowDates(project);
    }

    /// <summary>The weeks of the progress chart: the whole project, or the 12 weeks around today.</summary>
    private List<ProgressWeek> Weeks(Project project, DateOnly today, bool whole)
    {
        var thisWeek = TimeService.Monday(today);
        DateOnly first, last;
        if (whole && _curve.Count > 0)
        {
            first = TimeService.Monday(_curve[0].Date);
            last = TimeService.Monday(_curve[^1].Date > today ? _curve[^1].Date : today);
        }
        else
        {
            first = thisWeek.AddDays(-7 * 8);
            last = thisWeek.AddDays(7 * 3);
        }
        var history = _session.Tracker.Charts.ProgressHistory(project.Id, first, last, today).ToDictionary(h => h.Monday);
        var weeks = new List<ProgressWeek>();
        for (var monday = first; monday <= last; monday = monday.AddDays(7))
        {
            var known = history.TryGetValue(monday, out var h);
            var at = known ? h!.At : monday.AddDays(6);
            weeks.Add(new ProgressWeek(Parts.At(monday), ChartService.PlannedOn(_curve, at), known ? h!.Percent : null));
        }
        return weeks;
    }

    private void ShowTiles(Project project, ProjectSummary s, DateOnly today)
    {
        var t = _session.Tracker;
        var p = s.Progress;

        // Progress: the figure, then a dot column a week (12 at most) with today's shortfall in orange.
        var weeks = _curve.Count > 0 ? Weeks(project, today, true) : Weeks(project, today, false).Where(w => w.Done.HasValue).ToList();
        var now = weeks.FindIndex(w => w.Start == Parts.At(TimeService.Monday(today)));
        var start = weeks.Count <= 12 ? 0 : Math.Clamp((now < 0 ? weeks.Count : now) - 8, 0, weeks.Count - 12);
        var columns = weeks.Skip(start).Take(12).Select(w =>
        {
            int Dots(double v) => (int)Math.Round(Math.Clamp(v, 0, 100) / 100 * 9);
            var tip = "Week of " + ChartText.Day(w.Start);
            var plan = _curve.Count > 0 ? $"\nPlanned {ChartText.Percent(w.Planned)}" : "";
            if (w.Done is not { } done) return new DotColumn(new[] { new DotSegment(Dots(w.Planned), "DotMid") }, Tip: tip, TipDetail: plan.TrimStart('\n'));
            var isNow = w.Start == Parts.At(TimeService.Monday(today));
            var segments = isNow
                ? new[] { new DotSegment(Dots(done), "Now"), new DotSegment(Math.Max(0, Dots(w.Planned) - Dots(done)), "Accent") }
                : new[] { new DotSegment(Dots(done), "Ink") };
            return new DotColumn(segments, Tip: tip, TipDetail: $"Marked done {ChartText.Percent(done)}{plan}");
        }).ToList();
        var progressDots = new DotColumns { Columns = columns, Rows = 9, Caption = "Progress per week, as marked done" };
        progressDots.ColumnClicked += _ => Go(TargetType.Milestone, 0);
        string footLeft, footRight, footKey;
        if (p.Planned is { } planned)
        {
            var (state, tone) = ChartText.PlanState(p.Percent, planned);
            footLeft = $"{ChartText.Percent(planned)} planned";
            footRight = state;
            footKey = tone switch { PlanTone.Behind => "LateInk", PlanTone.Ahead => "Ok", _ => "Ink" };
        }
        else (footLeft, footRight, footKey) = (p.Milestones.Count > 0 ? "No target dates" : p.Basis, "No plan", "Muted");
        var progress = Parts.Tile("Progress", "Against plan", new DotFigure { Text = ChartText.Percent(p.Percent) }, progressDots,
            footLeft, footRight, footKey, () => Go(TargetType.Milestone, 0));

        // Tasks: one block each.
        var blocks = t.Charts.TaskStates(project.Id, today).Select(b => new TaskBlock(b.Id, b.Title, b.State switch
        {
            TaskState.Done => TaskBlockState.Done, TaskState.Overdue => TaskBlockState.Overdue,
            TaskState.Cancelled => TaskBlockState.Cancelled, _ => TaskBlockState.Open
        }, b.State == TaskState.Overdue && b.DueDate is { } due ? Late(today.DayNumber - due.DayNumber)
            : b.State == TaskState.Open && b.DueDate is { } d ? "Due " + ChartText.Day(Parts.At(d)) : null)).ToList();
        UIElement taskChart;
        if (blocks.Count == 0) taskChart = Parts.TileEmpty("No tasks yet.");
        else
        {
            var chart = new TaskBlocks { Tasks = blocks, MaxRows = 3, Caption = "Tasks" };
            chart.TaskClicked += id => Go(TargetType.Task, id);
            taskChart = chart;
        }
        var cancelled = blocks.Count(b => b.State == TaskBlockState.Cancelled);
        var tasks = Parts.Tile("Tasks", "Open", new DotFigure { Text = s.OpenTasks.ToString(ChartText.Words) }, taskChart,
            $"{s.DoneTasks} done" + (cancelled > 0 ? $" · {cancelled} cancelled" : ""),
            s.OverdueTasks > 0 ? $"{s.OverdueTasks} overdue" : s.DueThisWeek > 0 ? $"{s.DueThisWeek} due this week" : "None overdue",
            s.OverdueTasks > 0 ? "LateInk" : s.DueThisWeek > 0 ? "WarnInk" : "Ink", () => Go(TargetType.Task, 0));

        // The next milestone: its tasks done, and every milestone on a dotted line with today.
        var marks = p.Milestones.Select(m => Parts.Milestone(m.Milestone, today)).OfType<ChartMilestone>().ToList();
        UIElement track;
        if (p.Milestones.Count == 0) track = Parts.TileEmpty("Add a milestone to see progress against plan.");
        else if (marks.Count == 0) track = Parts.TileEmpty("Give milestones a target date to see them here.");
        else
        {
            var line = new MilestoneTrack { Milestones = marks, Today = Parts.At(today), Caption = "Milestones" };
            line.MilestoneClicked += id => Go(TargetType.Milestone, id);
            track = line;
        }
        SquircleBorder next;
        if (s.NextMilestone is { } m)
        {
            var (when, key) = MilestoneService.State(m, today) == "Ready to mark reached" ? ("Ready to mark reached", "Ok") : Parts.When(m.Milestone, today);
            var (figure, label) = m.TotalTasks > 0 ? ($"{m.DoneTasks}/{m.TotalTasks}", "Tasks done")
                : m.Milestone.TargetDate is { } target ? ($"{Math.Abs(target.DayNumber - today.DayNumber)}d", target < today ? "Days late" : "Days to go")
                : ("-", "No tasks or date");
            next = Parts.Tile("Next milestone", m.Milestone.Name, new DotFigure { Text = figure, LitKey = key == "LateInk" ? "Accent" : "Ink" }, track,
                label, when, key, () => Go(TargetType.Milestone, m.Milestone.Id));
        }
        else
        {
            var reached = p.Milestones.Count;
            next = Parts.Tile("Next milestone", reached > 0 ? "All reached" : "None yet", new DotFigure { Text = $"{reached}/{reached}" }, track,
                reached > 0 ? "Milestones reached" : "No milestones", "", "Ink", () => Go(TargetType.Milestone, 0));
        }

        // Time this week: a dot column a day.
        var week = TimeService.Periods(today).Single(x => x.Name == "This week");
        var days = t.Charts.HoursByDay(project.Id, week.From, week.To);
        var minutes = days.Sum(d => d.Minutes);
        var time = TimeTile(days, minutes, week.From, week.To, today, t.HoursPerWeek, null);

        // Mails per week, the last 12 weeks.
        var monday = TimeService.Monday(today);
        var mailWeeks = t.Charts.MailsByWeek(project.Id, monday.AddDays(-77), today).Weeks;
        var mails = Parts.Tile("Mails", "Received and sent", new DotFigure { Text = s.Mails.ToString(ChartText.Words) }, MailDots(mailWeeks, monday, 9),
            s.LatestMail is { } latest ? "Latest " + ChartText.Day(Parts.At(latest)) : "No mails yet",
            s.MailsWithoutDetails > 0 ? $"{s.MailsWithoutDetails} need details" : s.Mails > 0 ? "Details filled in" : "",
            s.MailsWithoutDetails > 0 ? "WarnInk" : "Ink", () => Go(TargetType.Email, 0));

        PlaceTiles(_tiles, new UIElement[] { progress, tasks, next, time, mails });
    }

    private static string Late(int days) => days == 1 ? "1 day late" : $"{days} days late";

    /// <summary>The time tile, for a project or (with <paramref name="byProject"/>) stacked by project for all of them.</summary>
    private SquircleBorder TimeTile(List<DayMinutes> days, int minutes, DateOnly from, DateOnly to, DateOnly today, double hoursPerWeek,
        Func<DateOnly, List<(string Key, int Minutes)>>? byProject)
    {
        var rows = byProject is null ? 9 : 10;
        var most = days.Count == 0 ? 0 : days.Max(d => d.Minutes) / 60.0;
        // A dot is half an hour while a day fits; more when it does not.
        var unit = byProject is null ? Math.Max(0.5, Math.Ceiling(most / rows * 2) / 2) : Math.Max(1, Math.Ceiling(most / rows));
        int Dots(int m) => (int)Math.Round(m / 60.0 / unit);
        var columns = days.Select((d, i) =>
        {
            var isToday = d.Day == today;
            IReadOnlyList<DotSegment> segments = byProject is null
                ? d.Minutes > 0 ? new[] { new DotSegment(Math.Max(1, Dots(d.Minutes)), isToday ? "Now" : "Ink") } : Array.Empty<DotSegment>()
                : byProject(d.Day).Where(x => x.Minutes > 0).Select(x => new DotSegment(Math.Max(1, Dots(x.Minutes)), x.Key)).ToList();
            return new DotColumn(segments, "MTWTFSS"[i % 7].ToString(), isToday, ChartText.WeekDay(Parts.At(d.Day)),
                d.Minutes > 0 ? ChartText.Hours(d.Minutes / 60.0) : "No time logged", d.Day);
        }).ToList();
        var unitWords = unit == 0.5 ? "half an hour a dot" : unit == 1 ? "an hour a dot" : $"{unit:0.#} hours a dot";
        var chart = new DotColumns { Columns = columns, Rows = rows, Caption = (byProject is null ? "Hours per day, " : "Hours per day by project, ") + unitWords };
        chart.ColumnClicked += _ => _session.OpenTimesheet();
        var capacity = TimeService.Capacity(from, to, hoursPerWeek);
        return Parts.Tile("Time this week", Parts.Week(from, to), new DotFigure { Text = Parts.Clock(minutes) }, chart,
            capacity > 0 ? $"of {capacity:0.#} h working time" : "No working time set",
            capacity > 0 ? ChartText.Percent(100 * minutes / 60.0 / capacity) : "", "Ink", () => _session.OpenTimesheet());
    }

    /// <summary>Mails per week as dot columns, this week in the today colour.</summary>
    private static DotColumns MailDots(List<MailWeek> weeks, DateOnly thisWeek, int rows)
    {
        var most = weeks.Count == 0 ? 0 : weeks.Max(w => w.Mails);
        var unit = Math.Max(1, (int)Math.Ceiling(most / (double)rows));
        var columns = weeks.Select(w => new DotColumn(
            w.Mails > 0 ? new[] { new DotSegment(Math.Max(1, (int)Math.Round(w.Mails / (double)unit)), w.Monday == thisWeek ? "Now" : "Ink") } : Array.Empty<DotSegment>(),
            Tip: "Week of " + ChartText.Day(Parts.At(w.Monday)),
            TipDetail: Glance.Count(w.Mails, "mail", "mails") + (w.Mails > 0 ? $": {w.Received} received, {w.Sent} sent" : ""))).ToList();
        return new DotColumns { Columns = columns, Rows = rows, Caption = unit == 1 ? "Mails per week" : $"Mails per week, {unit} a dot" };
    }

    private void ShowProgress(Project project, DateOnly today)
    {
        if (_curve.Count == 0)
        {
            _progressRange.Visibility = Visibility.Collapsed;
            _progressBody.Content = Parts.Empty("\uE9D2", "Add a milestone with a target date to see progress against plan.", "Open progress",
                () => Go(TargetType.Milestone, 0));
            return;
        }
        _progressRange.Visibility = Visibility.Visible;
        var milestones = _session.Tracker.Milestones.List(project.Id).Select(m => Parts.Milestone(m, today)).OfType<ChartMilestone>().ToList();
        _progressChart.Weeks = Weeks(project, today, _progressRange.SelectedIndex == 1);
        _progressChart.Milestones = milestones;
        _progressChart.Today = Parts.At(today);
        _progressBody.Content = _progressChart;
    }

    /// <summary>Late and near tasks, late milestones, milestones ready to be marked reached, and mails without details.</summary>
    private void ShowAttention(StackPanel list, List<AttentionItem> items, bool withProject)
    {
        list.Children.Clear();
        if (items.Count == 0)
        {
            list.Children.Add(Parts.Empty("\uE73E", "Nothing needs attention. Tasks due within a week and late milestones show here."));
            return;
        }
        var keys = withProject ? _session.Tracker.Projects.List().Select((p, i) => (p.Id, i)).ToDictionary(x => x.Id, x => x.i) : null;
        var first = true;
        foreach (var item in items.Take(40))
        {
            var row = new DockPanel();
            var chip = Parts.AttentionChip(item);
            DockPanel.SetDock(chip, Dock.Right);
            row.Children.Add(chip);
            if (withProject)
            {
                var tag = new StackPanel { Orientation = Orientation.Horizontal, Width = 44, VerticalAlignment = VerticalAlignment.Center, ToolTip = item.ProjectName };
                if (item.ProjectId is { } id)
                {
                    tag.Children.Add(Parts.Swatch(keys!.TryGetValue(id, out var at) ? ProjectHues.Key(at) : "Faint", size: 8));
                    tag.Children.Add(Parts.Label(ProjectHues.Code(item.ProjectName), 11.5, "Muted", mono: true));
                }
                else tag.Children.Add(Parts.Label("\u2013", 11.5, "Faint", mono: true));
                DockPanel.SetDock(tag, Dock.Left);
                row.Children.Add(tag);
            }
            var kind = Parts.Label(Parts.Kind(item.Type), 11.5, "Faint", mono: true);
            kind.Width = withProject ? 88 : 80;
            DockPanel.SetDock(kind, Dock.Left);
            row.Children.Add(kind);
            var what = Parts.Label(item.What, 13.5, "Ink");
            what.ToolTip = item.What;
            row.Children.Add(what);
            list.Children.Add(Parts.Row(row, first, () => _session.Go(item.ProjectId, item.Type, item.Id),
                withProject ? new Thickness(18, 11, 18, 11) : new Thickness(22, 12, 22, 12)));
            first = false;
        }
    }

    private void ShowTime(Project project)
    {
        var t = _session.Tracker;
        var today = Today;
        var periods = TimeService.Periods(today);
        var (name, words) = _period.SelectedIndex switch { 1 => ("Last week", "last week"), 2 => ("This month", "this month"), _ => ("This week", "this week") };
        var (_, from, to) = periods.Single(p => p.Name == name);
        var totals = t.Time.Totals(project.Id, from, to);
        var minutes = totals.Sum(x => x.Minutes);
        var capacity = TimeService.Capacity(from, to, t.HoursPerWeek);
        var share = capacity > 0 ? $" · {ChartText.Percent(100 * minutes / 60.0 / capacity)} of {capacity:0.#} h" : "";
        var figure = Parts.Figure(ChartText.Hours(minutes / 60.0), $"  {words}{share}");
        _timeTotal.Inlines.Clear();
        _timeTotal.Inlines.AddRange(figure.Inlines.ToList());
        _timeTotal.FontFamily = figure.FontFamily;
        _timeTotal.TextTrimming = TextTrimming.CharacterEllipsis;
        _hours.Content = $"{t.HoursPerWeek:0.##} h a week…";

        var monday = TimeService.Monday(today);
        _days.Days = t.Charts.HoursByDay(project.Id, monday.AddDays(-21), monday.AddDays(6))
            .Select(d => new DayHours(Parts.At(d.Day), d.Minutes / 60.0)).ToList();
        _days.Today = Parts.At(today);

        _timeRows.Children.Clear();
        if (totals.Count == 0)
        {
            var none = Parts.Label($"No time logged {words}. Start the timer on a task, or log time by hand.", 12.5, "Muted");
            none.TextWrapping = TextWrapping.Wrap;
            _timeRows.Children.Add(Parts.Row(none, false, null, new Thickness(22, 12, 22, 12)));
            return;
        }
        const int shown = 4;
        foreach (var total in totals.Take(totals.Count > shown ? shown - 1 : shown))
        {
            var row = new DockPanel();
            var hours = Parts.Label(Hours(total.Minutes), 12, "Ink", mono: true);
            hours.Width = 92;
            hours.TextAlignment = TextAlignment.Right;
            DockPanel.SetDock(hours, Dock.Right);
            var percent = minutes > 0 ? 100.0 * total.Minutes / minutes : 0;
            var bar = new BulletBar
            {
                Done = percent, FillKey = "Accent", Width = 90, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0),
                TipTitle = total.Title, TipDetail = $"{ChartText.Hours(total.Minutes / 60.0)}, {ChartText.Percent(percent)} of the time {words}"
            };
            DockPanel.SetDock(bar, Dock.Right);
            row.Children.Add(hours);
            row.Children.Add(bar);
            var title = Parts.Label(total.Title, 13.5, total.TaskId is null ? "Muted" : "Ink");
            title.ToolTip = total.Title;
            row.Children.Add(title);
            Action? open = total.TaskId is { } id && t.Tasks.Exists(id) ? () => _session.Go(total.ProjectId, TargetType.Task, id) : null;
            _timeRows.Children.Add(Parts.Row(row, false, open, new Thickness(22, 10, 22, 10)));
        }
        if (totals.Count > shown)
        {
            var rest = totals.Skip(shown - 1).ToList();
            var row = new DockPanel();
            var hours = Parts.Label(Hours(rest.Sum(r => r.Minutes)), 12, "Muted", mono: true);
            DockPanel.SetDock(hours, Dock.Right);
            row.Children.Add(hours);
            row.Children.Add(Parts.Label($"{rest.Count} more on the timesheet", 13.5, "Muted"));
            _timeRows.Children.Add(Parts.Row(row, false, () => _session.OpenTimesheet(), new Thickness(22, 10, 22, 10), "Open the timesheet"));
        }
    }

    /// <summary>"6 h 15 min", "4 h 05 min": minutes in two places, so the times line up.</summary>
    private static string Hours(int minutes) => ChartText.Hours(minutes / 60.0);

    private void ShowFolders(Project project)
    {
        var folders = _session.Tracker.Charts.TopFolders(project.Id);
        if (folders.Count == 0)
        {
            _folders.Content = Parts.Empty("\uE8B7", "No folders in the project folder yet.", "Open project folder", () => Ui.Open(project.RootPath));
            return;
        }
        var grid = new System.Windows.Controls.Primitives.UniformGrid { Columns = 3 };
        const int room = 9;
        var shown = folders.Count > room ? folders.Take(room - 1).ToList() : folders;
        foreach (var f in shown)
        {
            var count = f.Present > 0 ? Glance.Count(f.Present, "file", "files") : f.Subfolders > 0 ? Glance.Count(f.Subfolders, "folder", "folders") : "Empty";
            var tip = f.FullPath + (f.Missing > 0 ? $"\n{f.Missing} missing" : "") + "\nClick to open it on the map";
            grid.Children.Add(FolderTile(new FolderIcon { HasFiles = f.Present > 0 || f.Subfolders > 0 }, f.Name, count, tip,
                () => _session.Go(project.Id, TargetType.Folder, f.Id)));
        }
        if (folders.Count > room)
        {
            var more = Parts.Label($"+{folders.Count - shown.Count}", 26, "Muted", 600);
            more.Height = 60;
            more.HorizontalAlignment = HorizontalAlignment.Center;
            grid.Children.Add(FolderTile(more, "More folders", "on the map", "Open the project on the map",
                () => _session.Go(project.Id, TargetType.Folder, folders[room - 1].Id)));
        }
        _folders.Content = grid;
    }

    private static UIElement FolderTile(FrameworkElement picture, string name, string count, string tip, Action click)
    {
        var stack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
        picture.HorizontalAlignment = HorizontalAlignment.Center;
        stack.Children.Add(picture);
        var n = Parts.Label(name, 13, "Ink", 500);
        n.Margin = new Thickness(0, 8, 0, 0);
        n.HorizontalAlignment = HorizontalAlignment.Center;
        var c = Parts.Label(count, 11, "Faint", mono: true);
        c.HorizontalAlignment = HorizontalAlignment.Center;
        stack.Children.Add(n);
        stack.Children.Add(c);
        var tile = new SquircleBorder
        {
            Child = stack, Padding = new Thickness(4, 10, 4, 10), Margin = new Thickness(3, 2, 3, 2), CornerRadius = new CornerRadius(20),
            Background = Brushes.Transparent, BorderThickness = 1, ToolTip = tip
        };
        tile.MouseEnter += (_, _) => { tile.Background = Ui.Colour("Sunk"); tile.BorderBrush = Ui.Colour("LineSoft"); };
        tile.MouseLeave += (_, _) => { tile.Background = Brushes.Transparent; tile.BorderBrush = null; };
        Parts.Clickable(tile, click);
        return tile;
    }

    /// <summary>The newest entries of the project's timeline, as nodes joined by a line; the newest is filled.</summary>
    private void ShowLatest(Project project)
    {
        var t = _session.Tracker;
        _latest.Children.Clear();
        var entries = t.Timeline.List(project.Id).Take(5).ToList();
        if (entries.Count == 0)
        {
            _latest.Children.Add(Parts.Empty("\uE81C", "Nothing recorded yet."));
            return;
        }
        for (var i = 0; i < entries.Count; i++)
        {
            var e = entries[i];
            var newest = i == 0;
            var node = new SquircleBorder
            {
                Width = 31, Height = 31, CornerRadius = new CornerRadius(11), BorderThickness = newest ? 0 : 1, BorderBrush = Ui.Colour("Line"),
                Background = Ui.Colour(newest ? "Ink" : "Sunk"), VerticalAlignment = VerticalAlignment.Top,
                Child = new TextBlock
                {
                    Text = Glyph(e.Kind), FontFamily = Ui.Font("IconFont"), FontSize = 14, Foreground = Ui.Colour(newest ? "Surface" : "Muted"),
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
                }
            };
            var left = new Grid { Width = 31, Margin = new Thickness(0, 0, 12, 0) };
            if (i < entries.Count - 1)
                left.Children.Add(new Border { Width = 1, Background = Ui.Colour("Line"), Margin = new Thickness(0, 34, 0, -2), HorizontalAlignment = HorizontalAlignment.Center });
            left.Children.Add(node);
            var head = new DockPanel();
            var when = Parts.Label(When(e), 11.5, "Faint", mono: true);
            when.Margin = new Thickness(8, 0, 0, 0);
            DockPanel.SetDock(when, Dock.Right);
            head.Children.Add(when);
            head.Children.Add(Parts.Label(Words(e.Kind), 12, "Faint"));
            var body = new StackPanel { Margin = new Thickness(0, 1, 0, 14) };
            body.Children.Add(head);
            var item = Parts.Label(e.ItemName.Length > 0 ? e.ItemName : e.Summary, 13.5, "Ink", 500);
            body.Children.Add(item);
            var row = new DockPanel { Background = Brushes.Transparent, ToolTip = $"{e.LabelText} {e.TimeText}\n{e.ItemName}: {e.Summary}".TrimEnd(' ', ':') };
            DockPanel.SetDock(left, Dock.Left);
            row.Children.Add(left);
            row.Children.Add(body);
            if (Opens(e) is { } open) Parts.Clickable(row, open);
            _latest.Children.Add(row);
        }
    }

    /// <summary>What a timeline entry opens: its task, mail, milestone, folder, file or date; nothing for one that is gone.</summary>
    private Action? Opens(TimelineEntry e)
    {
        var t = _session.Tracker;
        if (e.TargetType == TargetType.Project) return null;
        if (e.TargetType == TargetType.Task && !t.Tasks.Exists(e.TargetId)) return null;
        if (e.Kind is EventKind.TimeDeleted) return null;
        return () => _session.Go(e.ProjectId, e.TargetType, e.TargetId);
    }

    /// <summary>"Fri 18 Dec, 16:40" for a recorded or detected time; "Sat 28 Nov" for an entered date.</summary>
    private static string When(TimelineEntry e) => e.EnteredDate is { } d
        ? d.ToString("ddd d MMM", ChartText.Words)
        : e.EventTimeUtc!.Value.ToLocalTime().ToString("ddd d MMM, HH:mm", ChartText.Words);

    private static string Words(EventKind kind)
    {
        var spaced = Regex.Replace(kind.ToString(), "(?<=[a-z])(?=[A-Z])", " ").ToLowerInvariant();
        return char.ToUpperInvariant(spaced[0]) + spaced[1..];
    }

    private static string Glyph(EventKind kind) => kind switch
    {
        EventKind.TaskCompleted or EventKind.MilestoneReached or EventKind.MatchConfirmed => "\uE73E",
        EventKind.TaskCreated or EventKind.TaskEdited or EventKind.TaskStarted or EventKind.TaskDeleted => "\uE73A",
        EventKind.EmailAdded or EventKind.EmailUpdated or EventKind.SectionAdded or EventKind.MailFolderChosen => "\uE715",
        EventKind.NoteAdded or EventKind.NoteCorrected => "\uE70B",
        EventKind.MilestoneAdded or EventKind.MilestoneEdited => "\uE7C1",
        EventKind.TimeLogged or EventKind.TimeDeleted => "\uE823",
        EventKind.DateEntered or EventKind.DateCorrected => "\uE787",
        EventKind.FolderAdded or EventKind.FolderRenamed or EventKind.FolderMoved or EventKind.FolderMissing or EventKind.FolderFound => "\uE8B7",
        EventKind.ScanWarning => "\uE7BA",
        _ => "\uE8A5"
    };

    // ---- general notes ----

    private void ShowNotes(Project project)
    {
        _about.Children.Clear();
        _about.Visibility = project.Description.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (project.Description.Length > 0)
        {
            _about.Children.Add(Parts.Label("Description", 11.5, "Faint", mono: true));
            _description.Text = project.Description;
            _description.Foreground = Ui.Colour("Ink");
            _about.Children.Add(_description);
        }
        _notes.Children.Clear();
        var notes = _session.Tracker.Notes.For(TargetType.Project, project.Id);
        if (notes.Count == 0)
        {
            _notes.Children.Add(Parts.Empty("\uE70B", "No general notes yet. Keep VM details, guidelines and other notes about the project here.",
                "Write note…", WriteNote));
            return;
        }
        foreach (var note in notes)
        {
            var head = new DockPanel();
            var correct = Ui.CapsuleButton("Correct", () => Correct(note), small: true);
            correct.Style = Ui.Look("Quiet");
            correct.ToolTip = "The note stays as it is. Your correction is added as a new note.";
            correct.Margin = new Thickness(8, -4, -8, 0);
            DockPanel.SetDock(correct, Dock.Right);
            head.Children.Add(correct);
            var heading = "Recorded " + note.RecordedAtUtc.ToLocalTime().ToString("d MMM yyyy, HH:mm", ChartText.Words);
            if (note.CorrectsNoteId is { } original && notes.FirstOrDefault(n => n.Id == original) is { } was)
                heading += " · corrects the note of " + was.RecordedAtUtc.ToLocalTime().ToString("d MMM yyyy, HH:mm", ChartText.Words);
            head.Children.Add(Parts.Label(heading, 12, "Faint"));
            var body = Ui.ReadOnly();
            body.Text = note.Body;
            body.Margin = new Thickness(0, 4, 0, 0);
            var stack = new StackPanel();
            stack.Children.Add(head);
            stack.Children.Add(body);
            _notes.Children.Add(new SquircleBorder
            {
                Child = stack, Background = Ui.Colour("Sunk"), BorderBrush = Ui.Colour("LineSoft"), BorderThickness = 1,
                CornerRadius = new CornerRadius(20), Padding = new Thickness(16, 12, 16, 10), Margin = new Thickness(0, 0, 0, 10)
            });
        }
    }

    private void WriteNote()
    {
        var project = Current;
        var dialog = new FormDialog("Write note", 560);
        dialog.AddHint("A general note about the project, such as VM details or guidelines. Notes are stored without encryption. Do not keep passwords here.");
        var body = dialog.AddText("Note", "", true);
        if (dialog.Run(() => _session.Tracker.Notes.Add(project.Id, TargetType.Project, project.Id, body.Text))) _session.Refresh();
    }

    private void Correct(Note note)
    {
        var dialog = new FormDialog("Correct note");
        dialog.AddHint("The original note stays visible. Your correction is added as a new note.");
        var body = dialog.AddText("Corrected text", note.Body, true);
        if (dialog.Run(() => _session.Tracker.Notes.Add(note.ProjectId, note.TargetType, note.TargetId, body.Text, note.Id))) _session.Refresh();
    }

    // ---- dates ----

    public void Select(long id)
    {
        _selectedDate = id;
        if (_project is { } p) ShowDates(p);
        var row = _dates.Children.OfType<FrameworkElement>().FirstOrDefault(r => Equals(r.Tag, id));
        row?.BringIntoView();
    }

    private void ShowDates(Project project)
    {
        var t = _session.Tracker;
        var list = t.Dates.List(project.Id);
        if (_selectedDate is { } chosen && list.All(d => d.Id != chosen)) _selectedDate = null;
        var names = t.Files.Files(project.Id).ToDictionary(f => f.Id, f => f.FileName);
        _dates.Children.Clear();
        if (list.Count == 0)
            _dates.Children.Add(Parts.Empty("\uE787", "No dates yet. Record when inputs came in, outputs went out or Q&A was submitted.", "Add date…", () => EditDate(null)));
        var first = true;
        foreach (var d in list)
        {
            var row = new DockPanel();
            var recorded = Parts.Label("Recorded " + d.RecordedAtUtc.ToLocalTime().ToString("d MMM, HH:mm", ChartText.Words), 11.5, "Faint", mono: true);
            recorded.Margin = new Thickness(10, 0, 0, 0);
            DockPanel.SetDock(recorded, Dock.Right);
            row.Children.Add(recorded);
            var state = d.IsCorrected ? "Replaced" : d.CorrectsId is null ? null : "Correction";
            if (state is not null)
            {
                var chip = Ui.StatusChip(state, "plain", true);
                chip.Margin = new Thickness(10, 0, 0, 0);
                DockPanel.SetDock(chip, Dock.Right);
                row.Children.Add(chip);
            }
            var date = Parts.Label(Parts.At(d.EnteredDate).ToString("d MMM yyyy", ChartText.Words), 12.5, "Ink", mono: true);
            date.Width = 120;
            DockPanel.SetDock(date, Dock.Left);
            row.Children.Add(date);
            var what = d.Kind + (d.TrackedFileId is { } f && names.TryGetValue(f, out var file) ? "  ·  " + file : "");
            var label = Parts.Label(what, 13.5, "Ink");
            label.ToolTip = what;
            row.Children.Add(label);
            var selected = d.Id == _selectedDate;
            var id = d.Id;
            var holder = Parts.Row(row, first, () => { _selectedDate = selected ? null : id; ShowDates(project); }, new Thickness(22, 12, 22, 12),
                selected ? "Click to close its notes" : "Click to see its notes");
            holder.Tag = id;
            if (selected) holder.Background = Ui.Colour("Chosen");
            if (d.IsCorrected) holder.Opacity = 0.6;
            _dates.Children.Add(holder);
            first = false;
        }
        var chosenRow = list.FirstOrDefault(x => x.Id == _selectedDate);
        _correctDate.Visibility = chosenRow is null ? Visibility.Collapsed : Visibility.Visible;
        _dateNotesHolderSlot.Content = chosenRow is null ? null : _dateNotesHolder;
        _dateNotesHolder.Visibility = chosenRow is null ? Visibility.Collapsed : Visibility.Visible;
        if (chosenRow is not null)
            _dateNotes.SetTarget(project.Id, TargetType.DatedEvent, chosenRow.Id, $"Notes: {chosenRow.Kind}, {Time.Show(chosenRow.EnteredDate)}");
        else _dateNotes.Clear("Select a date to see its notes");
    }

    private void CorrectDate()
    {
        if (_selectedDate is not { } id) { Ui.Info("Select the date to correct."); return; }
        EditDate(_session.Tracker.Dates.List(Current.Id).Single(d => d.Id == id));
    }

    private void EditDate(DatedEvent? original)
    {
        var project = Current;
        var dialog = new FormDialog(original is null ? "Add dated event" : "Correct date");
        var kind = dialog.AddEditableChoice("What", DatedEventService.CommonKinds, original?.Kind ?? DatedEventService.CommonKinds[0]);
        var date = dialog.AddDate("Date", original?.EnteredDate ?? DateOnly.FromDateTime(DateTime.Today));
        var files = new[] { new Choice<long?>(null, "No file") }.Concat(_session.Tracker.Files.Files(project.Id)
            .Select(f => new Choice<long?>(f.Id, Path.GetRelativePath(project.RootPath, f.CurrentPath))));
        var file = dialog.AddChoice("Linked file (optional)", files, original?.TrackedFileId);
        var note = dialog.AddText("Note (optional)", "", true);
        if (dialog.Run(() => _session.Tracker.Dates.Add(project.Id, kind.Text,
                Ui.Date(date) ?? throw new ArgumentException("Choose a date."), note.Text, FormDialog.Value<long?>(file), original?.Id)))
            _session.Refresh();
    }

    // ---- the project's own buttons ----

    private void Locate()
    {
        var dialog = new FormDialog("Locate project folder");
        dialog.AddHint("Use this if the project folder was moved or the drive letter changed.");
        var path = dialog.AddFolderPath("New location of the project folder");
        var project = Current;
        if (dialog.Run(() => _session.Tracker.Projects.LocateRoot(project.Id, path.Text))) _session.Refresh();
    }

    private void Remove()
    {
        var project = Current;
        if (!Ui.Ask($"Remove \"{project.Name}\" from the app?\n\nNo files or folders on disk are deleted.")) return;
        _session.Tracker.Projects.Remove(project.Id);
        _session.Refresh();
    }
}
