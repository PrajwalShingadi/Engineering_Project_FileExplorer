using System.Windows.Input;

namespace ProjectFileTracker.Desktop;

/// <summary>Shows the notes of one item and adds new ones. There is deliberately no edit or delete.</summary>
public sealed class NotesPanel : DockPanel
{
    private readonly Session _session;
    private readonly TextBlock _title = new()
    {
        Text = "Notes", FontFamily = Ui.Font("DisplayFont"), FontSize = 15, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, 0, 0, 10)
    };
    private readonly TextBlock _warning = Ui.Muted("Notes are stored without encryption. Do not keep passwords here.", 11.5);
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
        _add = Ui.CapsuleButton("Add note", AddNote, primary: true, small: true);
        _add.HorizontalAlignment = HorizontalAlignment.Right;
        _add.Margin = new Thickness(0, 10, 0, 0);
        _add.ToolTip = "Ctrl+Enter";
        _warning.Foreground = Ui.Colour("Faint");
        _warning.Margin = new Thickness(0, 8, 0, 0);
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
        if (notes.Count == 0)
        {
            var none = Ui.Muted("No notes yet. Write the first one below.", 12.5);
            none.Foreground = Ui.Colour("Faint");
            _list.Children.Add(none);
        }
        foreach (var note in notes) _list.Children.Add(Card(note, notes));
    }

    public void FocusDraft()
    {
        if (_draft.IsEnabled) _draft.Focus();
    }

    /// <summary>
    /// A note on a sunk squircle panel: when it was recorded in faint text, Correct on the right, and the note itself.
    /// </summary>
    private UIElement Card(Note note, List<Note> all)
    {
        var panel = new StackPanel();
        var heading = "Recorded " + Time.Show(note.RecordedAtUtc);
        if (note.CorrectsNoteId is { } original)
            heading += $"\nCorrection to the note recorded {Time.Show(all.First(n => n.Id == original).RecordedAtUtc)}";
        var top = new DockPanel();
        var correct = Ui.Button("Correct", () => Correct(note), "Quiet");
        correct.FontSize = 11.5;
        correct.FontWeight = FontWeights.Normal;
        correct.MinHeight = 24;
        correct.Height = 24;
        correct.Padding = new Thickness(9, 0, 9, 0);
        correct.Margin = new Thickness(6, -4, -8, 0);
        correct.VerticalAlignment = VerticalAlignment.Top;
        Ui.Dock(top, correct, System.Windows.Controls.Dock.Right);
        var meta = Ui.Muted(heading, 11.5);
        meta.Foreground = Ui.Colour("Faint");
        top.Children.Add(meta);
        panel.Children.Add(top);
        var body = Ui.ReadOnly();
        body.Text = note.Body;
        body.FontSize = 13.5;
        body.Margin = new Thickness(0, 4, 0, 0);
        panel.Children.Add(body);
        return new SquircleBorder
        {
            Child = panel, Background = Ui.Colour("Sunk"), BorderBrush = Ui.Colour("LineSoft"), BorderThickness = 1, CornerRadius = new CornerRadius(14),
            Padding = new Thickness(14, 11, 14, 8), Margin = new Thickness(0, 0, 4, 8)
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
