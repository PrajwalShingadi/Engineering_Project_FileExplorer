namespace ProjectFileTracker.Desktop;

/// <param name="Type">What notes and history belong to, or null when the item has no record yet.</param>
/// <param name="Problem">A warning to show, or empty.</param>
/// <param name="More">Further buttons that make sense for this item.</param>
/// <param name="NoNotes">What the notes area says when <paramref name="Type"/> is null.</param>
public sealed record DetailItem(long ProjectId, KindInfo Kind, string Name, string Subtitle, string Path,
    TargetType? Type, long Id, List<(string Label, string Value)> Facts, string Problem, bool CanOpen, string NotesTitle,
    List<(string Label, Action Run)> More, string NoNotes = "Notes are available after you answer the match question");

/// <summary>The panel on the right: facts, notes and history of what is selected on the map.</summary>
public sealed class DetailsPanel : DockPanel
{
    private const double NotesHeight = 270; // the Notes/History switch and the room below it
    private readonly Session _session;
    private readonly Image _icon = new() { Width = 30, Height = 30, Stretch = Stretch.Uniform, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBox _name = new() { FontSize = 17, FontFamily = Ui.Font("DisplayFont"), FontWeight = FontWeights.SemiBold };
    private readonly TextBlock _subtitle = new()
    {
        FontFamily = Ui.Font("MonoFont"), FontSize = 11.5, Foreground = Ui.Colour("Faint"), TextTrimming = TextTrimming.CharacterEllipsis,
        Margin = new Thickness(0, 2, 0, 0)
    };
    private readonly TextBlock _problemText = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12.5, FontWeight = FontWeights.Medium };
    private readonly Dot _problemDot = new() { Size = 7, Glow = true, Margin = new Thickness(0, 5, 10, 0), VerticalAlignment = VerticalAlignment.Top };
    private readonly SquircleBorder _problem;
    private readonly Button _open;
    private readonly Button _show;
    private readonly Button _copy;
    private readonly WrapPanel _actions = Ui.Bar();
    private readonly Grid _facts = new() { Margin = new Thickness(0, 6, 0, 14) };
    private readonly RadioButton _notesChoice = new() { Content = "Notes", IsChecked = true, GroupName = "details" };
    private readonly RadioButton _historyChoice = new() { Content = "History", GroupName = "details" };
    private readonly RadioButton _previewChoice = new() { Content = "Preview", GroupName = "details" };
    private readonly PreviewPane _preview = new();
    private readonly NotesPanel _notes;
    private readonly StackPanel _history = new();
    private readonly ScrollViewer _historyScroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private DetailItem? _item;

    public DetailsPanel(Session session)
    {
        _session = session;
        _notes = new NotesPanel(session);

        _name.Style = Ui.Look("Plain");
        _name.MaxHeight = 66;
        var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        titles.Children.Add(_name);
        titles.Children.Add(_subtitle);
        // The picture of the item on a sunk squircle, beside its name and what it is in mono.
        var plate = new SquircleBorder
        {
            Child = _icon, Background = Ui.Colour("Sunk"), BorderBrush = Ui.Colour("LineSoft"), BorderThickness = 1, CornerRadius = new CornerRadius(14),
            Width = 48, Height = 48, Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Top
        };
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 14) };
        Ui.Dock(header, plate, System.Windows.Controls.Dock.Left);
        header.Children.Add(titles);

        // A warning about the item: a tinted squircle with a lamp, orange when missing, amber when waiting.
        var warning = new DockPanel();
        Ui.Dock(warning, _problemDot, System.Windows.Controls.Dock.Left);
        warning.Children.Add(_problemText);
        _problem = new SquircleBorder
        {
            Child = warning, CornerRadius = new CornerRadius(14), Padding = new Thickness(12, 9, 12, 10), Margin = new Thickness(0, 0, 0, 12)
        };

        _open = ActionButton("Open", () => Ui.Open(Current.Path), true);
        _show = ActionButton("Show in Explorer", () => Ui.ShowInExplorer(Current.Path));
        _copy = ActionButton("Copy path", () => Ui.Copy(Current.Path));

        _facts.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(86) });
        _facts.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var switcher = new Grid();
        for (var i = 0; i < 3; i++) switcher.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _notesChoice.Style = _historyChoice.Style = _previewChoice.Style = Ui.Look("Segment");
        Grid.SetColumn(_historyChoice, 1);
        Grid.SetColumn(_previewChoice, 2);
        switcher.Children.Add(_notesChoice);
        switcher.Children.Add(_historyChoice);
        switcher.Children.Add(_previewChoice);
        var segment = Ui.Track(switcher);
        segment.Margin = new Thickness(0, 10, 0, 12);

        var about = new StackPanel();
        about.Children.Add(header);
        about.Children.Add(_problem);
        about.Children.Add(_actions);
        about.Children.Add(_facts);
        var top = new ScrollViewer { Content = about, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        Ui.Dock(this, top, System.Windows.Controls.Dock.Top);
        Ui.Dock(this, segment, System.Windows.Controls.Dock.Top);
        _historyScroll.Content = _history;
        var body = new Grid();
        body.Children.Add(_notes);
        body.Children.Add(_historyScroll);
        body.Children.Add(_preview);
        Children.Add(body);
        // In a short window the facts scroll, so that the notes and their button always fit.
        SizeChanged += (_, e) => top.MaxHeight = Math.Max(90, e.NewSize.Height - NotesHeight);

        _notesChoice.Checked += (_, _) => Switch();
        _historyChoice.Checked += (_, _) => Switch();
        _previewChoice.Checked += (_, _) => Switch();
    }

    private DetailItem Current => _item ?? throw new InvalidOperationException("Select something first.");

    public void Display(DetailItem item)
    {
        _item = item;
        _icon.Source = Icons.For(item.Kind);
        _name.Text = item.Name;
        _subtitle.Text = item.Subtitle;
        _problemText.Text = item.Problem;
        var waiting = item.Problem.StartsWith("Waiting", StringComparison.Ordinal);
        _problem.Background = Ui.Colour(waiting ? "WarnSoft" : "LateSoft");
        _problemText.Foreground = Ui.Colour(waiting ? "WarnInk" : "LateInk");
        _problemDot.Fill = Ui.Colour(waiting ? "Soon" : "Accent");
        _problem.Visibility = item.Problem.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        _open.IsEnabled = _show.IsEnabled = item.CanOpen;
        _actions.Children.Clear();
        _actions.Children.Add(_open);
        _actions.Children.Add(_show);
        _actions.Children.Add(_copy);
        foreach (var (label, run) in item.More) _actions.Children.Add(ActionButton(label.Replace("+  ", ""), run));
        FillFacts(item.Facts);

        if (item.Type is { } type)
        {
            _notes.SetTarget(item.ProjectId, type, item.Id, item.NotesTitle);
            var count = _session.Tracker.Notes.For(type, item.Id).Count;
            _notesChoice.Content = count == 0 ? "Notes" : $"Notes · {count}";
        }
        else
        {
            _notes.Clear(item.NoNotes);
            _notesChoice.Content = "Notes";
        }
        Switch();
    }

    /// <summary>Opens the notes and puts the cursor in the writing box.</summary>
    public void WriteNote()
    {
        _notesChoice.IsChecked = true;
        _notes.FocusDraft();
    }

    /// <summary>A small capsule button for the row of actions; Open is the ink one.</summary>
    private static Button ActionButton(string text, Action click, bool primary = false)
    {
        var b = Ui.CapsuleButton(text, click, primary: primary, small: true);
        b.Margin = new Thickness(0, 0, 6, 6);
        return b;
    }

    // Facts whose values line up or are read character by character are set in mono.
    private static readonly HashSet<string> MonoFacts = new() { "Progress", "Full path", "Location", "Modified", "Created", "Last seen" };

    /// <summary>The facts as hairline rows: the label in faint text, the value beside it, selectable to copy.</summary>
    private void FillFacts(List<(string Label, string Value)> facts)
    {
        _facts.Children.Clear();
        _facts.RowDefinitions.Clear();
        foreach (var (label, value) in facts)
        {
            var row = _facts.RowDefinitions.Count;
            _facts.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var line = new Border { BorderBrush = Ui.Colour("LineSoft"), BorderThickness = new Thickness(0, row == 0 ? 1 : 0, 0, 1), MinHeight = 36 };
            Grid.SetRow(line, row);
            Grid.SetColumnSpan(line, 2);
            _facts.Children.Add(line);
            var name = new TextBlock
            {
                Text = label, FontSize = 12, Foreground = Ui.Colour("Faint"), Margin = new Thickness(0, 10, 8, 9), TextTrimming = TextTrimming.CharacterEllipsis
            };
            var text = Ui.ReadOnly();
            text.Text = value;
            var mono = MonoFacts.Contains(label);
            if (mono) text.FontFamily = Ui.Font("MonoFont");
            text.FontSize = mono ? 11.5 : 12.5;
            text.MaxHeight = 56;
            text.Margin = new Thickness(0, mono ? 9 : 8, 0, 8);
            text.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetRow(name, row);
            Grid.SetRow(text, row);
            Grid.SetColumn(text, 1);
            _facts.Children.Add(name);
            _facts.Children.Add(text);
        }
    }

    private void Switch()
    {
        var history = _historyChoice.IsChecked == true;
        var preview = _previewChoice.IsChecked == true;
        _notes.Visibility = history || preview ? Visibility.Collapsed : Visibility.Visible;
        _historyScroll.Visibility = history ? Visibility.Visible : Visibility.Collapsed;
        _preview.Visibility = preview ? Visibility.Visible : Visibility.Collapsed;
        if (history) Ui.Try(FillHistory);
        // A file is only opened for a preview while the preview is shown, so that nothing holds it otherwise.
        if (!preview) _preview.Show(null);
        else if (_item is { } item && File.Exists(item.Path)) _preview.Show(item.Path);
        else _preview.Show(null, "Select a file to see a preview.");
    }

    /// <summary>The preview of the selected file. Used by the screen checks.</summary>
    public PreviewPane Preview => _preview;

    private void FillHistory()
    {
        _history.Children.Clear();
        if (_item is not { Type: { } type } item)
        {
            _history.Children.Add(Ui.Muted("No history yet."));
            return;
        }
        var open = Ui.CapsuleButton("Open in Timeline", () => _session.ShowHistory(type, item.Id, item.Name), small: true);
        open.HorizontalAlignment = HorizontalAlignment.Left;
        open.Margin = new Thickness(0, 0, 0, 8);
        _history.Children.Add(open);
        var entries = _session.Tracker.Timeline.List(item.ProjectId, type, item.Id);
        if (entries.Count == 0) _history.Children.Add(Ui.Muted("No history yet."));
        foreach (var entry in entries.Take(50))
        {
            // Hairline rows: what was recorded and when, in mono, then the summary.
            var panel = new StackPanel();
            panel.Children.Add(new TextBlock
            {
                Text = $"{entry.LabelText} {entry.TimeText}", FontFamily = Ui.Font("MonoFont"), FontSize = 11, Foreground = Ui.Colour("Faint"),
                TextWrapping = TextWrapping.Wrap
            });
            panel.Children.Add(new TextBlock { Text = entry.Summary, TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.Medium, Margin = new Thickness(0, 3, 0, 0) });
            if (entry.Details.Length > 0)
            {
                var details = Ui.ReadOnly();
                details.Text = entry.Details;
                details.FontSize = 12;
                details.Foreground = Ui.Colour("Muted");
                details.MaxHeight = 90;
                details.Margin = new Thickness(0, 2, 0, 0);
                panel.Children.Add(details);
            }
            _history.Children.Add(new Border
            {
                Child = panel, BorderBrush = Ui.Colour("LineSoft"), BorderThickness = new Thickness(0, 1, 0, 0),
                Padding = new Thickness(0, 9, 4, 9), MinHeight = 44
            });
        }
    }
}
