using System.Windows.Input;

namespace ProjectFileTracker.Desktop;

/// <summary>
/// The task list of a project, grouped by what needs doing first: overdue, today, the next 7 days, later, no date,
/// then done and cancelled. A task is added by typing its title and pressing Enter, and ticked off with its box.
/// Tasks are never deleted: a task that is no longer wanted is cancelled, and stays in the history.
/// </summary>
public sealed class TasksView : DockPanel, IProjectView, ISelects
{
    private const string AllTasks = "All tasks", OpenTasks = "Open tasks", DoneTasks = "Done", CancelledTasks = "Cancelled";
    private const long AnyMilestone = -1, NoMilestone = 0;

    private readonly Session _session;
    private readonly TextBox _quick = new() { MinWidth = 240, VerticalContentAlignment = VerticalAlignment.Center };
    private readonly DatePicker _quickDue = new() { Width = 130, Margin = new Thickness(8, 0, 8, 0), ToolTip = "Due date (optional)" };
    private readonly ComboBox _show = new() { Width = 120, Margin = new Thickness(0, 0, 8, 0) };
    private readonly ComboBox _milestone = new() { Width = 170 };
    private readonly TextBlock _counts = Ui.Muted("", 12);
    private readonly StackPanel _list = new() { Focusable = true, Background = Brushes.Transparent };
    private readonly ScrollViewer _scroll;
    private readonly StackPanel _detail = new();
    private readonly ListBox _linked = new() { MaxHeight = 110, Margin = new Thickness(0, 0, 0, 8) };
    private readonly NotesPanel _notes;
    private readonly Dictionary<long, Border> _rows = new();
    private List<ProjectTask> _shown = new();
    private Project? _project;
    private long? _selected;
    private bool _loading;

    public TasksView(Session session)
    {
        _session = session;
        Margin = new Thickness(14);
        _notes = new NotesPanel(session);
        foreach (var s in new[] { AllTasks, OpenTasks, DoneTasks, CancelledTasks }) _show.Items.Add(s);
        _show.SelectedIndex = 0;

        // Adding a task: a title, Enter, done. "More…" opens the full form.
        var add = Ui.Button("+  Add", QuickAdd, "Primary");
        add.Margin = new Thickness(0);
        var more = Ui.Button("More…", () => Edit(null));
        more.Margin = new Thickness(8, 0, 0, 0);
        more.ToolTip = "Add a task with a description, a milestone and linked files";
        var adding = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        Ui.Dock(adding, more, System.Windows.Controls.Dock.Right);
        Ui.Dock(adding, add, System.Windows.Controls.Dock.Right);
        Ui.Dock(adding, _quickDue, System.Windows.Controls.Dock.Right);
        adding.Children.Add(Ui.Hinted(_quick, "Add a task: type its title and press Enter (Ctrl+N)"));

        var filters = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        var choose = new StackPanel { Orientation = Orientation.Horizontal };
        choose.Children.Add(_show);
        choose.Children.Add(_milestone);
        Ui.Dock(filters, choose, System.Windows.Controls.Dock.Right);
        _counts.VerticalAlignment = VerticalAlignment.Center;
        filters.Children.Add(_counts);

        _scroll = new ScrollViewer { Content = _list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
        var listPart = new DockPanel();
        Ui.Dock(listPart, adding, System.Windows.Controls.Dock.Top);
        Ui.Dock(listPart, filters, System.Windows.Controls.Dock.Top);
        listPart.Children.Add(_scroll);

        var detail = new DockPanel();
        Ui.Dock(detail, _detail, System.Windows.Controls.Dock.Top);
        detail.Children.Add(_notes);
        Children.Add(Ui.Split(Ui.Card(listPart, 12), Ui.Card(detail), 1.7, 1));

        _quick.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Ui.Try(QuickAdd); } };
        _show.SelectionChanged += (_, _) => { if (!_loading && _project is not null) Ui.Try(() => Reload(_project)); };
        _milestone.SelectionChanged += (_, _) => { if (!_loading && _project is not null) Ui.Try(() => Reload(_project)); };
        _linked.MouseDoubleClick += (_, _) => Ui.Try(OpenLinked);
        _list.KeyDown += (_, e) => Ui.Try(() => { if (Press(e.Key)) e.Handled = true; });
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == System.Windows.Input.Key.N && Keyboard.Modifiers == ModifierKeys.Control) { e.Handled = true; _quick.Focus(); }
        };
    }

    private Project Current => _project ?? throw new InvalidOperationException("Choose a project first.");

    private ProjectTask Selected() => _selected is { } id
        ? _session.Tracker.Tasks.Get(id) : throw new InvalidOperationException("Select a task first.");

    public void Reload(Project project)
    {
        _loading = true;
        if (_project?.Id != project.Id) { _selected = null; _milestone.SelectedIndex = -1; }
        _project = project;
        var t = _session.Tracker;
        var today = DateOnly.FromDateTime(DateTime.Today);
        var milestones = t.Milestones.List(project.Id);
        var names = milestones.ToDictionary(m => m.Id, m => m.Name);

        var chosenMilestone = (_milestone.SelectedItem as Choice<long>)?.Value ?? AnyMilestone;
        _milestone.Items.Clear();
        _milestone.Items.Add(new Choice<long>(AnyMilestone, "All milestones"));
        _milestone.Items.Add(new Choice<long>(NoMilestone, "No milestone"));
        foreach (var m in milestones) _milestone.Items.Add(new Choice<long>(m.Id, m.Name));
        _milestone.SelectedItem = _milestone.Items.Cast<Choice<long>>().FirstOrDefault(c => c.Value == chosenMilestone) ?? _milestone.Items[0];
        chosenMilestone = ((Choice<long>)_milestone.SelectedItem).Value;

        var all = t.Tasks.List(project.Id);
        var open = all.Where(x => x.IsOpen).ToList();
        _counts.Text = all.Count == 0 ? "No tasks yet."
            : string.Join("  ·  ", new[]
            {
                $"{open.Count} open",
                open.Count(x => x.IsOverdueOn(today)) is var late and > 0 ? $"{late} overdue" : null,
                open.Count(x => x.DueDate == today) is var now and > 0 ? $"{now} due today" : null,
                $"{all.Count(x => x.Status == WorkStatus.Done)} done"
            }.Where(x => x is not null));

        var show = _show.SelectedItem as string ?? AllTasks;
        _shown = all.Where(x => show switch
            {
                OpenTasks => x.IsOpen,
                DoneTasks => x.Status == WorkStatus.Done,
                CancelledTasks => x.Status == WorkStatus.Cancelled,
                _ => true
            })
            .Where(x => chosenMilestone == AnyMilestone || (chosenMilestone == NoMilestone ? x.MilestoneId is null : x.MilestoneId == chosenMilestone))
            .ToList();

        _list.Children.Clear();
        _rows.Clear();
        var ordered = new List<ProjectTask>();
        foreach (var group in TaskService.Groups)
        {
            var mine = _shown.Where(x => TaskService.GroupOf(x, today) == group).ToList();
            if (mine.Count == 0) continue;
            _list.Children.Add(GroupHeading(group, mine.Count));
            foreach (var task in mine)
            {
                var row = Row(task, today, task.MilestoneId is { } m ? names.GetValueOrDefault(m) : null, t.Tasks.LinkedFiles(task.Id).Count);
                _rows[task.Id] = row;
                _list.Children.Add(row);
                ordered.Add(task);
            }
        }
        _shown = ordered;
        if (_shown.Count == 0)
            _list.Children.Add(Ui.Muted(all.Count == 0 ? "No tasks yet. Type a title above and press Enter to add the first one." : "No tasks match the choice above.", 12.5));
        if (_selected is { } id && !_rows.ContainsKey(id)) _selected = null;
        _loading = false;
        Mark();
        ShowDetail();
    }

    public void Select(long id)
    {
        if (!_rows.ContainsKey(id) && _project is not null)
        {
            _show.SelectedIndex = 0;
            _milestone.SelectedIndex = 0;
            Reload(_project);
        }
        Choose(_rows.ContainsKey(id) ? id : null);
    }

    // ---- the list ----

    private static TextBlock GroupHeading(string group, int count)
    {
        var (ink, _) = Glance.Colours(group == "Overdue" ? "Late" : group);
        return new TextBlock
        {
            Text = $"{group}  {count}", FontSize = 12, FontWeight = FontWeights.SemiBold, Margin = new Thickness(4, 10, 0, 4),
            Foreground = group is "Done" or "Cancelled" or "Later" or "No due date" ? Ui.Colour("Muted") : ink
        };
    }

    private Border Row(ProjectTask task, DateOnly today, string? milestone, int files)
    {
        var done = task.Status == WorkStatus.Done;
        var cancelled = task.Status == WorkStatus.Cancelled;
        var box = new CheckBox
        {
            IsChecked = done, IsEnabled = !cancelled, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0),
            ToolTip = done ? "Mark as not done" : "Mark as done", Focusable = false
        };
        box.Click += (_, _) => Ui.Try(() => SetStatus(task.Id, done ? WorkStatus.NotStarted : WorkStatus.Done));

        var title = new TextBlock
        {
            Text = task.Title, FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center,
            Foreground = done || cancelled ? Ui.Colour("Muted") : Ui.Colour("Ink"),
            TextDecorations = done || cancelled ? TextDecorations.Strikethrough : null
        };
        var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (task.Status == WorkStatus.InProgress) right.Children.Add(Glance.Chip("In progress"));
        if (files > 0) right.Children.Add(new TextBlock { Text = Glance.Count(files, "file", "files"), FontSize = 11.5, Foreground = Ui.Colour("Muted"), Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center });
        if (milestone is not null)
            right.Children.Add(new TextBlock { Text = milestone, FontSize = 11.5, Foreground = Ui.Colour("Muted"), MaxWidth = 130, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center });
        if (task.DueDate is not null)
        {
            var group = TaskService.GroupOf(task, today);
            var chip = Glance.Chip(TaskService.When(task, today), group == "Overdue" ? "Late" : group);
            chip.Margin = new Thickness(0);
            chip.MinWidth = 82;
            right.Children.Add(chip);
        }

        var line = new DockPanel();
        Ui.Dock(line, box, System.Windows.Controls.Dock.Left);
        Ui.Dock(line, right, System.Windows.Controls.Dock.Right);
        line.Children.Add(title);
        var row = new Border
        {
            Child = line, Padding = new Thickness(10, 7, 10, 7), CornerRadius = new CornerRadius(8), Margin = new Thickness(0, 0, 0, 2),
            Background = Brushes.Transparent, Cursor = Cursors.Hand, Tag = task.Id,
            ToolTip = task.Description.Length > 0 ? task.Description : null
        };
        row.MouseLeftButtonDown += (_, e) =>
        {
            Ui.Try(() => Choose(task.Id));
            _list.Focus();
            if (e.ClickCount == 2) Ui.Try(() => Edit(Selected()));
        };
        row.MouseRightButtonDown += (_, _) => Ui.Try(() => Choose(task.Id));
        row.MouseEnter += (_, _) => { if (_selected != task.Id) row.Background = Ui.Colour("Hover"); };
        row.MouseLeave += (_, _) => { if (_selected != task.Id) row.Background = Brushes.Transparent; };
        row.ContextMenu = Ui.Menu();
        row.ContextMenuOpening += (_, _) => Ui.Try(() => FillMenu(row.ContextMenu, task));
        return row;
    }

    private void FillMenu(ContextMenu menu, ProjectTask task)
    {
        menu.Items.Clear();
        Ui.Entry(menu, "Edit…", () => Edit(_session.Tracker.Tasks.Get(task.Id)), "Enter");
        Ui.Line(menu);
        Ui.Entry(menu, "Not started", () => SetStatus(task.Id, WorkStatus.NotStarted), "", task.Status != WorkStatus.NotStarted);
        Ui.Entry(menu, "In progress", () => SetStatus(task.Id, WorkStatus.InProgress), "", task.Status != WorkStatus.InProgress);
        Ui.Entry(menu, "Done", () => SetStatus(task.Id, WorkStatus.Done), "Space", task.Status != WorkStatus.Done);
        Ui.Line(menu);
        Ui.Entry(menu, "Cancel task…", () => Cancel(task.Id), "", task.Status != WorkStatus.Cancelled);
        Ui.Entry(menu, "View history", () => _session.ShowHistory(TargetType.Task, task.Id, task.Title));
    }

    private void Choose(long? id)
    {
        _selected = id;
        Mark();
        ShowDetail();
        if (id is { } i && _rows.TryGetValue(i, out var row)) row.BringIntoView();
    }

    private void Mark()
    {
        foreach (var (id, row) in _rows) row.Background = id == _selected ? Ui.Colour("AccentSoft") : Brushes.Transparent;
    }

    /// <summary>Up and Down move through the list, Space ticks a task off, Enter edits it.</summary>
    private bool Press(Key key)
    {
        var at = _selected is { } id ? _shown.FindIndex(x => x.Id == id) : -1;
        switch (key)
        {
            case System.Windows.Input.Key.Down when _shown.Count > 0:
                Choose(_shown[Math.Min(at + 1, _shown.Count - 1)].Id);
                return true;
            case System.Windows.Input.Key.Up when _shown.Count > 0:
                Choose(_shown[Math.Max(at - 1, 0)].Id);
                return true;
            case System.Windows.Input.Key.Space when at >= 0 && _shown[at].Status != WorkStatus.Cancelled:
                SetStatus(_shown[at].Id, _shown[at].Status == WorkStatus.Done ? WorkStatus.NotStarted : WorkStatus.Done);
                return true;
            case System.Windows.Input.Key.Enter when at >= 0:
                Edit(Selected());
                return true;
        }
        return false;
    }

    // ---- the selected task ----

    private void ShowDetail()
    {
        _detail.Children.Clear();
        _linked.Items.Clear();
        if (_selected is not { } id)
        {
            _detail.Children.Add(Ui.Muted("Select a task to see it here. Tick its box to mark it done.", 12.5));
            _notes.Clear("Task notes");
            return;
        }
        var t = _session.Tracker;
        var task = t.Tasks.Get(id);
        var today = DateOnly.FromDateTime(DateTime.Today);
        var title = Ui.Text(task.Title, true, 16);
        _detail.Children.Add(title);

        var chips = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        var status = TaskService.Words(task.Status);
        chips.Children.Add(Glance.Chip(status));
        var group = TaskService.GroupOf(task, today);
        chips.Children.Add(Glance.Chip(task.DueDate is null ? "No due date" : TaskService.When(task, today) + (task.IsOpen && task.DueDate is { } d && Math.Abs(d.DayNumber - today.DayNumber) <= 7 ? $"  ({Time.Show(d)})" : ""),
            group == "Overdue" ? "Late" : group));
        if (task.MilestoneId is { } m) chips.Children.Add(Glance.Chip(t.Milestones.Get(m).Name, "Milestone"));
        _detail.Children.Add(chips);
        if (task.Description.Length > 0)
        {
            var description = Ui.Text(task.Description);
            description.Foreground = Ui.Colour("Ink");
            _detail.Children.Add(description);
        }

        var actions = new WrapPanel { Margin = new Thickness(0, 4, 0, 6) };
        if (task.Status == WorkStatus.Done) actions.Children.Add(Ui.Button("Reopen", () => SetStatus(id, WorkStatus.NotStarted)));
        else if (task.Status != WorkStatus.Cancelled)
        {
            actions.Children.Add(Ui.Button("✓  Mark done", () => SetStatus(id, WorkStatus.Done), "Primary"));
            if (task.Status == WorkStatus.NotStarted) actions.Children.Add(Ui.Button("Start", () => SetStatus(id, WorkStatus.InProgress)));
        }
        else actions.Children.Add(Ui.Button("Restore", () => SetStatus(id, WorkStatus.NotStarted)));
        actions.Children.Add(Ui.Button("Edit…", () => Edit(Selected())));
        if (task.Status != WorkStatus.Cancelled) actions.Children.Add(Ui.Button("Cancel task…", () => Cancel(id), "Quiet"));
        _detail.Children.Add(actions);

        var files = t.Tasks.LinkedFiles(task.Id);
        if (files.Count > 0)
        {
            _detail.Children.Add(Ui.Muted("Linked files (double-click to open)", 12));
            foreach (var fileId in files)
            {
                var f = t.Files.File(fileId);
                _linked.Items.Add(new Choice<string>(f.CurrentPath, f.FileName + (f.Status == ItemStatus.Missing ? " (Missing)" : "")));
            }
            _detail.Children.Add(_linked);
        }
        _detail.Children.Add(Ui.Muted($"Added {Time.Show(task.RecordedAtUtc)}", 11));
        _detail.Children.Add(new Border { Height = 1, Background = Ui.Colour("Line"), Margin = new Thickness(0, 10, 0, 10) });
        _notes.SetTarget(Current.Id, TargetType.Task, task.Id, "Task notes");
    }

    private void OpenLinked()
    {
        if (_linked.SelectedItem is Choice<string> c) Ui.Open(c.Value);
    }

    // ---- changes ----

    private void QuickAdd()
    {
        var title = _quick.Text.Trim();
        if (title.Length == 0) { _quick.Focus(); return; }
        var milestone = (_milestone.SelectedItem as Choice<long>)?.Value is { } m and > 0 ? m : (long?)null;
        var task = _session.Tracker.Tasks.Create(Current.Id, title, "", Ui.Date(_quickDue), WorkStatus.NotStarted, milestone);
        _quick.Text = "";
        _quickDue.SelectedDate = null;
        _selected = task.Id;
        if (_show.SelectedItem as string is DoneTasks or CancelledTasks) _show.SelectedIndex = 0;
        _session.Refresh();
        _quick.Focus();
    }

    private void SetStatus(long id, WorkStatus status)
    {
        _session.Tracker.Tasks.SetStatus(id, status);
        _selected = id;
        _session.Refresh();
    }

    private void Cancel(long id)
    {
        var task = _session.Tracker.Tasks.Get(id);
        if (!Ui.Ask($"Cancel the task \"{task.Title}\"?\n\nIt stays in the list under Cancelled and in the history, but no longer counts for progress. You can restore it."))
            return;
        SetStatus(id, WorkStatus.Cancelled);
    }

    private void Edit(ProjectTask? task)
    {
        var project = Current;
        var t = _session.Tracker;
        var dialog = new FormDialog(task is null ? "Add task" : "Edit task", 560);
        var title = dialog.AddText("Title", task?.Title ?? _quick.Text.Trim());
        var description = dialog.AddText("Description", task?.Description ?? "", true);
        var due = dialog.AddDate("Due date (optional)", task?.DueDate ?? Ui.Date(_quickDue));
        var status = dialog.AddChoice("Status", Enum.GetValues<WorkStatus>().Select(s => new Choice<WorkStatus>(s, TaskService.Words(s))),
            task?.Status ?? WorkStatus.NotStarted);
        var chosen = (_milestone.SelectedItem as Choice<long>)?.Value is { } cm and > 0 ? cm : (long?)null;
        var milestone = dialog.AddChoice("Milestone", new[] { new Choice<long?>(null, "No milestone") }
            .Concat(t.Milestones.List(project.Id).Select(m => new Choice<long?>(m.Id, $"{m.Name} ({m.Percent}%)"))), task is null ? chosen : task.MilestoneId);
        IReadOnlyCollection<long> linked = task is null ? Array.Empty<long>() : t.Tasks.LinkedFiles(task.Id);
        var files = dialog.AddMultiChoice("Linked files (click to select)", t.Files.Files(project.Id)
            .Select(f => new Choice<long>(f.Id, Path.GetRelativePath(project.RootPath, f.CurrentPath))), linked);
        long? made = null;
        if (dialog.Run(() =>
            {
                var picked = files.SelectedItems.Cast<Choice<long>>().Select(c => c.Value).ToList();
                if (task is null)
                    made = t.Tasks.Create(project.Id, title.Text, description.Text, Ui.Date(due), FormDialog.Value<WorkStatus>(status),
                        FormDialog.Value<long?>(milestone), picked).Id;
                else
                    t.Tasks.Update(task.Id, title.Text, description.Text, Ui.Date(due), FormDialog.Value<WorkStatus>(status),
                        FormDialog.Value<long?>(milestone), picked);
            }))
        {
            if (made is not null) { _selected = made; _quick.Text = ""; _quickDue.SelectedDate = null; }
            _session.Refresh();
        }
    }
}
