namespace ProjectFileTracker.Desktop;

public sealed class OverviewView : DockPanel, IProjectView, ISelects
{
    private sealed record DateRow(long Id, string Date, string What, string File, string State, string Recorded);

    private readonly Session _session;
    private readonly TextBlock _name = new() { FontSize = 20, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _description = Ui.Muted("", 13);
    private readonly TextBlock _facts = Ui.Muted("", 12);
    private readonly TextBlock _warning = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
    private readonly Grid _tiles = new();
    private readonly StackPanel _attention = new();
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

        // The project at a glance: name, facts and the main buttons, then four tiles, then what needs attention.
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
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(12, 0, 0, 0) };
        buttons.Children.Add(Ui.Button("Open project folder", () => Ui.Open(Current.RootPath), "Primary"));
        buttons.Children.Add(Ui.Button("Locate folder…", Locate));
        buttons.Children.Add(Ui.Button("Remove from app", Remove, "Quiet"));
        var head = new DockPanel();
        Ui.Dock(head, buttons, System.Windows.Controls.Dock.Right);
        head.Children.Add(words);
        var summary = Ui.Card(head);
        summary.Margin = new Thickness(0, 0, 0, 12);
        var top = new StackPanel();
        top.Children.Add(summary);
        top.Children.Add(_tiles);
        Ui.Dock(this, top, System.Windows.Controls.Dock.Top);

        var right = new Grid();
        right.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        right.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        var datePart = new DockPanel();
        Ui.Dock(datePart, Glance.Heading("Dates: inputs received, outputs given, Q&A submitted"), System.Windows.Controls.Dock.Top);
        Ui.Dock(datePart, Ui.Bar(Ui.Button("Add date…", () => EditDate(null)), Ui.Button("Correct date…", CorrectDate)),
            System.Windows.Controls.Dock.Top);
        datePart.Children.Add(_dates);
        var dateCard = Ui.Card(datePart);
        var noteCard = Ui.Card(_dateNotes);
        noteCard.Margin = new Thickness(0, 12, 0, 0);
        Grid.SetRow(noteCard, 1);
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
        Children.Add(Ui.Split(left, right, 1, 1.3));

        _dates.SelectionChanged += (_, _) => { if (!_loading) Ui.Try(ShowDateNotes); };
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
        ShowAttention(project, s);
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

    /// <summary>Progress, tasks, the next milestone and mails, each a tile that opens its tab.</summary>
    private void ShowTiles(Project project, ProjectSummary s, DateOnly today)
    {
        var p = s.Progress;
        var behind = p.Behind > 0;
        var progressDetail = p.Planned is { } planned
            ? behind ? $"{p.Behind:0.#}% behind plan ({planned:0.#}% planned by today)" : $"On track ({planned:0.#}% planned by today)"
            : p.Milestones.Count > 0 ? "From milestones and their tasks" : p.Basis;
        var progress = Glance.Tile($"{p.Percent:0.#}%", "Progress", progressDetail, behind ? Glance.LateInk : null,
            () => _session.Go(project.Id, TargetType.Milestone, 0));
        ((StackPanel)progress.Child).Children.Insert(1, Glance.Bar(p.Percent, behind ? Glance.LateInk : Ui.Colour("Accent"), 6, p.Planned));

        var taskDetail = s.OpenTasks == 0 && s.DoneTasks == 0 ? "No tasks yet"
            : string.Join("  ·  ", new[]
            {
                s.OverdueTasks > 0 ? $"{s.OverdueTasks} overdue" : null,
                s.DueThisWeek > 0 ? $"{s.DueThisWeek} due this week" : null,
                $"{s.DoneTasks} done"
            }.Where(x => x is not null));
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
            var big = (TextBlock)((StackPanel)next.Child).Children[0];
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

        _tiles.Children.Clear();
        _tiles.ColumnDefinitions.Clear();
        var all = new[] { progress, tasks, next, mails };
        for (var i = 0; i < all.Length; i++)
        {
            _tiles.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            Grid.SetColumn(all[i], i);
            if (i == all.Length - 1) all[i].Margin = new Thickness(0, 0, 0, 12);
            _tiles.Children.Add(all[i]);
        }
    }

    /// <summary>Late and near tasks, late milestones, milestones ready to be marked reached, and mails without details.</summary>
    private void ShowAttention(Project project, ProjectSummary s)
    {
        _attention.Children.Clear();
        if (s.Attention.Count == 0)
        {
            _attention.Children.Add(Ui.Muted("Nothing needs attention right now. Tasks due within a week and late milestones show here."));
            return;
        }
        foreach (var item in s.Attention.Take(30))
        {
            var kind = item.Type switch { TargetType.Task => "Task", TargetType.Milestone => "Milestone", _ => "Mail" };
            var state = item.Why.Contains("late") ? "Late" : item.Why.StartsWith("Due today") || item.Why.StartsWith("Due tomorrow") ? "Today"
                : item.Why.StartsWith("In ") ? "Due soon" : item.Why.StartsWith("All its tasks") ? "Ready to mark reached" : "Not started";
            // Kind, what, then why: the why keeps its full width and the name gives way.
            var row = new Grid { Background = Brushes.Transparent, Cursor = System.Windows.Input.Cursors.Hand };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(80) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var chip = Glance.Chip(kind, state);
            row.Children.Add(chip);
            var what = new TextBlock { Text = item.What, FontSize = 12.5, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, ToolTip = item.What };
            Grid.SetColumn(what, 1);
            row.Children.Add(what);
            var why = new TextBlock { Text = item.Why, FontSize = 12, Foreground = Glance.Colours(state).Ink, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(why, 2);
            row.Children.Add(why);
            var holder = new Border { Child = row, Padding = new Thickness(6, 4, 6, 4), CornerRadius = new CornerRadius(6), ToolTip = "Click to open" };
            holder.MouseEnter += (_, _) => holder.Background = Ui.Colour("Hover");
            holder.MouseLeave += (_, _) => holder.Background = Brushes.Transparent;
            holder.MouseLeftButtonUp += (_, _) => _session.Go(project.Id, item.Type, item.Id);
            _attention.Children.Add(holder);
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
