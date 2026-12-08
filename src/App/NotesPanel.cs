using System.Windows.Input;

namespace ProjectFileTracker.Desktop;

/// <summary>Shows the notes of one item and adds new ones. There is deliberately no edit or delete.</summary>
public sealed class NotesPanel : DockPanel
{
    private readonly Session _session;
    private readonly TextBlock _title = Ui.Text("Notes", true);
    private readonly TextBlock _warning = Ui.Muted("Do not put passwords in notes. The app's database is not encrypted.", 11);
    private readonly TextBox _draft = new()
    {
        AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 70, VerticalScrollBarVisibility = ScrollBarVisibility.Auto
    };
    private readonly StackPanel _list = new();
    private readonly Button _add;
    private (long Project, TargetType Type, long Id)? _target;

    public NotesPanel(Session session)
    {
        _session = session;
        _add = Ui.Button("Add note", AddNote, "Primary");
        _add.HorizontalAlignment = HorizontalAlignment.Right;
        _add.Margin = new Thickness(0, 8, 0, 0);
        _add.ToolTip = "Ctrl+Enter";
        _warning.Margin = new Thickness(0, 6, 0, 0);
        var writing = Ui.Hinted(_draft, "Write a note…");
        writing.Margin = new Thickness(0, 8, 0, 0);

        Ui.Dock(this, _title, System.Windows.Controls.Dock.Top);
        Ui.Dock(this, _add, System.Windows.Controls.Dock.Bottom);
        Ui.Dock(this, _warning, System.Windows.Controls.Dock.Bottom);
        Ui.Dock(this, writing, System.Windows.Controls.Dock.Bottom);
        Children.Add(new ScrollViewer { Content = _list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });

        _draft.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter || Keyboard.Modifiers != ModifierKeys.Control) return;
            e.Handled = true;
            Ui.Try(AddNote);
        };
        Clear("Notes");
    }

    public void Clear(string title)
    {
        _target = null;
        _title.Text = title;
        _list.Children.Clear();
        _draft.Text = "";
        _draft.IsEnabled = _add.IsEnabled = false;
        _warning.Visibility = Visibility.Collapsed;
    }

    public void SetTarget(long projectId, TargetType type, long id, string title)
    {
        var target = (projectId, type, id);
        if (_target != target) _draft.Text = ""; // a refresh of the same item keeps what is being typed
        _target = target;
        _title.Text = title;
        _draft.IsEnabled = _add.IsEnabled = true;
        _warning.Visibility = type == TargetType.Project ? Visibility.Visible : Visibility.Collapsed;
        _list.Children.Clear();
        var notes = _session.Tracker.Notes.For(type, id);
        if (notes.Count == 0) _list.Children.Add(Ui.Muted("No notes yet."));
        foreach (var note in notes) _list.Children.Add(Card(note, notes));
    }

    public void FocusDraft()
    {
        if (_draft.IsEnabled) _draft.Focus();
    }

    private UIElement Card(Note note, List<Note> all)
    {
        var panel = new StackPanel();
        var heading = "Recorded at " + Time.Show(note.RecordedAtUtc);
        if (note.CorrectsNoteId is { } original)
            heading += $"\nCorrection to note from {Time.Show(all.First(n => n.Id == original).RecordedAtUtc)}";
        var top = new DockPanel();
        var correct = Ui.Button("Correct", () => Correct(note), "Quiet");
        correct.FontSize = 11;
        correct.Margin = new Thickness(6, -4, -6, 0);
        correct.VerticalAlignment = VerticalAlignment.Top;
        Ui.Dock(top, correct, System.Windows.Controls.Dock.Right);
        top.Children.Add(Ui.Muted(heading, 11));
        panel.Children.Add(top);
        var body = Ui.ReadOnly();
        body.Text = note.Body;
        body.Margin = new Thickness(0, 2, 0, 0);
        panel.Children.Add(body);
        return new Border
        {
            Child = panel, Background = Ui.Colour("Canvas"), CornerRadius = new CornerRadius(9),
            Padding = new Thickness(11, 9, 11, 9), Margin = new Thickness(0, 0, 4, 8)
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
