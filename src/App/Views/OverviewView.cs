namespace ProjectFileTracker.Desktop;

public sealed class OverviewView : DockPanel, IProjectView, ISelects
{
    private sealed record DateRow(long Id, string Date, string What, string File, string State, string Recorded);

    private readonly Session _session;
    private readonly TextBox _info = Ui.ReadOnly();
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

        var top = new StackPanel();
        top.Children.Add(_info);
        top.Children.Add(Ui.Bar(
            Ui.Button("Open project folder", () => Ui.Open(Current.RootPath), "Primary"),
            Ui.Button("Locate folder…", Locate),
            Ui.Button("Remove project from app", Remove, "Quiet")));
        var summary = Ui.Card(top);
        summary.Margin = new Thickness(0, 0, 0, 12);
        Ui.Dock(this, summary, System.Windows.Controls.Dock.Top);

        var right = new Grid();
        right.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        right.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        var datePart = new DockPanel();
        Ui.Dock(datePart, Ui.Text("Dates (inputs received, outputs given, Q&A submitted)", true), System.Windows.Controls.Dock.Top);
        Ui.Dock(datePart, Ui.Bar(Ui.Button("Add date…", () => EditDate(null)), Ui.Button("Correct date…", CorrectDate)),
            System.Windows.Controls.Dock.Top);
        datePart.Children.Add(_dates);
        var dateCard = Ui.Card(datePart);
        var noteCard = Ui.Card(_dateNotes);
        noteCard.Margin = new Thickness(0, 12, 0, 0);
        Grid.SetRow(noteCard, 1);
        right.Children.Add(dateCard);
        right.Children.Add(noteCard);
        Children.Add(Ui.Split(Ui.Card(_general), right, 1, 1.4));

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
        var progress = t.Milestones.Progress(project.Id);
        var warning = PathUtil.LocationWarning(project.RootPath);
        _info.Text =
            $"{(project.Description.Length > 0 ? project.Description + "\n" : "")}" +
            $"Type: {project.ProjectType}\nFolder: {project.RootPath}\n" +
            $"Progress: {progress.Percent:0.#}%  ({progress.Basis})\n" +
            $"Created in the app: {Time.Show(project.CreatedRecordedAt)}" +
            (warning is null ? "" : "\nWarning: " + warning);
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
