namespace ProjectFileTracker.Desktop;

/// <summary>Shows the notes of one item and adds new ones. There is deliberately no edit or delete.</summary>
public sealed class NotesPanel : DockPanel
{
    private readonly Session _session;
    private readonly TextBlock _title = Ui.Text("Notes", true);
    private readonly TextBox _draft = new()
    {
        AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 64, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        Margin = new Thickness(0, 4, 0, 4)
    };
    private readonly StackPanel _list = new();
    private readonly Button _add;
    private (long Project, TargetType Type, long Id)? _target;

    public NotesPanel(Session session)
    {
        _session = session;
        _add = Ui.Button("Add note", AddNote);
        Ui.Dock(this, _title, System.Windows.Controls.Dock.Top);
        Ui.Dock(this, Ui.Bar(_add), System.Windows.Controls.Dock.Bottom);
        Ui.Dock(this, _draft, System.Windows.Controls.Dock.Bottom);
        Children.Add(new ScrollViewer { Content = _list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Clear("Notes");
    }

    public void Clear(string title)
    {
        _target = null;
        _title.Text = title;
        _list.Children.Clear();
        _draft.Text = "";
        _draft.IsEnabled = _add.IsEnabled = false;
    }

    public void SetTarget(long projectId, TargetType type, long id, string title)
    {
        var target = (projectId, type, id);
        if (_target != target) _draft.Text = ""; // a refresh of the same item keeps what is being typed
        _target = target;
        _title.Text = title;
        _draft.IsEnabled = _add.IsEnabled = true;
        _list.Children.Clear();
        var notes = _session.Tracker.Notes.For(type, id);
        if (notes.Count == 0) _list.Children.Add(Ui.Text("No notes yet."));
        foreach (var note in notes) _list.Children.Add(Card(note, notes));
    }

    private UIElement Card(Note note, List<Note> all)
    {
        var panel = new StackPanel();
        var heading = "Recorded at " + Time.Show(note.RecordedAtUtc);
        if (note.CorrectsNoteId is { } original)
            heading += $"\nCorrection to note from {Time.Show(all.First(n => n.Id == original).RecordedAtUtc)}";
        panel.Children.Add(new TextBlock { Text = heading, Foreground = Brushes.Gray, FontSize = 11, TextWrapping = TextWrapping.Wrap });
        var body = Ui.ReadOnly();
        body.Text = note.Body;
        panel.Children.Add(body);
        var correct = Ui.Button("Correct", () => Correct(note));
        correct.HorizontalAlignment = HorizontalAlignment.Left;
        correct.FontSize = 11;
        panel.Children.Add(correct);
        return new Border
        {
            Child = panel, BorderBrush = Brushes.LightGray, BorderThickness = new Thickness(0, 0, 0, 1), Margin = new Thickness(0, 0, 0, 6)
        };
    }

    private void AddNote()
    {
        if (_target is not { } t) return;
        _session.Tracker.Notes.Add(t.Project, t.Type, t.Id, _draft.Text);
        _draft.Text = "";
        _session.Refresh();
    }

    private void Correct(Note note)
    {
        var dialog = new FormDialog("Correct note");
        dialog.AddHint("The original note stays visible. Your correction is added as a new note.");
        var body = dialog.AddText("Corrected text", note.Body, true);
        if (dialog.Run(() => _session.Tracker.Notes.Add(note.ProjectId, note.TargetType, note.TargetId, body.Text, note.Id)))
            _session.Refresh();
    }
}
