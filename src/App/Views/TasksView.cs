namespace ProjectFileTracker.Desktop;

public sealed class TasksView : DockPanel, IProjectView, ISelects
{
    private sealed record TaskRow(long Id, string Title, string Due, string Status, string Milestone, int Files, bool Overdue);

    private readonly Session _session;
    private readonly ComboBox _filter = new() { Width = 150, Margin = new Thickness(0, 0, 8, 8) };
    private readonly DataGrid _tasks = Ui.Table(("Task", "Title", 0), ("Due date", "Due", 100), ("Status", "Status", 90),
        ("Milestone", "Milestone", 130), ("Files", "Files", 55));
    private readonly TextBox _detail = Ui.ReadOnly();
    private readonly ListBox _linked = new() { MaxHeight = 90, Margin = new Thickness(0, 0, 0, 6) };
    private readonly NotesPanel _notes;
    private Project? _project;
    private bool _loading;

    public TasksView(Session session)
    {
        _session = session;
        Margin = new Thickness(14);
        _notes = new NotesPanel(session);
        _filter.Items.Add(new Choice<WorkStatus?>(null, "All statuses"));
        foreach (var s in Enum.GetValues<WorkStatus>()) _filter.Items.Add(new Choice<WorkStatus?>(s, TaskService.Words(s)));
        _filter.SelectedIndex = 0;

        Ui.Dock(this, Ui.Bar(_filter,
            Ui.Button("+  Add task", () => Edit(null), "Primary"),
            Ui.Button("Edit task…", () => Edit(Selected())),
            Ui.Button("Open linked file", OpenLinked)),
            System.Windows.Controls.Dock.Top);

        // Overdue tasks are tinted; the selected row keeps the usual highlight.
        var overdue = new DataTrigger { Binding = new Binding("Overdue"), Value = true };
        overdue.Setters.Add(new Setter(Control.BackgroundProperty, Ui.Colour("LateSoft")));
        var chosen = new Trigger { Property = DataGridRow.IsSelectedProperty, Value = true };
        chosen.Setters.Add(new Setter(Control.BackgroundProperty, Ui.Colour("AccentSoft")));
        var style = new Style(typeof(DataGridRow), Ui.Look(typeof(DataGridRow)));
        style.Triggers.Add(overdue);
        style.Triggers.Add(chosen);
        _tasks.RowStyle = style;

        var detail = new DockPanel();
        Ui.Dock(detail, _detail, System.Windows.Controls.Dock.Top);
        Ui.Dock(detail, _linked, System.Windows.Controls.Dock.Top);
        detail.Children.Add(_notes);
        Children.Add(Ui.Split(Ui.Card(_tasks, 8), Ui.Card(detail), 2, 1));

        _filter.SelectionChanged += (_, _) => { if (!_loading && _project is not null) Ui.Try(() => Reload(_project)); };
        _tasks.SelectionChanged += (_, _) => { if (!_loading) Ui.Try(ShowDetail); };
    }

    private Project Current => _project ?? throw new InvalidOperationException("Choose a project first.");

    private ProjectTask Selected() => _tasks.SelectedItem is TaskRow r
        ? _session.Tracker.Tasks.Get(r.Id) : throw new InvalidOperationException("Select a task first.");

    public void Reload(Project project)
    {
        _loading = true;
        var selected = _project?.Id == project.Id ? (_tasks.SelectedItem as TaskRow)?.Id : null;
        _project = project;
        var t = _session.Tracker;
        var milestones = t.Milestones.List(project.Id).ToDictionary(m => m.Id, m => m.Name);
        var today = DateOnly.FromDateTime(DateTime.Today);
        var status = (_filter.SelectedItem as Choice<WorkStatus?>)?.Value;
        var rows = t.Tasks.List(project.Id, status).Select(x => new TaskRow(x.Id, x.Title, Time.Show(x.DueDate), TaskService.Words(x.Status),
            x.MilestoneId is { } m ? milestones[m] : "", t.Tasks.LinkedFiles(x.Id).Count, x.IsOverdueOn(today))).ToList();
        _tasks.ItemsSource = rows;
        _tasks.SelectedItem = rows.FirstOrDefault(r => r.Id == selected);
        _loading = false;
        ShowDetail();
    }

    public void Select(long id)
    {
        if (_filter.SelectedIndex != 0) _filter.SelectedIndex = 0;
        var row = _tasks.Items.Cast<TaskRow>().FirstOrDefault(r => r.Id == id);
        _tasks.SelectedItem = row;
        if (row is not null) _tasks.ScrollIntoView(row);
    }

    private void ShowDetail()
    {
        _linked.Items.Clear();
        if (_tasks.SelectedItem is not TaskRow row)
        {
            _detail.Text = "";
            _notes.Clear("Select a task to see its notes");
            return;
        }
        var task = _session.Tracker.Tasks.Get(row.Id);
        _detail.Text = $"{task.Title}\n{task.Description}\n\nRecorded at {Time.Show(task.RecordedAtUtc)}\nLinked files:";
        foreach (var id in _session.Tracker.Tasks.LinkedFiles(task.Id))
        {
            var f = _session.Tracker.Files.File(id);
            _linked.Items.Add(new Choice<string>(f.CurrentPath, f.FileName + (f.Status == ItemStatus.Missing ? " (Missing)" : "")));
        }
        _notes.SetTarget(Current.Id, TargetType.Task, task.Id, "Task notes");
    }

    private void OpenLinked()
    {
        if (_linked.SelectedItem is Choice<string> c) Ui.Open(c.Value);
        else Ui.Info("Select a linked file in the list on the right.");
    }

    private void Edit(ProjectTask? task)
    {
        var project = Current;
        var t = _session.Tracker;
        var dialog = new FormDialog(task is null ? "Add task" : "Edit task", 560);
        var title = dialog.AddText("Title", task?.Title ?? "");
        var description = dialog.AddText("Description", task?.Description ?? "", true);
        var due = dialog.AddDate("Due date (optional)", task?.DueDate);
        var status = dialog.AddChoice("Status", Enum.GetValues<WorkStatus>().Select(s => new Choice<WorkStatus>(s, TaskService.Words(s))),
            task?.Status ?? WorkStatus.NotStarted);
        var milestone = dialog.AddChoice("Milestone", new[] { new Choice<long?>(null, "No milestone") }
            .Concat(t.Milestones.List(project.Id).Select(m => new Choice<long?>(m.Id, $"{m.Name} ({m.Percent}%)"))), task?.MilestoneId);
        IReadOnlyCollection<long> linked = task is null ? Array.Empty<long>() : t.Tasks.LinkedFiles(task.Id);
        var files = dialog.AddMultiChoice("Linked files (click to select)", t.Files.Files(project.Id)
            .Select(f => new Choice<long>(f.Id, Path.GetRelativePath(project.RootPath, f.CurrentPath))), linked);
        if (dialog.Run(() =>
            {
                var chosen = files.SelectedItems.Cast<Choice<long>>().Select(c => c.Value).ToList();
                if (task is null)
                    t.Tasks.Create(project.Id, title.Text, description.Text, Ui.Date(due), FormDialog.Value<WorkStatus>(status),
                        FormDialog.Value<long?>(milestone), chosen);
                else
                    t.Tasks.Update(task.Id, title.Text, description.Text, Ui.Date(due), FormDialog.Value<WorkStatus>(status),
                        FormDialog.Value<long?>(milestone), chosen);
            }))
            _session.Refresh();
    }
}
