using System.Windows.Input;
using Shapes = System.Windows.Shapes;
using Microsoft.Win32;

namespace ProjectFileTracker.Desktop;

/// <summary>
/// The mails of a project on a timeline, oldest on the left. Sent mails are green bubbles above the line, received
/// mails blue bubbles below it. Each bubble has the date and subject above it and the user's notes inside.
/// Clicking a bubble opens the mail; its details and notes show on the right.
/// </summary>
public sealed class EmailsView : DockPanel, IProjectView, ISelects
{
    private const long All = -1, None = 0;
    private const double Step = 250, BubbleWidth = 224, Stem = 26;

    private readonly Session _session;
    private readonly ComboBox _filter = new() { Width = 200, Margin = new Thickness(0, 0, 8, 8) };
    private readonly Grid _timeline = new() { Margin = new Thickness(20, 16, 20, 16) };
    private readonly ScrollViewer _scroll = new()
    {
        HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false
    };
    private readonly TextBlock _empty = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(24), MaxWidth = 460 };
    private readonly TextBlock _where = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 0, 0, 10) };
    private readonly TextBlock _problems = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 0, 0, 10) };
    private readonly Dictionary<long, Border> _bubbles = new();

    // The details of the selected mail, on the right.
    private readonly TextBlock _title = new() { FontSize = 19, FontFamily = Ui.Font("DisplayFont"), FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
    private readonly Border _direction = new() { CornerRadius = new CornerRadius(9), Padding = new Thickness(8, 2, 8, 2), HorizontalAlignment = HorizontalAlignment.Left };
    private readonly TextBlock _directionText = new() { FontSize = 11, FontWeight = FontWeights.SemiBold };
    private readonly Grid _facts = new() { Margin = new Thickness(0, 8, 0, 8) };
    private readonly WrapPanel _actions = Ui.Bar();
    private readonly StackPanel _about = new();
    private readonly NotesPanel _notes;

    private Project? _project;
    private long _section = All;
    private long? _email;
    private bool _loading;

    public EmailsView(Session session)
    {
        _session = session;
        Margin = new Thickness(14);
        _where.Foreground = Ui.Colour("Muted");
        _empty.Foreground = Ui.Colour("Muted");
        _notes = new NotesPanel(session);

        Ui.Dock(this, _where, System.Windows.Controls.Dock.Top);
        _problems.Foreground = Ui.Colour("WarnInk");
        Ui.Dock(this, _problems, System.Windows.Controls.Dock.Top);
        // Kept short: the everyday actions as buttons, the rest under More.
        var more = Ui.Button("More  ▾", () => { });
        more.ContextMenu = Ui.Menu();
        Ui.Entry(more.ContextMenu, "Set mail details…", () => EditDetails(Selected()));
        Ui.Entry(more.ContextMenu, "New section…", AddSection);
        Ui.Entry(more.ContextMenu, "Section colour…", ChangeSectionColour);
        Ui.Entry(more.ContextMenu, "Choose mail folder…", ChooseMailFolder);
        more.Click += (_, _) => { more.ContextMenu.PlacementTarget = more; more.ContextMenu.IsOpen = true; };
        Ui.Dock(this, Ui.Bar(_filter,
            Ui.Button("+  Add mail…", AddMail, "Primary"),
            Ui.Button("Open mail folder", OpenMailFolder),
            more,
            Legend()), System.Windows.Controls.Dock.Top);

        _scroll.Content = _timeline;
        var board = new Grid();
        board.Children.Add(_scroll);
        board.Children.Add(_empty);

        _direction.Child = _directionText;
        _facts.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(70) });
        _facts.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _title.Margin = new Thickness(0, 6, 0, 0);
        _about.Children.Add(_direction);
        _about.Children.Add(_title);
        _about.Children.Add(_facts);
        _about.Children.Add(_actions);
        var detail = new DockPanel();
        Ui.Dock(detail, new ScrollViewer { Content = _about, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = 330 },
            System.Windows.Controls.Dock.Top);
        detail.Children.Add(_notes);
        Children.Add(Ui.Split(Ui.Card(board, 0), Ui.Card(detail), 2.4, 1));

        _filter.SelectionChanged += (_, _) =>
        {
            if (_loading || _filter.SelectedItem is not Choice<long> c) return;
            _section = c.Value;
            Ui.Try(() => { Draw(); ShowDetail(); });
        };
        // The mouse wheel moves along the timeline, which is wider than it is tall.
        _scroll.PreviewMouseWheel += (_, e) =>
        {
            if (Keyboard.Modifiers != ModifierKeys.None || _scroll.ScrollableWidth <= 0) return;
            _scroll.ScrollToHorizontalOffset(_scroll.HorizontalOffset - e.Delta);
            e.Handled = true;
        };
    }

    private Project Current => _project ?? throw new InvalidOperationException("Choose a project first.");

    private Email Selected() =>
        _session.Tracker.Emails.List(Current.Id).FirstOrDefault(e => e.Id == _email) ?? throw new InvalidOperationException("Click a mail first.");

    private static (Brush Ink, Brush Soft, string Label) Look(EmailDirection? direction) => direction switch
    {
        EmailDirection.Sent => (Ui.Colour("SentInk"), Ui.Colour("SentSoft"), "Sent"),
        EmailDirection.Received => (Ui.Colour("ReceivedInk"), Ui.Colour("ReceivedSoft"), "Received"),
        _ => (Ui.Colour("Faint"), Ui.Colour("LineSoft"), "Sent or received not set")
    };

    /// <summary>
    /// The colour of a mail's dot and bubble: its section's colour when it is in a section, otherwise green for sent
    /// and blue for received. Whether it is sent or received still shows by its side of the line and its label.
    /// </summary>
    private (Brush Ink, Brush Soft) Paint(Email mail)
    {
        if (_colours.TryGetValue(mail.SectionId ?? 0, out var colour)) return Ui.SectionColour(colour);
        var (ink, soft, _) = Look(mail.Direction);
        return (ink, soft);
    }

    private static UIElement Legend()
    {
        var legend = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 8) };
        foreach (var direction in new EmailDirection?[] { EmailDirection.Sent, EmailDirection.Received })
        {
            var (ink, _, label) = Look(direction);
            legend.Children.Add(new Shapes.Ellipse { Width = 10, Height = 10, Fill = ink, Margin = new Thickness(6, 0, 6, 0) });
            legend.Children.Add(new TextBlock { Text = label, FontSize = 12, Foreground = Ui.Colour("Muted"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) });
        }
        return legend;
    }

    // ---- loading ----

    public void Reload(Project project)
    {
        if (_project?.Id != project.Id) { _section = All; _email = null; }
        _project = project;
        _loading = true;
        var mailFolder = _session.Tracker.Emails.EmailsFolder(project.Id);
        _where.Text = !_session.Tracker.Emails.HasMailFolder(project.Id)
            ? $"The mail folder \"{mailFolder?.RelativePath ?? "Emails"}\" is not on disk. Use Choose mail folder to pick the folder your mails are saved in."
            : $"Mails saved in the folder \"{mailFolder?.RelativePath ?? "Emails"}\" appear here by themselves. Click a mail to open it.";
        // Mails in the folder that could not be read are named, so that none is left out without a word.
        var problems = _session.Tracker.Actions.MailProblems(project.Id);
        _problems.Text = problems.Count == 0 ? "" : "Some mails in the mail folder could not be read:\n" + string.Join("\n", problems.Take(6))
            + (problems.Count > 6 ? $"\n… and {problems.Count - 6} more" : "");
        _problems.Visibility = problems.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        _filter.Items.Clear();
        _filter.Items.Add(new Choice<long>(All, "All mails"));
        foreach (var s in _session.Tracker.Emails.Sections(project.Id)) _filter.Items.Add(new Choice<long>(s.Id, s.Name));
        if (_filter.Items.Count > 1) _filter.Items.Add(new Choice<long>(None, "No section"));
        if (_filter.Items.Cast<Choice<long>>().All(c => c.Value != _section)) _section = All;
        _filter.SelectedItem = _filter.Items.Cast<Choice<long>>().First(c => c.Value == _section);
        // The list of sections is only shown when there are sections to choose from.
        _filter.Visibility = _filter.Items.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        _loading = false;
        Draw();
        ShowDetail();
    }

    public void Select(long id)
    {
        if (_project is null) return;
        _section = All;
        _email = id;
        Reload(_project);
        if (_bubbles.TryGetValue(id, out var bubble))
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, new Action(() => bubble.BringIntoView()));
    }

    /// <summary>The mails shown: all of them, or those of one section.</summary>
    private List<Email> Shown() => _session.Tracker.Emails.List(Current.Id)
        .Where(e => _section == All || (_section == None ? e.SectionId is null : e.SectionId == _section)).ToList();

    // ---- the timeline ----

    private Dictionary<long, string> _colours = new();

    /// <summary>A small label in the colour of a mail section.</summary>
    private static Border Chip(string text, string colour)
    {
        var (strong, soft) = Ui.SectionColour(colour);
        return new Border
        {
            Background = soft, BorderBrush = strong, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6),
            Padding = new Thickness(7, 1, 7, 1), Margin = new Thickness(0, 3, 0, 0), HorizontalAlignment = HorizontalAlignment.Left,
            Child = new TextBlock { Text = text, FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = strong, TextTrimming = TextTrimming.CharacterEllipsis }
        };
    }

    private void Draw()
    {
        _colours = _session.Tracker.Emails.Sections(Current.Id).ToDictionary(s => s.Id, s => s.Colour);
        _timeline.Children.Clear();
        _timeline.ColumnDefinitions.Clear();
        _timeline.RowDefinitions.Clear();
        _bubbles.Clear();
        var mails = Shown();
        _empty.Visibility = mails.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        _empty.Text = _session.Tracker.Emails.HasMailFolder(Current.Id)
            ? "No mails here yet. Save mails from Outlook into the mail folder, or use Add mail."
            : "The mail folder was not found on disk. Use Choose mail folder to pick the folder your mails are saved in.";
        if (mails.Count == 0) return;

        // Sent above the line, received below; mails without a direction yet go below too, in grey.
        _timeline.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto, MinHeight = 90 });
        _timeline.RowDefinitions.Add(new RowDefinition { Height = new GridLength(22) });
        _timeline.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto, MinHeight = 90 });
        var notes = _session.Tracker.Notes.Summaries(Current.Id, TargetType.Email);
        var titles = _session.Tracker.Emails.List(Current.Id).ToDictionary(e => e.Id, e => e.Title);

        for (var i = 0; i < mails.Count; i++)
        {
            _timeline.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Step) });
            var mail = mails[i];
            notes.TryGetValue(mail.Id, out var note);
            var above = mail.Direction == EmailDirection.Sent;
            var card = Card(mail, note.Count, note.Latest ?? "", mail.ReplyToId is { } r ? titles.GetValueOrDefault(r) : null, above);
            Grid.SetRow(card, above ? 0 : 2);
            Grid.SetColumn(card, i);
            _timeline.Children.Add(card);

            var dot = new Shapes.Ellipse
            {
                Width = 12, Height = 12, Fill = Paint(mail).Ink, Stroke = Ui.Colour("Surface"), StrokeThickness = 2,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetRow(dot, 1);
            Grid.SetColumn(dot, i);
            Panel.SetZIndex(dot, 1);
            _timeline.Children.Add(dot);
        }

        // The line itself, with an arrow at the end pointing to later mails.
        _timeline.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });
        var line = new Border { Height = 1.5, Background = Ui.Colour("Muted"), VerticalAlignment = VerticalAlignment.Center };
        Grid.SetRow(line, 1);
        Grid.SetColumnSpan(line, mails.Count + 1);
        _timeline.Children.Add(line);
        var arrow = new Shapes.Path
        {
            Data = Geometry.Parse("M0,0 L7,5 L0,10"), Stroke = Ui.Colour("Muted"), StrokeThickness = 1.5,
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetRow(arrow, 1);
        Grid.SetColumn(arrow, mails.Count);
        _timeline.Children.Add(arrow);
    }

    /// <summary>One mail: date and subject, then a bubble with the user's notes, joined to the line by a dotted stem.</summary>
    private FrameworkElement Card(Email mail, int noteCount, string latest, string? replyTo, bool above)
    {
        var (ink, soft, label) = Look(mail.Direction);
        var date = new TextBlock
        {
            Text = (mail.MessageDate is null ? "Date not set" : Time.Show(mail.MessageDate)) + "  ·  " + label,
            FontSize = 11.5, FontWeight = FontWeights.SemiBold, Foreground = ink
        };
        var subject = new TextBlock
        {
            Text = mail.Title, FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = Ui.Colour("Ink"),
            TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis, MaxHeight = 36, Margin = new Thickness(0, 2, 0, 0)
        };
        var heading = new StackPanel { Margin = new Thickness(2, 0, 2, 6) };
        heading.Children.Add(date);
        heading.Children.Add(subject);
        if (_colours.TryGetValue(mail.SectionId ?? 0, out var colour)) heading.Children.Add(Chip(mail.SectionName, colour));
        if (replyTo is not null)
            heading.Children.Add(new TextBlock
            {
                Text = "Reply to: " + replyTo, FontSize = 11, Foreground = Ui.Colour("Muted"), TextTrimming = TextTrimming.CharacterEllipsis
            });
        if (mail.FileStatus == ItemStatus.Missing)
            heading.Children.Add(new TextBlock { Text = "The mail file is missing", FontSize = 11, Foreground = Ui.Colour("WarnInk") });

        var message = new StackPanel();
        message.Children.Add(new TextBlock
        {
            Text = latest.Length > 0 ? latest : "No notes yet. Add what this mail is about on the right.",
            TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis, MaxHeight = 92, FontSize = 12.5,
            Foreground = latest.Length > 0 ? Ui.Colour("Ink") : Ui.Colour("Muted"), FontStyle = latest.Length > 0 ? FontStyles.Normal : FontStyles.Italic
        });
        if (noteCount > 1)
            message.Children.Add(new TextBlock { Text = noteCount == 2 ? "+1 more note" : $"+{noteCount - 1} more notes", FontSize = 11, Foreground = Ui.Colour("Muted"), Margin = new Thickness(0, 4, 0, 0) });
        var selected = mail.Id == _email;
        var (paint, fill) = Paint(mail);
        var inSection = _colours.ContainsKey(mail.SectionId ?? 0);
        var bubble = new Border
        {
            Child = message, Background = fill, BorderBrush = selected || inSection ? paint : Ui.Colour("Line"), BorderThickness = new Thickness(selected ? 2 : 1),
            CornerRadius = new CornerRadius(8), Padding = new Thickness(selected ? 11 : 12, selected ? 8 : 9, 12, 9)
        };
        _bubbles[mail.Id] = bubble;

        var stem = new Shapes.Line
        {
            X1 = 0, Y1 = 0, X2 = 0, Y2 = Stem, Stroke = paint, StrokeThickness = 1.2, StrokeDashArray = new DoubleCollection { 2, 3 },
            HorizontalAlignment = HorizontalAlignment.Center
        };
        var card = new StackPanel
        {
            Width = BubbleWidth, HorizontalAlignment = HorizontalAlignment.Center, Background = Brushes.Transparent, Cursor = Cursors.Hand,
            VerticalAlignment = above ? VerticalAlignment.Bottom : VerticalAlignment.Top,
            ToolTip = "Click to open the mail\n" + mail.FilePath, Opacity = mail.FileStatus == ItemStatus.Missing ? 0.6 : 1
        };
        if (!above) card.Children.Add(stem);
        card.Children.Add(heading);
        card.Children.Add(bubble);
        if (above) card.Children.Add(stem);
        card.MouseLeftButtonUp += (_, e) => { e.Handled = true; Ui.Try(() => Click(mail.Id)); };
        return card;
    }

    /// <summary>Selects the mail, shows its details and notes, and opens it.</summary>
    private void Click(long id)
    {
        _email = id;
        Draw();
        ShowDetail();
        var mail = Selected();
        if (mail.FileStatus == ItemStatus.Missing || !File.Exists(mail.FilePath))
            Ui.Info("The mail file was not found, so it cannot be opened. Its details and notes are still shown.");
        else Ui.Open(mail.FilePath);
    }

    // ---- the details on the right ----

    private void ShowDetail()
    {
        _facts.Children.Clear();
        _facts.RowDefinitions.Clear();
        _actions.Children.Clear();
        var e = _project is null ? null : _session.Tracker.Emails.List(Current.Id).FirstOrDefault(x => x.Id == _email);
        if (e is null)
        {
            _direction.Visibility = Visibility.Collapsed;
            _title.Text = "Click a mail on the timeline to open it. Its details and notes are shown here.";
            _title.FontWeight = FontWeights.Normal;
            _title.Foreground = Ui.Colour("Muted");
            _notes.Clear("Mail notes");
            return;
        }
        var (ink, soft, label) = Look(e.Direction);
        _direction.Visibility = Visibility.Visible;
        _direction.Background = soft;
        _directionText.Foreground = ink;
        _directionText.Text = label;
        _title.Text = e.Title;
        _title.FontWeight = FontWeights.SemiBold;
        _title.Foreground = Ui.Colour("Ink");

        var replyTo = e.ReplyToId is { } r ? _session.Tracker.Emails.List(Current.Id).FirstOrDefault(x => x.Id == r)?.Title : null;
        Fact("Date", e.MessageDate is null ? "not set" : Time.Show(e.MessageDate));
        Fact("From", e.Sender.Length > 0 ? e.Sender : "not set");
        Fact("To", e.Recipients.Length > 0 ? e.Recipients : "not set");
        Fact("Section", e.SectionName);
        if (replyTo is not null) Fact("Reply to", replyTo);
        Fact("File", Path.GetFileName(e.FilePath) + (e.FileStatus == ItemStatus.Missing ? " (missing)" : ""));

        _actions.Children.Add(Ui.Button("Open mail", () => Ui.Open(Selected().FilePath), "Primary"));
        _actions.Children.Add(Ui.Button("Set mail details…", () => EditDetails(Selected())));
        _actions.Children.Add(Ui.Button("Show in Explorer", () => Ui.ShowInExplorer(Selected().FilePath)));
        _notes.SetTarget(Current.Id, TargetType.Email, e.Id, "Mail notes: what it says, what to do. The latest shows in the bubble.");
    }

    private void Fact(string label, string value)
    {
        var row = _facts.RowDefinitions.Count;
        _facts.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var name = Ui.Muted(label);
        name.Foreground = Ui.Colour("Faint");
        name.Margin = new Thickness(0, 3, 8, 3);
        var text = Ui.ReadOnly();
        text.Text = value;
        text.FontSize = 12;
        text.MaxHeight = 52;
        text.Margin = new Thickness(0, 3, 0, 3);
        Grid.SetRow(name, row);
        Grid.SetRow(text, row);
        Grid.SetColumn(text, 1);
        _facts.Children.Add(name);
        _facts.Children.Add(text);
    }

    // ---- adding mails and their details ----

    private void AddSection()
    {
        var project = Current;
        var dialog = new FormDialog("New section");
        dialog.AddHint("Sections sort mails by topic or by who they are with, for example Client, Supplier or Site. " +
                       "Each section is a folder inside the mail folder. Mails saved in it are shown together: " +
                       "choose the section in the list at the top left.\n\nYou do not need sections. Without them, all mails are shown together.");
        var name = dialog.AddText("Section name");
        var used = _session.Tracker.Emails.Sections(project.Id).Select(s => s.Colour).ToList();
        var colour = dialog.AddControl("Colour", new ColourPicker(SectionColours.All.Except(used).FirstOrDefault() ?? SectionColours.All[0]));
        if (dialog.Run(() => _session.Tracker.Emails.AddSection(project.Id, name.Text, colour.Chosen), "Add")) _session.Refresh();
    }

    private void ChangeSectionColour()
    {
        var project = Current;
        var emails = _session.Tracker.Emails;
        var sections = emails.Sections(project.Id);
        if (sections.Count == 0) { Ui.Info("This project has no mail sections yet. Use New section to add one."); return; }
        var dialog = new FormDialog("Section colour");
        dialog.AddHint("Mails of a section show its colour on the timeline. Nothing on disk changes.");
        var first = sections.FirstOrDefault(s => s.Id == _section) ?? sections[0];
        var which = dialog.AddChoice("Section", sections.Select(s => new Choice<long>(s.Id, s.Name)), first.Id);
        var colour = dialog.AddControl("Colour", new ColourPicker(first.Colour));
        which.SelectionChanged += (_, _) => colour.Chosen = sections.Single(s => s.Id == FormDialog.Value<long>(which)).Colour;
        if (dialog.Run(() => emails.SetSectionColour(FormDialog.Value<long>(which), colour.Chosen))) _session.Refresh();
    }

    /// <summary>Twelve round swatches; one is chosen.</summary>
    private sealed class ColourPicker : WrapPanel
    {
        private readonly Dictionary<string, Border> _swatches = new();
        private string _chosen = "";

        public ColourPicker(string chosen)
        {
            foreach (var name in SectionColours.All)
            {
                var swatch = new Border
                {
                    Width = 30, Height = 30, CornerRadius = new CornerRadius(15), Margin = new Thickness(0, 0, 8, 8),
                    Background = Ui.SectionColour(name).Strong, Cursor = Cursors.Hand, ToolTip = name
                };
                swatch.MouseLeftButtonUp += (_, _) => Chosen = name;
                _swatches[name] = swatch;
                Children.Add(swatch);
            }
            Chosen = chosen;
        }

        public string Chosen
        {
            get => _chosen;
            set
            {
                _chosen = SectionColours.All.Contains(value) ? value : SectionColours.All[0];
                foreach (var (name, swatch) in _swatches)
                {
                    var on = name == _chosen;
                    swatch.BorderBrush = on ? Ui.Colour("Ink") : Brushes.Transparent;
                    swatch.BorderThickness = new Thickness(on ? 3 : 0);
                    swatch.Child = on ? new TextBlock { Text = "✓", Foreground = Ui.Colour("OnAccent"), FontWeight = FontWeights.Bold,
                        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } : null;
                }
            }
        }
    }

    private void OpenMailFolder()
    {
        var emails = _session.Tracker.Emails;
        if (!emails.HasMailFolder(Current.Id))
        {
            Ui.Info("The mail folder of this project was not found on disk. Use Choose mail folder to pick the folder your mails are saved in.");
            return;
        }
        Ui.Open(emails.EmailsFolder(Current.Id)!.CurrentPath);
    }

    /// <summary>Lets the user point the app at the folder the mails are saved in, for example after the old one was deleted.</summary>
    private void ChooseMailFolder()
    {
        var project = Current;
        var t = _session.Tracker;
        var folders = t.Files.Folders(project.Id).Where(f => f.Status == ItemStatus.Present)
            .OrderBy(f => f.RelativePath, NaturalComparer.Instance).ToList();
        if (folders.Count == 0) { Ui.Info("This project has no folders yet."); return; }
        var current = t.Emails.EmailsFolder(project.Id);
        var dialog = new FormDialog("Choose mail folder");
        dialog.AddHint("Mails saved in this folder, and in folders inside it, are shown on the timeline. Nothing on disk is changed.");
        var pick = dialog.AddChoice("Mail folder", folders.Select(f => new Choice<long>(f.Id, f.RelativePath)),
            folders.Any(f => f.Id == current?.Id) ? current!.Id : folders[0].Id);
        if (dialog.Run(() => t.Emails.ChooseMailFolder(project.Id, FormDialog.Value<long>(pick)), "Choose")) _session.Refresh();
    }

    /// <summary>
    /// Copies mails saved anywhere (for example on the desktop) into the mail folder or a section,
    /// then asks for the details of each, read from the mail itself.
    /// </summary>
    private async void AddMail()
    {
        try
        {
            var project = Current;
            var t = _session.Tracker;
            var mailFolder = t.Emails.EmailsFolder(project.Id);
            if (mailFolder is null || !t.Emails.HasMailFolder(project.Id))
                throw new ArgumentException("The mail folder of this project was not found. Use Choose mail folder first.");
            var pick = new OpenFileDialog { Title = "Choose saved mails", Filter = "Mail files (*.msg;*.eml)|*.msg;*.eml", Multiselect = true };
            if (pick.ShowDialog() != true) return;

            // Only sections whose folder is on disk can take a mail.
            var sections = t.Emails.Sections(project.Id).Where(s => t.Files.Folder(s.FolderId).Status == ItemStatus.Present).ToList();
            long? sectionId = sections.Any(s => s.Id == _section) ? _section : null;
            if (sections.Count > 0)
            {
                // Only asked when the project has sections; otherwise the mails go into the mail folder.
                var dialog = new FormDialog("Add mail");
                dialog.AddHint(pick.FileNames.Length == 1 ? "The mail is copied into the project. The original stays where it is."
                    : $"{pick.FileNames.Length} mails are copied into the project. The originals stay where they are.");
                var where = dialog.AddChoice("Put into", new[] { new Choice<long?>(null, "The mail folder (no section)") }
                    .Concat(sections.Select(s => new Choice<long?>(s.Id, s.Name))), sectionId);
                if (!dialog.Run(() => sectionId = FormDialog.Value<long?>(where), "Add")) return;
            }
            var folder = sectionId is { } id ? t.Files.Folder(sections.Single(s => s.Id == id).FolderId).CurrentPath : mailFolder.CurrentPath;

            var copied = new List<string>();
            var problems = new List<string>();
            IsEnabled = false;
            try
            {
                await System.Threading.Tasks.Task.Run(() =>
                {
                    foreach (var file in pick.FileNames)
                    {
                        try { copied.Add(t.Actions.CopyIn(project.Id, folder, file)); }
                        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
                        {
                            problems.Add($"{Path.GetFileName(file)}: {e.Message}");
                        }
                    }
                    // Only the mail folder is looked at, so this is quick even on a big project.
                    if (copied.Count > 0) t.Actions.FindNewMails(project.Id);
                });
            }
            finally { IsEnabled = true; }
            _session.Refresh();
            if (problems.Count > 0) Ui.Info("Not every mail was added:\n\n" + string.Join("\n", problems.Take(8)));
            foreach (var path in copied)
                if (t.Emails.List(project.Id).FirstOrDefault(e => PathUtil.Same(e.FilePath, path)) is { } mail && !EditDetails(mail))
                    break;
        }
        catch (Exception e) { Ui.Error(e); }
    }

    /// <summary>The details of a mail, filled in from the mail file when they are not set yet. Returns whether they were saved.</summary>
    private bool EditDetails(Email mail)
    {
        var emails = _session.Tracker.Emails;
        var dialog = new FormDialog("Mail details: " + mail.FileTitle, 580);
        dialog.AddHint("File: " + Path.GetFileName(mail.FilePath));
        TextBlock? readout = null;
        TextBox subject = null!, from = null!, to = null!;
        ComboBox direction = null!, section = null!;
        DatePicker date = null!;
        var chosenByHand = false; // once the user picks Sent or Received, the app no longer offers one
        var setting = false;
        void Pick(EmailDirection d)
        {
            setting = true;
            direction.SelectedIndex = d == EmailDirection.Sent ? 1 : 0;
            setting = false;
        }

        // Fills the boxes from the mail itself. The user checks them before saving.
        void ReadMail(bool quiet)
        {
            try
            {
                var info = MailReader.Read(mail.FilePath);
                if (info.Subject.Length > 0) subject.Text = info.Subject;
                if (info.From.Length > 0) from.Text = info.From;
                if (info.To.Length > 0) to.Text = info.To;
                if (info.Date is { } d) date.SelectedDate = d.LocalDateTime.Date;
                if (mail.Direction is null && !chosenByHand && emails.SuggestDirection(mail, FormDialog.Value<long?>(section), info.From) is { } d2)
                    Pick(d2);
                readout!.Text = "Filled in from the mail. Check them, then save.";
            }
            catch (ArgumentException e)
            {
                if (quiet) readout!.Text = "Could not read the details from this mail. Enter them by hand.";
                else Ui.Info(e.Message);
            }
        }

        dialog.AddButton("Read details from the mail", () => ReadMail(false));
        readout = dialog.AddHint("");
        direction = dialog.AddChoice("Sent or received", new[]
        {
            new Choice<EmailDirection>(EmailDirection.Received, "Received (below the line)"),
            new Choice<EmailDirection>(EmailDirection.Sent, "Sent (above the line)")
        }, mail.Direction ?? emails.SuggestDirection(mail) ?? EmailDirection.Received);
        direction.SelectionChanged += (_, _) => { if (!setting) chosenByHand = true; };
        if (mail.Direction is null && emails.SuggestDirection(mail) is not null)
            dialog.AddHint("Offered from the name of the section or folder the mail is in. Check it before saving.");
        date = dialog.AddDate("Date", mail.MessageDate);
        subject = dialog.AddText("Subject", mail.Subject);
        from = dialog.AddText("From", mail.Sender);
        to = dialog.AddText("To", mail.Recipients);
        section = dialog.AddChoice("Section", new[] { new Choice<long?>(null, "Automatic (from the folder it is saved in)") }
            .Concat(emails.Sections(mail.ProjectId).Select(s => new Choice<long?>(s.Id, s.Name))), mail.PickedSectionId);
        // A section named like "Sent" or "Inbox" says what the mail is, unless the user has already chosen.
        section.SelectionChanged += (_, _) =>
        {
            if (!chosenByHand && mail.Direction is null && emails.SuggestDirection(mail, FormDialog.Value<long?>(section), from.Text) is { } d) Pick(d);
        };
        var reply = dialog.AddChoice("Reply to (the earlier mail this one answers)", new[] { new Choice<long?>(null, "Not a reply") }
            .Concat(emails.List(mail.ProjectId).Where(e => e.Id != mail.Id).Reverse()
                .Select(e => new Choice<long?>(e.Id, $"{(e.MessageDate is null ? "no date" : Time.Show(e.MessageDate))}  {e.Title}"))), mail.ReplyToId);
        dialog.AddHint("If this mail answers another mail, choose that one. The timeline then shows \"Reply to\" with its subject, " +
                       "so you can follow a conversation. Leave \"Not a reply\" for a new topic.");
        var note = dialog.AddText("Note: what the mail says or asks (shown in the bubble, optional)", "", true);

        // Details that were never set are read at once, so usually there is nothing to type.
        if (mail.Subject.Length == 0 && mail.Sender.Length == 0 && MailReader.CanRead(mail.FilePath)) ReadMail(true);

        if (!dialog.Run(() =>
            {
                emails.SetDetails(mail.Id, FormDialog.Value<EmailDirection>(direction),
                    Ui.Date(date) ?? throw new ArgumentException("Choose the date of the mail."),
                    FormDialog.Value<long?>(section), FormDialog.Value<long?>(reply), subject.Text, from.Text, to.Text);
                if (!string.IsNullOrWhiteSpace(note.Text)) _session.Tracker.Notes.Add(mail.ProjectId, TargetType.Email, mail.Id, note.Text);
            }))
            return false;
        _email = mail.Id;
        _session.Refresh();
        return true;
    }
}
