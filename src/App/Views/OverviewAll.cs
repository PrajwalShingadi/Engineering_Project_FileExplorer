namespace ProjectFileTracker.Desktop;

/// <summary>
/// The Overview with All projects chosen: five tiles across every project, a card for each project (small multiples of
/// progress against plan), the schedule, the workload, the activity of the last 12 weeks, and what needs attention in
/// every project and in the general tasks.
/// </summary>
public sealed partial class OverviewView
{
    private readonly UIElement _allPart;
    private readonly StackPanel _allActions = new() { Orientation = Orientation.Horizontal, Visibility = Visibility.Collapsed };
    private readonly Grid _allTiles = new();
    private readonly System.Windows.Controls.Primitives.UniformGrid _projectCards = new() { Columns = 5, Margin = new Thickness(-Gap / 2, 0, -Gap / 2, Gap) };
    private readonly ScheduleChart _schedule = new() { Caption = "Schedule" };
    private readonly ContentControl _scheduleBody = new() { Focusable = false, IsTabStop = false };
    private readonly WeekStacks _workload = new() { Caption = "Workload" };
    private readonly ContentControl _workloadLegend = new() { Focusable = false, IsTabStop = false };
    private readonly ActivityMatrix _activity = new() { Caption = "Hours logged a week", HorizontalAlignment = HorizontalAlignment.Left };
    private readonly StackPanel _allAttention = new();
    private readonly TextBlock _allAttentionCount = Parts.Note("");
    private readonly ContentControl _generalTasks = new() { Focusable = false, IsTabStop = false };
    private bool _everything;

    private void BuildAllActions()
    {
        var create = Ui.CapsuleButton("New project", () => NewProject?.Invoke(), "\uE710", primary: true);
        var existing = Ui.CapsuleButton("Existing project folder…", () => AddExisting?.Invoke());
        existing.ToolTip = "Add a project folder you already have";
        existing.Margin = new Thickness(10, 0, 0, 0);
        _allActions.Children.Add(create);
        _allActions.Children.Add(existing);
        var more = Ui.More("More", menu => Settings?.Invoke(menu));
        more.Margin = new Thickness(10, 0, 0, 0);
        _allActions.Children.Add(more);
    }

    private UIElement AllPart()
    {
        var part = new StackPanel { Visibility = Visibility.Collapsed };
        part.Children.Add(TileRow(_allTiles));
        part.Children.Add(_projectCards);

        var legend = Parts.Legend((Parts.Swatch("Ink"), "Reached"), (Parts.Swatch("Soon"), "Due soon"), (Parts.Swatch("Accent"), "Late"),
            (Parts.Swatch("Faint", outline: true), "Coming"));
        var schedule = Parts.Card("Schedule", legend, Parts.Note("From the day each project was added to its last milestone"), _scheduleBody,
            new Thickness(22, 14, 22, 16));
        part.Children.Add(Spaced(schedule));

        _workload.Margin = new Thickness(0);
        var workload = Parts.Card("Workload", _workloadLegend, null, _workload, new Thickness(10, 10, 14, 12));
        var activity = Parts.Card("Activity", null, Parts.Note("Hours logged a week"), new ScrollViewer
        {
            Content = _activity, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false
        }, new Thickness(22, 16, 22, 14));
        var attentionBody = new DockPanel();
        DockPanel.SetDock(_generalTasks, Dock.Bottom);
        attentionBody.Children.Add(_generalTasks);
        attentionBody.Children.Add(new FillScroll { Content = _allAttention, Cap = 300 });
        var attention = Parts.Card("Needs attention", null, _allAttentionCount, attentionBody, new Thickness(0, 6, 0, 6));
        part.Children.Add(new CardRow().Add(workload, 420, 360).Add(activity, 400, 360).Add(attention, 472, 380));
        _schedule.ProjectClicked += id => _session.Go(id, TargetType.Project, 0);
        _schedule.MilestoneClicked += id => GoMilestone(id);
        _workload.WeekClicked += _ => _session.OpenTimesheet();
        _activity.CellClicked += (id, _) => _session.Go(id, TargetType.Project, 0);
        return part;
    }

    private void GoMilestone(long id)
    {
        if (_session.Tracker.Projects.List().FirstOrDefault(p => _session.Tracker.Milestones.List(p.Id).Any(m => m.Id == id)) is { } project)
            _session.Go(project.Id, TargetType.Milestone, id);
    }

    public void ReloadAll()
    {
        if (!_everything) _scroll.ScrollToTop();
        _everything = true;
        _projectPart.Visibility = _projectActions.Visibility = Visibility.Collapsed;
        _allPart.Visibility = _allActions.Visibility = Visibility.Visible;
        var t = _session.Tracker;
        var today = Today;
        var all = t.Summaries.All(today);
        var projects = t.Projects.List();
        var hue = projects.Select((p, i) => (p.Id, Key: ProjectHues.Key(i))).ToDictionary(x => x.Id, x => x.Key);
        var codes = projects.ToDictionary(p => p.Id, p => ProjectHues.Code(p.Name));
        var summaries = projects.ToDictionary(p => p.Id, p => t.Summaries.Summary(p.Id, today));
        var week = TimeService.Periods(today).Single(x => x.Name == "This week");
        var entries = t.Time.Entries(null, week.From, week.To, everything: true);
        var now = DateTime.UtcNow;

        ShowAllTiles(all, projects, hue, codes, summaries, week.From, week.To, entries, today, now);
        ShowProjectCards(all, hue, codes, summaries, entries, today, now);
        ShowSchedule(projects, hue, today);
        ShowWorkload(projects, hue, codes, today);
        ShowAttention(_allAttention, all.Attention, true);
        _allAttentionCount.Text = all.Attention.Count == 0 ? "" : Glance.Count(all.Attention.Count, "item", "items");
        var general = Parts.Label(all.OpenGeneralTasks == 0 ? "No open general tasks" : Glance.Count(all.OpenGeneralTasks, "general task", "general tasks") + " open",
            12.5, "Muted");
        var open = Parts.Label("Open", 12.5, "Ink", 500);
        DockPanel.SetDock(open, Dock.Right);
        var row = new DockPanel();
        row.Children.Add(open);
        row.Children.Add(general);
        _generalTasks.Content = Parts.Row(row, false, () => _session.Go(null, TargetType.Task, 0), new Thickness(18, 11, 18, 11),
            "Tasks that belong to no project, such as a timesheet or a course");
    }

    private void ShowAllTiles(AllSummary all, List<Project> projects, Dictionary<long, string> hue, Dictionary<long, string> codes,
        Dictionary<long, ProjectSummary> summaries, DateOnly from, DateOnly to, List<TimeEntry> entries, DateOnly today, DateTime now)
    {
        var t = _session.Tracker;
        var shown = all.Projects.Take(12).ToList();
        var groups = shown.Count <= 6 ? 3 : 1;

        // Progress: done in ink and the shortfall against plan in orange, per project.
        var progress = new DotColumns
        {
            Rows = 10, DotsPerColumn = groups, DotRadius = groups == 3 ? 2.7 : 2.6, Caption = "Progress per project",
            Columns = shown.Select(r =>
            {
                var p = r.Progress;
                var a = (int)Math.Round(Math.Clamp(p.Percent, 0, 100) / 10);
                var pl = p.Planned is { } x ? (int)Math.Round(Math.Clamp(x, 0, 100) / 10) : a;
                var segments = pl > a ? new[] { new DotSegment(a, "Ink"), new DotSegment(pl - a, "Accent") } : new[] { new DotSegment(a, "Ink") };
                return new DotColumn(segments, codes[r.Project.Id], Tip: $"{codes[r.Project.Id]} · {r.Project.Name}",
                    TipDetail: $"{ChartText.Percent(p.Percent)} done" + (p.Planned is { } y ? $", {ChartText.Percent(y)} planned" : ", no plan"), Tag: r.Project.Id);
            }).ToList()
        };
        progress.ColumnClicked += c => _session.Go((long)c.Tag!, TargetType.Project, 0);
        var tones = all.Projects.Where(r => r.Progress.Planned is not null).Select(r => ChartText.PlanState(r.Progress.Percent, r.Progress.Planned!.Value).Tone).ToList();
        var behind = tones.Count(x => x == PlanTone.Behind);
        var ahead = tones.Count(x => x == PlanTone.Ahead);
        var onPlan = tones.Count(x => x == PlanTone.OnPlan);
        var progressTile = Parts.Tile("Progress", "Each project against plan", new DotFigure { Text = all.Projects.Count.ToString(ChartText.Words) }, progress,
            ahead > 0 ? $"{ahead} ahead" : $"{onPlan} on plan", behind > 0 ? $"{behind} behind plan" : "None behind plan", behind > 0 ? "LateInk" : "Ink", null, 100);

        // Open tasks per project, overdue in orange; general tasks last.
        var openRows = shown.Select(r => (Label: codes[r.Project.Id], Name: r.Project.Name, Open: r.OpenTasks, Overdue: r.OverdueTasks, Id: (long?)r.Project.Id)).ToList();
        var generalTasks = t.Tasks.General().Where(x => x.IsOpen).ToList();
        if (generalTasks.Count > 0)
            openRows.Add(("\u2013", "General tasks", generalTasks.Count, generalTasks.Count(x => x.IsOverdueOn(today)), null));
        var most = openRows.Count == 0 ? 0 : openRows.Max(r => r.Open);
        var unit = Math.Max(1, (int)Math.Ceiling(most / 10.0));
        int Dots(int n) => n == 0 ? 0 : Math.Max(1, (int)Math.Round(n / (double)unit));
        var taskDots = new DotColumns
        {
            Rows = 10, DotsPerColumn = openRows.Count <= 6 ? 3 : 1, DotRadius = 2.7, Caption = unit == 1 ? "Open tasks per project" : $"Open tasks per project, {unit} a dot",
            Columns = openRows.Select(r => new DotColumn(new[] { new DotSegment(Dots(r.Open) - Dots(r.Overdue), "DotMid"), new DotSegment(Dots(r.Overdue), "Accent") },
                r.Label, Tip: r.Id is null ? r.Name : $"{r.Label} · {r.Name}", TipDetail: r.Overdue > 0 ? $"{r.Open} open, {r.Overdue} overdue" : $"{r.Open} open", Tag: r.Id)).ToList()
        };
        taskDots.ColumnClicked += c => _session.Go(c.Tag as long?, TargetType.Task, 0);
        var tasksTile = Parts.Tile("Open tasks", "All projects and general tasks", new DotFigure { Text = all.OpenTasks.ToString(ChartText.Words) }, taskDots,
            $"{all.DueThisWeek} due this week", all.OverdueTasks > 0 ? $"{all.OverdueTasks} overdue" : "None overdue",
            all.OverdueTasks > 0 ? "LateInk" : "Ink", () => _session.Go(null, TargetType.Task, 0), 100);

        // Milestones in the next 4 weeks, on one line; late ones are counted below it.
        var milestones = projects.SelectMany(p => t.Milestones.List(p.Id).Select(m => (P: p, M: m))).ToList();
        var coming = milestones.Where(x => x.M.ReachedDate is null && x.M.TargetDate is { } d && d >= today && d <= today.AddDays(28)).ToList();
        var missed = milestones.Count(x => x.M.ReachedDate is null && x.M.TargetDate is { } d && d < today);
        var dueToday = coming.Count(x => x.M.TargetDate == today);
        UIElement trackChart;
        if (coming.Count == 0) trackChart = Parts.TileEmpty(milestones.Count == 0 ? "Add a milestone to see progress against plan." : "None due in the next 4 weeks.");
        else
        {
            var track = new MilestoneTrack
            {
                Today = Parts.At(today), From = Parts.At(today), To = Parts.At(today.AddDays(28)), Labels = TrackLabels.Dates, Caption = "Milestones in the next 4 weeks",
                Milestones = coming.Select(x => Parts.Milestone(x.M, today, codes[x.P.Id])).OfType<ChartMilestone>().ToList()
            };
            track.MilestoneClicked += GoMilestone;
            trackChart = track;
        }
        var nextDate = coming.Select(x => x.M.TargetDate!.Value).DefaultIfEmpty().Min();
        var milestoneTile = Parts.Tile("Milestones", "Next 4 weeks", new DotFigure { Text = coming.Count.ToString(ChartText.Words) }, trackChart,
            missed > 0 ? $"{missed} late" : "None late",
            dueToday > 0 ? $"{dueToday} due today" : coming.Count > 0 ? "Next " + ChartText.Day(Parts.At(nextDate)) : "None due",
            dueToday > 0 ? "WarnInk" : "Ink", null, 100);

        // Time this week, stacked by project per day.
        var days = t.Charts.HoursByDay(null, from, to, everything: true, nowUtc: now);
        var byDay = entries.GroupBy(e => e.WorkDate).ToDictionary(g => g.Key, g => g.GroupBy(e => e.ProjectId)
            .Select(x => (Key: x.Key is { } id ? hue.GetValueOrDefault(id, "Faint") : "Faint", Order: x.Key is { } k ? projects.FindIndex(p => p.Id == k) : int.MaxValue,
                Minutes: x.Sum(e => e.MinutesAt(now))))
            .OrderBy(x => x.Order).Select(x => (x.Key, x.Minutes)).ToList());
        var timeTile = TimeTile(days, days.Sum(d => d.Minutes), from, to, today, t.HoursPerWeek, d => byDay.GetValueOrDefault(d) ?? new());

        // Mails per week across projects.
        var monday = TimeService.Monday(today);
        var mailWeeks = t.Charts.MailsByWeek(null, monday.AddDays(-77), today).Weeks;
        var mailCount = summaries.Values.Sum(s => s.Mails);
        var needDetails = summaries.Values.Sum(s => s.MailsWithoutDetails);
        var latest = summaries.Values.Select(s => s.LatestMail).Where(d => d is not null).DefaultIfEmpty().Max();
        var mailTile = Parts.Tile("Mails", "All projects", new DotFigure { Text = mailCount.ToString(ChartText.Words) }, MailDots(mailWeeks, monday, 10),
            latest is { } l ? "Latest " + ChartText.Day(Parts.At(l)) : "No mails yet",
            needDetails > 0 ? $"{needDetails} need details" : mailCount > 0 ? "Details filled in" : "", needDetails > 0 ? "WarnInk" : "Ink", null, 100);

        PlaceTiles(_allTiles, new UIElement[] { progressTile, tasksTile, milestoneTile, timeTile, mailTile });
    }

    /// <summary>One card per project, as small multiples: its percentage and state, a sparkline against plan, and its facts.</summary>
    private void ShowProjectCards(AllSummary all, Dictionary<long, string> hue, Dictionary<long, string> codes, Dictionary<long, ProjectSummary> summaries,
        List<TimeEntry> entries, DateOnly today, DateTime now)
    {
        var t = _session.Tracker;
        _projectCards.Children.Clear();
        _projectCards.Columns = 5;
        foreach (var row in all.Projects)
        {
            var project = row.Project;
            var p = row.Progress;
            var s = summaries[project.Id];
            var body = new StackPanel();
            var head = new DockPanel();
            var swatch = Parts.Swatch(hue[project.Id], size: 10);
            swatch.Margin = new Thickness(0, 0, 8, 0);
            DockPanel.SetDock(swatch, Dock.Left);
            head.Children.Add(swatch);
            var name = Parts.Label(project.Name, 13.5, "Ink", 600);
            name.ToolTip = project.Name + "\n" + project.RootPath;
            head.Children.Add(name);
            body.Children.Add(head);
            var type = Parts.Label(string.Join(" · ", new[] { project.ProjectType, codes[project.Id] }.Where(x => x.Length > 0)), 11, "Faint", mono: true);
            type.Margin = new Thickness(18, 2, 0, 0);
            body.Children.Add(type);

            var (state, tone) = p.Planned is { } planned ? ChartText.PlanState(p.Percent, planned) : (p.Percent > 0 ? "No plan" : "Not started", PlanTone.NotStarted);
            var figure = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
            var chip = Ui.StatusChip(state, tone switch { PlanTone.Behind => "late", PlanTone.Ahead => "ok", _ => "plain" });
            chip.Margin = new Thickness(8, 0, 0, 0);
            DockPanel.SetDock(chip, Dock.Right);
            figure.Children.Add(chip);
            figure.Children.Add(Parts.Figure(Math.Round(p.Percent).ToString("0", ChartText.Words), "%"));
            body.Children.Add(figure);

            // The sparkline: from the day the project was added to its last milestone, or a month past today.
            var curve = t.Charts.PlannedCurve(project.Id);
            var start = DateOnly.FromDateTime(project.CreatedRecordedAt.ToLocalTime());
            var end = curve.Count > 0 && curve[^1].Date > today ? curve[^1].Date : today.AddDays(28);
            var history = t.Charts.ProgressHistory(project.Id, start, today, today);
            var spark = new Sparkline
            {
                Start = Parts.At(start), End = Parts.At(end), Today = Parts.At(today), Behind = tone == PlanTone.Behind, PlannedToday = p.Planned,
                Planned = ChartService.Steps(curve, end).Select(c => new PlanPoint(Parts.At(c.Date), c.Percent)).ToList(),
                Done = history.Select(h => new PlanPoint(Parts.At(h.At), h.Percent)).ToList(),
                Margin = new Thickness(0, 10, 0, 6), Caption = project.Name
            };
            var id = project.Id;
            spark.Clicked += () => _session.Go(id, TargetType.Project, 0);
            body.Children.Add(spark);

            var minutes = entries.Where(e => e.ProjectId == id).Sum(e => e.MinutesAt(now));
            body.Children.Add(Parts.Fact("Open tasks", row.OverdueTasks > 0 ? $"{row.OpenTasks} · {row.OverdueTasks} overdue" : row.OpenTasks.ToString(ChartText.Words),
                row.OverdueTasks > 0 ? "LateInk" : "Ink"));
            body.Children.Add(Parts.Fact("This week", minutes == 0 ? "0 h" : $"{minutes / 60} h {minutes % 60:00}".Replace(" 00", ""), "Ink", mono: true));
            if (s.NextMilestone is { } m)
            {
                var (when, key) = Parts.When(m.Milestone, today);
                var short_ = m.Milestone.TargetDate is { } d ? (d == today ? "Today" : ChartText.Day(Parts.At(d))) : "no date";
                body.Children.Add(Parts.Fact("Next", $"{m.Milestone.Name} · {short_}", key == "Ink" || key == "Muted" ? "Ink" : key));
            }
            else body.Children.Add(Parts.Fact("Next", p.Milestones.Count > 0 ? "All reached" : "No milestones", "Muted"));

            var card = Ui.Card(body, 0);
            card.Padding = new Thickness(18, 16, 18, 14);
            card.Margin = new Thickness(Gap / 2, 0, Gap / 2, Gap);
            Parts.Clickable(card, () => _session.Go(id, TargetType.Project, 0), "Click to open this project");
            _projectCards.Children.Add(card);
        }
        _projectCards.Margin = new Thickness(-Gap / 2, 0, -Gap / 2, 0);
    }

    private void ShowSchedule(List<Project> projects, Dictionary<long, string> hue, DateOnly today)
    {
        var types = projects.ToDictionary(p => p.Id, p => p.ProjectType);
        var rows = _session.Tracker.Charts.Schedule(today);
        if (rows.Count == 0)
        {
            _scheduleBody.Content = Parts.Empty("\uE787", "Add a project to see the schedule.");
            return;
        }
        _schedule.Today = Parts.At(today);
        _schedule.Rows = rows.Select(r => new ScheduleRow(r.ProjectId, r.Name, types.GetValueOrDefault(r.ProjectId, ""), hue.GetValueOrDefault(r.ProjectId, "Faint"),
            Parts.At(r.Start), r.End is { } e ? Parts.At(e) : null, r.Percent, r.Planned ?? 0,
            r.Milestones.Where(m => (m.ReachedDate ?? m.TargetDate) is not null)
                .Select(m => new ChartMilestone(m.Id, m.Name, Parts.At((m.ReachedDate ?? m.TargetDate)!.Value), Parts.Mark(m.State))).ToList())).ToList();
        _scheduleBody.Content = _schedule;
    }

    private void ShowWorkload(List<Project> projects, Dictionary<long, string> hue, Dictionary<long, string> codes, DateOnly today)
    {
        var t = _session.Tracker;
        var names = projects.ToDictionary(p => p.Id, p => p.Name);
        string Name(long? id) => id is { } k ? $"{codes.GetValueOrDefault(k, "–")} · {names.GetValueOrDefault(k, "Removed project")}" : "General work";
        string Key(long? id) => id is { } k ? hue.GetValueOrDefault(k, "Faint") : "Faint";

        var monday = TimeService.Monday(today);
        var eight = t.Charts.HoursByWeekAndProject(monday.AddDays(-49), today);
        _workload.WorkingHours = t.HoursPerWeek;
        _workload.Today = Parts.At(today);
        _workload.Weeks = eight.Select(w => new WeekStack(Parts.At(w.Monday),
            w.Projects.Select(p => new StackPart(Name(p.ProjectId), Key(p.ProjectId), p.Minutes / 60.0, p.ProjectId ?? 0)).ToList())).ToList();
        var used = eight.SelectMany(w => w.Projects).Select(p => p.ProjectId).Distinct().ToList();
        _workloadLegend.Content = Parts.Legend(used.Where(id => id is not null).Take(6)
            .Select(id => ((UIElement)Parts.Swatch(Key(id)), codes.GetValueOrDefault(id!.Value, "–"))).ToArray());

        var twelve = t.Charts.HoursByWeekAndProject(monday.AddDays(-77), today);
        _activity.Weeks = twelve.Select(w => Parts.At(w.Monday)).ToList();
        _activity.Rows = projects.Select(p => new ActivityRow(p.Id, codes[p.Id], p.Name, hue[p.Id],
            twelve.Select(w => w.Projects.Where(x => x.ProjectId == p.Id).Sum(x => x.Minutes) / 60.0).ToList())).ToList();
    }
}
