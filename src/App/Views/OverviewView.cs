namespace ProjectFileTracker.Desktop;

/// <summary>
/// A project at a glance: tiles for progress, tasks, the next milestone, mails and the time spent this week, then what
/// needs attention, the time summary, the general notes and the dates. With All projects in the box it shows every
/// project and the general tasks instead.
/// </summary>
public sealed class OverviewView : DockPanel, IProjectView, IAllProjects, ISelects
{
    private sealed record DateRow(long Id, string Date, string What, string File, string State, string Recorded);

    private readonly Session _session;
    private readonly TextBlock _name = new() { FontSize = 20, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _description = Ui.Muted("", 13);
    private readonly TextBlock _facts = Ui.Muted("", 12);
    private readonly TextBlock _warning = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
    private readonly StackPanel _buttons;
    private readonly Grid _tiles = new();
    private readonly StackPanel _attention = new();
    private readonly StackPanel _allAttention = new();
    private readonly StackPanel _projectRows = new();
    private readonly TimeCard _time;
    private readonly TimeCard _allTime;
    private readonly UIElement _projectPart;
    private readonly UIElement _allPart;
    private readonly NotesPanel _general;
    private readonly NotesPanel _dateNotes;
    private readonly DataGrid _dates = Ui.Table(("Entered date", "Date", 100), ("What", "What", 0), ("File", "File", 106),
        ("", "State", 76), ("Recorded at", "Recorded", 124));
    private Project? _project;
    private bool _loading;

    public OverviewView(Session session)
    {
        _session = session;
        Margin = new Thickness(14);
        _general = new NotesPanel(session);
        _dateNotes = new NotesPanel(session);
        _time = new TimeCard(session);
        _allTime = new TimeCard(session);

        // Name, facts and the main buttons, then the tiles.
        _warning.Foreground = Ui.Colour("WarnInk");
        _description.TextWrapping = TextWrapping.Wrap;
        _description.Margin = new Thickness(0, 2, 0, 0);
        _facts.TextWrapping = TextWrapping.Wrap;
        _facts.Margin = new Thickness(0, 6, 0, 0);
        var words = new StackPanel();
        words.Children.Add(_name);
        words.Children.Add(_description);
        words.Children.Add(_facts);
        words.Children.Add(_warning);
        _buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(12, 0, 0, 0) };
        _buttons.Children.Add(Ui.Button("Open project folder", () => Ui.Open(Current.RootPath), "Primary"));
        _buttons.Children.Add(Ui.Button("Locate folder…", Locate));
        _buttons.Children.Add(Ui.Button("Remove from app", Remove, "Quiet"));
        var head = new DockPanel();
        Ui.Dock(head, _buttons, System.Windows.Controls.Dock.Right);
        head.Children.Add(words);
        var summary = Ui.Card(head);
        summary.Margin = new Thickness(0, 0, 0, 12);
        var top = new StackPanel();
        top.Children.Add(summary);
        top.Children.Add(_tiles);
        Ui.Dock(this, top, System.Windows.Controls.Dock.Top);

        _projectPart = ProjectPart();
        _allPart = AllPart();
        var parts = new Grid();
        parts.Children.Add(_projectPart);
        parts.Children.Add(_allPart);
        Children.Add(parts);

        _dates.SelectionChanged += (_, _) => { if (!_loading) Ui.Try(ShowDateNotes); };
    }

    /// <summary>One project: what needs attention and the general notes on the left; time and dates on the right.</summary>
    private UIElement ProjectPart()
    {
        var right = new Grid();
        right.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        right.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        right.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        _time.Margin = new Thickness(0, 0, 0, 10);
        right.Children.Add(_time);
        var datePart = new DockPanel();
        Ui.Dock(datePart, Glance.Heading("Dates: inputs received, outputs given, Q&A submitted"), System.Windows.Controls.Dock.Top);
        Ui.Dock(datePart, Ui.Bar(Ui.Button("Add date…", () => EditDate(null)), Ui.Button("Correct date…", CorrectDate)),
            System.Windows.Controls.Dock.Top);
        datePart.Children.Add(_dates);
        var dateCard = Ui.Card(datePart, 12);
        Grid.SetRow(dateCard, 1);
        var noteCard = Ui.Card(_dateNotes, 12);
        noteCard.Margin = new Thickness(0, 10, 0, 0);
        Grid.SetRow(noteCard, 2);
        right.Children.Add(dateCard);
        right.Children.Add(noteCard);

        var left = new Grid();
        left.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        left.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        var attention = new DockPanel();
        Ui.Dock(attention, Glance.Heading("Needs attention"), System.Windows.Controls.Dock.Top);
        attention.Children.Add(new ScrollViewer { Content = _attention, MaxHeight = 140, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        var attentionCard = Ui.Card(attention, 14);
        attentionCard.Margin = new Thickness(0, 0, 0, 12);
        var generalCard = Ui.Card(_general);
        Grid.SetRow(generalCard, 1);
        left.Children.Add(attentionCard);
        left.Children.Add(generalCard);
        return Ui.Split(left, right, 1, 1.3);
    }

    /// <summary>Every project: what needs attention anywhere and each project's progress; the time across everything.</summary>
    private UIElement AllPart()
    {
        var left = new Grid();
        left.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        left.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        var attention = new DockPanel();
        Ui.Dock(attention, Glance.Heading("Needs attention, in every project"), System.Windows.Controls.Dock.Top);
        attention.Children.Add(new ScrollViewer { Content = _allAttention, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        var attentionCard = Ui.Card(attention, 14);
        attentionCard.Margin = new Thickness(0, 0, 0, 12);
        var projects = new DockPanel();
        Ui.Dock(projects, Glance.Heading("Projects"), System.Windows.Controls.Dock.Top);
        projects.Children.Add(new ScrollViewer { Content = _projectRows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        var projectCard = Ui.Card(projects, 14);
        Grid.SetRow(projectCard, 1);
        left.Children.Add(attentionCard);
        left.Children.Add(projectCard);

        var right = new StackPanel();
        right.Children.Add(_allTime);
        var general = new StackPanel();
        general.Children.Add(Glance.Heading("General tasks"));
        general.Children.Add(Ui.Muted("Tasks that belong to no project, such as a timesheet or a course. Add them on the Tasks tab " +
                                      "while the project box says All projects.", 12));
        var open = Ui.Button("Open general tasks", () => _session.Go(null, TargetType.Task, 0));
        open.Margin = new Thickness(0, 8, 0, 0);
        open.HorizontalAlignment = HorizontalAlignment.Left;
        general.Children.Add(open);
        var generalCard = Ui.Card(general, 14);
        generalCard.Margin = new Thickness(0, 12, 0, 0);
        right.Children.Add(generalCard);
        return Ui.Split(left, right, 1.2, 1);
    }

    public void Select(long id)
    {
        var row = _dates.Items.Cast<DateRow>().FirstOrDefault(r => r.Id == id);
        _dates.SelectedItem = row;
        if (row is not null) _dates.ScrollIntoView(row);
    }

    private Project Current => _project ?? throw new InvalidOperationException("Choose a project first.");

    public void Reload(Project project)
    {
        _loading = true;
        var selected = _project?.Id == project.Id ? (_dates.SelectedItem as DateRow)?.Id : null;
        _project = project;
        _projectPart.Visibility = Visibility.Visible;
        _allPart.Visibility = Visibility.Collapsed;
        _buttons.Visibility = Visibility.Visible;
        var t = _session.Tracker;
        var today = DateOnly.FromDateTime(DateTime.Today);
        var s = t.Summaries.Summary(project.Id, today);
        var warning = PathUtil.LocationWarning(project.RootPath);
        _name.Text = project.Name;
        _description.Text = project.Description;
        _description.Visibility = project.Description.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _facts.Text = $"{project.ProjectType}  ·  {project.RootPath}  ·  " +
                      Glance.Count(s.Files, "file", "files") + (s.MissingFiles > 0 ? $" ({s.MissingFiles} missing)" : "") +
                      $"  ·  added to the app {Time.Show(project.CreatedRecordedAt)}";
        _warning.Text = warning is null ? "" : "Warning: " + warning;
        _warning.Visibility = warning is null ? Visibility.Collapsed : Visibility.Visible;
        ShowTiles(project, s, today);
        ShowAttention(_attention, s.Attention, false);
        _time.Show(project.Id, false, project.Name);
        _general.SetTarget(project.Id, TargetType.Project, project.Id, "General notes (VM details, notes, guidelines)");

        var names = t.Files.Files(project.Id).ToDictionary(f => f.Id, f => f.FileName);
        var rows = t.Dates.List(project.Id).Select(d => new DateRow(d.Id, Time.Show(d.EnteredDate), d.Kind,
            d.TrackedFileId is { } f ? names[f] : "",
            d.IsCorrected ? "Replaced" : d.CorrectsId is null ? "" : "Correction", Time.Show(d.RecordedAtUtc))).ToList();
        _dates.ItemsSource = rows;
        _dates.SelectedItem = rows.FirstOrDefault(r => r.Id == selected);
        _loading = false;
        ShowDateNotes();
    }

    public void ReloadAll()
    {
        _projectPart.Visibility = Visibility.Collapsed;
        _allPart.Visibility = Visibility.Visible;
        _buttons.Visibility = Visibility.Collapsed;
        _warning.Visibility = Visibility.Collapsed;
        _description.Visibility = Visibility.Collapsed;
        var t = _session.Tracker;
        var today = DateOnly.FromDateTime(DateTime.Today);
        var all = t.Summaries.All(today);
        _name.Text = "All projects";
        _facts.Text = $"{Glance.Count(all.Projects.Count, "project", "projects")}  ·  {Glance.Count(all.OpenGeneralTasks, "general task", "general tasks")} open";

        var week = TimeService.Periods(today).Single(p => p.Name == "This week");
        var minutes = t.Time.Totals(null, week.From, week.To, everything: true).Sum(x => x.Minutes);
        var capacity = TimeService.Capacity(week.From, week.To, t.HoursPerWeek);
        var behind = all.Projects.Count(r => r.Progress.Behind > 0);
        var tiles = new[]
        {
            Glance.Tile(all.OpenTasks.ToString(), all.OpenTasks == 1 ? "Open task" : "Open tasks", TaskLine(all.OverdueTasks, all.DueThisWeek, all.DoneTasks),
                all.OverdueTasks > 0 ? Glance.LateInk : null, () => _session.Go(null, TargetType.Task, 0)),
            Glance.Tile(minutes == 0 ? "0 h" : TimeService.Hours(minutes), "Time this week",
                $"{(capacity > 0 ? 100 * minutes / 60.0 / capacity : 0):0}% of {capacity:0.#} h working time, all projects", null, () => _session.OpenTimesheet()),
            Glance.Tile(all.Projects.Count.ToString(), all.Projects.Count == 1 ? "Project" : "Projects",
                behind > 0 ? $"{behind} behind plan" : "None behind plan", behind > 0 ? Glance.LateInk : null),
            Glance.Tile(all.OpenGeneralTasks.ToString(), "General tasks", "Open tasks in no project", null, () => _session.Go(null, TargetType.Task, 0)),
        };
        PlaceTiles(tiles);
        ShowAttention(_allAttention, all.Attention, true);
        _allTime.Show(null, true, "all projects");

        _projectRows.Children.Clear();
        if (all.Projects.Count == 0) _projectRows.Children.Add(Ui.Muted("No projects yet."));
        foreach (var row in all.Projects)
        {
            var p = row.Progress;
            var late = p.Behind > 0;
            var grid = new Grid { Background = Brushes.Transparent, Cursor = System.Windows.Input.Cursors.Hand };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(48) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.Children.Add(new TextBlock { Text = row.Project.Name, FontSize = 12.5, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, ToolTip = row.Project.RootPath });
            var bar = Glance.Bar(p.Percent, late ? Glance.LateInk : Ui.Colour("Accent"), 6, p.Planned);
            bar.VerticalAlignment = VerticalAlignment.Center;
            bar.Margin = new Thickness(8, 0, 6, 0);
            Grid.SetColumn(bar, 1);
            grid.Children.Add(bar);
            var percent = new TextBlock { Text = $"{p.Percent:0}%", FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = late ? Glance.LateInk : Ui.Colour("Ink"), VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(percent, 2);
            grid.Children.Add(percent);
            var tasks = new TextBlock
            {
                Text = $"{row.OpenTasks} open" + (row.OverdueTasks > 0 ? $", {row.OverdueTasks} overdue" : ""), FontSize = 11.5,
                Foreground = row.OverdueTasks > 0 ? Glance.LateInk : Ui.Colour("Muted"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0)
            };
            Grid.SetColumn(tasks, 3);
            grid.Children.Add(tasks);
            var holder = new Border { Child = grid, Padding = new Thickness(6, 5, 6, 5), CornerRadius = new CornerRadius(6), ToolTip = "Click to open this project" };
            holder.MouseEnter += (_, _) => holder.Background = Ui.Colour("Hover");
            holder.MouseLeave += (_, _) => holder.Background = Brushes.Transparent;
            var id = row.Project.Id;
            holder.MouseLeftButtonUp += (_, _) => _session.Go(id, TargetType.Project, 0);
            _projectRows.Children.Add(holder);
        }
    }

    private static string TaskLine(int overdue, int dueThisWeek, int done) =>
        string.Join("  ·  ", new[]
        {
            overdue > 0 ? $"{overdue} overdue" : null,
            dueThisWeek > 0 ? $"{dueThisWeek} due this week" : null,
            $"{done} done"
        }.Where(x => x is not null));

    /// <summary>Progress, tasks, the next milestone, mails and time, each a tile.</summary>
    private void ShowTiles(Project project, ProjectSummary s, DateOnly today)
    {
        var p = s.Progress;
        var behind = p.Behind > 0;
        var progressDetail = p.Planned is { } planned
            ? behind ? $"{p.Behind:0.#}% behind plan ({planned:0.#}% planned by today)" : $"On track ({planned:0.#}% planned by today)"
            : p.Milestones.Count > 0 ? "From milestones and their tasks" : p.Basis;
        var progress = Glance.Tile($"{p.Percent:0.#}%", "Progress", progressDetail, behind ? Glance.LateInk : null,
            () => _session.Go(project.Id, TargetType.Milestone, 0));
        ((StackPanel)progress.Child).Children.Insert(2, Glance.Bar(p.Percent, behind ? Glance.LateInk : Ui.Colour("Accent"), 6, p.Planned));

        var taskDetail = s.OpenTasks == 0 && s.DoneTasks == 0 ? "No tasks yet" : TaskLine(s.OverdueTasks, s.DueThisWeek, s.DoneTasks);
        var tasks = Glance.Tile(s.OpenTasks.ToString(), s.OpenTasks == 1 ? "Open task" : "Open tasks", taskDetail,
            s.OverdueTasks > 0 ? Glance.LateInk : null, () => _session.Go(project.Id, TargetType.Task, 0));

        Border next;
        if (s.NextMilestone is { } m)
        {
            var target = m.Milestone.TargetDate is { } d
                ? $"Target {Time.Show(d)}  ·  " + (d < today ? $"{today.DayNumber - d.DayNumber} days late" : d == today ? "today" : $"in {d.DayNumber - today.DayNumber} days")
                : "No target date";
            var state = MilestoneService.State(m, today);
            next = Glance.Tile(m.Milestone.Name, "Next milestone", $"{target}  ·  {m.DoneTasks} of {m.TotalTasks} tasks done",
                state == "Late" ? Glance.LateInk : null, () => _session.Go(project.Id, TargetType.Milestone, m.Milestone.Id));
            var big = (TextBlock)((StackPanel)next.Child).Children[1];
            big.FontSize = 17;
            big.TextTrimming = TextTrimming.CharacterEllipsis;
            big.Margin = new Thickness(0, 4, 0, 4);
        }
        else next = Glance.Tile("None", "Next milestone", p.Milestones.Count > 0 ? "All milestones reached" : "No milestones yet",
            null, () => _session.Go(project.Id, TargetType.Milestone, 0));

        var mailDetail = s.Mails == 0 ? "No mails yet"
            : (s.MailsWithoutDetails > 0 ? $"{s.MailsWithoutDetails} without details  ·  " : "") +
              (s.LatestMail is { } latest ? "latest " + Time.Show(latest) : "no dates yet");
        var mails = Glance.Tile(s.Mails.ToString(), s.Mails == 1 ? "Mail" : "Mails", mailDetail, null,
            () => _session.Go(project.Id, TargetType.Email, 0));

        var t = _session.Tracker;
        var week = TimeService.Periods(today).Single(p => p.Name == "This week");
        var totals = t.Time.Totals(project.Id, week.From, week.To);
        var minutes = totals.Sum(x => x.Minutes);
        var time = Glance.Tile(minutes == 0 ? "0 h" : TimeService.Hours(minutes), "Time this week",
            minutes == 0 ? "Nothing logged yet" : $"On {Glance.Count(totals.Count, "item", "items")}  ·  click for the timesheet", null, () => _session.OpenTimesheet());

        PlaceTiles(new[] { progress, tasks, next, mails, time });
    }

    private void PlaceTiles(Border[] tiles)
    {
        _tiles.Children.Clear();
        _tiles.ColumnDefinitions.Clear();
        for (var i = 0; i < tiles.Length; i++)
        {
            _tiles.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            Grid.SetColumn(tiles[i], i);
            if (i == tiles.Length - 1) tiles[i].Margin = new Thickness(0, 0, 0, 12);
            _tiles.Children.Add(tiles[i]);
        }
    }

    /// <summary>Late and near tasks, late milestones, milestones ready to be marked reached, and mails without details.</summary>
    private void ShowAttention(StackPanel list, List<AttentionItem> items, bool withProject)
    {
        list.Children.Clear();
        if (items.Count == 0)
        {
            list.Children.Add(Ui.Muted("Nothing needs attention right now. Tasks due within a week and late milestones show here."));
            return;
        }
        foreach (var item in items.Take(40))
        {
            var kind = item.Type switch { TargetType.Task => "Task", TargetType.Milestone => "Milestone", _ => "Mail" };
            var state = item.Why.Contains("late") ? "Late" : item.Why.StartsWith("Due today") || item.Why.StartsWith("Due tomorrow") ? "Today"
                : item.Why.StartsWith("In ") ? "Due soon" : item.Why.StartsWith("All its tasks") ? "Ready to mark reached" : "Not started";
            // Kind, what, then why: the why keeps its full width and the name gives way.
            var row = new Grid { Background = Brushes.Transparent, Cursor = System.Windows.Input.Cursors.Hand };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(80) });
            if (withProject) row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.Children.Add(Glance.Chip(kind, state));
            var column = 1;
            if (withProject)
            {
                var where = new TextBlock { Text = item.ProjectName, FontSize = 12, Foreground = Ui.Colour("Muted"), TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0), ToolTip = item.ProjectName };
                Grid.SetColumn(where, column++);
                row.Children.Add(where);
            }
            var what = new TextBlock { Text = item.What, FontSize = 12.5, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, ToolTip = item.What };
            Grid.SetColumn(what, column++);
            row.Children.Add(what);
            var why = new TextBlock { Text = item.Why, FontSize = 12, Foreground = Glance.Colours(state).Ink, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(why, column);
            row.Children.Add(why);
            var holder = new Border { Child = row, Padding = new Thickness(6, 4, 6, 4), CornerRadius = new CornerRadius(6), ToolTip = "Click to open" };
            holder.MouseEnter += (_, _) => holder.Background = Ui.Colour("Hover");
            holder.MouseLeave += (_, _) => holder.Background = Brushes.Transparent;
            holder.MouseLeftButtonUp += (_, _) => _session.Go(item.ProjectId, item.Type, item.Id);
            list.Children.Add(holder);
        }
    }

    private void ShowDateNotes()
    {
        if (_dates.SelectedItem is DateRow row) _dateNotes.SetTarget(Current.Id, TargetType.DatedEvent, row.Id, $"Notes: {row.What}, {row.Date}");
        else _dateNotes.Clear("Select a date to see its notes");
    }

    private void CorrectDate()
    {
        if (_dates.SelectedItem is not DateRow row) { Ui.Info("Select the date to correct."); return; }
        EditDate(_session.Tracker.Dates.List(Current.Id).Single(d => d.Id == row.Id));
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
