namespace ProjectFileTracker.Desktop;

public sealed class ProgressView : DockPanel, IProjectView
{
    private sealed record Row(long Id, string Name, string Share, string Tasks, string Earned, string Target, string Reached);

    private readonly Session _session;
    private readonly ProgressBar _bar = new() { Height = 18, Maximum = 100, Margin = new Thickness(0, 0, 0, 4) };
    private readonly TextBlock _summary = Ui.Text();
    private readonly DataGrid _grid = Ui.Table(("Milestone", "Name", 0), ("Share", "Share", 60), ("Tasks done", "Tasks", 90),
        ("Earned", "Earned", 70), ("Target date", "Target", 100), ("Reached", "Reached", 100));
    private readonly NotesPanel _notes;
    private Project? _project;
    private bool _loading;

    public ProgressView(Session session)
    {
        _session = session;
        Margin = new Thickness(8);
        _notes = new NotesPanel(session);
        Ui.Dock(this, _bar, System.Windows.Controls.Dock.Top);
        Ui.Dock(this, _summary, System.Windows.Controls.Dock.Top);
        Ui.Dock(this, Ui.Bar(Ui.Button("Add milestone…", () => Edit(null)), Ui.Button("Edit or mark reached…", () => Edit(Selected()))),
            System.Windows.Controls.Dock.Top);
        Children.Add(Ui.Split(_grid, _notes, 2, 1));
        _grid.SelectionChanged += (_, _) => { if (!_loading) Ui.Try(ShowNotes); };
    }

    private Project Current => _project ?? throw new InvalidOperationException("Choose a project first.");

    private Milestone Selected() => _grid.SelectedItem is Row r
        ? _session.Tracker.Milestones.Get(r.Id) : throw new InvalidOperationException("Select a milestone first.");

    public void Reload(Project project)
    {
        _loading = true;
        var selected = _project?.Id == project.Id ? (_grid.SelectedItem as Row)?.Id : null;
        _project = project;
        var p = _session.Tracker.Milestones.Progress(project.Id);
        _bar.Value = p.Percent;
        _summary.Text = $"Progress: {p.Percent:0.#}%  ({p.Basis})";
        if (p.Milestones.Count > 0)
        {
            if (p.AssignedPercent < 100) _summary.Text += $"\n{100 - p.AssignedPercent}% of the project is not yet given to a milestone.";
            if (p.TasksWithoutMilestone > 0) _summary.Text += $"\n{p.TasksWithoutMilestone} task(s) have no milestone and do not count.";
        }
        var rows = p.Milestones.Select(m => new Row(m.Milestone.Id, m.Milestone.Name, m.Milestone.Percent + "%",
            $"{m.DoneTasks} of {m.TotalTasks}", $"{m.Earned:0.#}%", Time.Show(m.Milestone.TargetDate), Time.Show(m.Milestone.ReachedDate))).ToList();
        _grid.ItemsSource = rows;
        _grid.SelectedItem = rows.FirstOrDefault(r => r.Id == selected);
        _loading = false;
        ShowNotes();
    }

    private void ShowNotes()
    {
        if (_grid.SelectedItem is Row r) _notes.SetTarget(Current.Id, TargetType.Milestone, r.Id, "Milestone notes");
        else _notes.Clear("Select a milestone to see its notes");
    }

    private void Edit(Milestone? m)
    {
        var project = Current;
        var dialog = new FormDialog(m is null ? "Add milestone" : "Edit milestone");
        var name = dialog.AddText("Name", m?.Name ?? "");
        var share = dialog.AddText("Share of the whole project, in percent", m?.Percent.ToString() ?? "");
        var target = dialog.AddDate("Target date (optional)", m?.TargetDate);
        var reached = m is null ? null : dialog.AddDate("Reached on (leave empty if not reached)", m.ReachedDate);
        if (dialog.Run(() =>
            {
                if (!int.TryParse(share.Text.Trim().TrimEnd('%'), out var percent)) throw new ArgumentException("Enter the share as a whole number.");
                if (m is null) _session.Tracker.Milestones.Add(project.Id, name.Text, percent, Ui.Date(target));
                else _session.Tracker.Milestones.Update(m.Id, name.Text, percent, Ui.Date(target), Ui.Date(reached!));
            }))
            _session.Refresh();
    }
}
