namespace ProjectFileTracker.Desktop;

public sealed class EmailsView : DockPanel, IProjectView, ISelects
{
    private const long All = -1, None = 0;

    private readonly Session _session;
    private readonly ComboBox _filter = new() { Width = 200, Margin = new Thickness(0, 0, 8, 8) };
    private readonly TreeView _tree = new();
    private readonly TextBox _detail = Ui.ReadOnly();
    private readonly TextBlock _where = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 0, 0, 10) };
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
        _notes = new NotesPanel(session);
        Ui.Dock(this, _where, System.Windows.Controls.Dock.Top);
        Ui.Dock(this, Ui.Bar(_filter,
            Ui.Button("Add section…", AddSection),
            Ui.Button("Set mail details…", EditDetails, "Primary"),
            Ui.Button("Open mail", () => Ui.Open(Selected().FilePath)),
            Ui.Button("Show in Explorer", () => Ui.ShowInExplorer(Selected().FilePath)),
            Ui.Button("Open mail folder", () => Ui.Open(_session.Tracker.Emails.EmailsFolder(Current.Id)?.CurrentPath ?? Current.RootPath))),
            System.Windows.Controls.Dock.Top);

        var detail = new DockPanel();
        Ui.Dock(detail, _detail, System.Windows.Controls.Dock.Top);
        detail.Children.Add(_notes);
        Children.Add(Ui.Split(Ui.Card(_tree, 10), Ui.Card(detail), 2.2, 1));

        _filter.SelectionChanged += (_, _) =>
        {
            if (_loading || _filter.SelectedItem is not Choice<long> c) return;
            _section = c.Value;
            Ui.Try(() => { LoadTree(); ShowDetail(); });
        };
        _tree.SelectedItemChanged += (_, e) =>
        {
            if (_loading) return;
            var chosen = (e.NewValue as TreeViewItem)?.Tag as long?;
            if (chosen == _email) return; // can arrive late after a refresh
            _email = chosen;
            Ui.Try(ShowDetail);
        };
    }

    private Project Current => _project ?? throw new InvalidOperationException("Choose a project first.");

    private Email Selected() =>
        _session.Tracker.Emails.List(Current.Id).FirstOrDefault(e => e.Id == _email) ?? throw new InvalidOperationException("Select a mail first.");

    public void Reload(Project project)
    {
        if (_project?.Id != project.Id) { _section = All; _email = null; }
        _project = project;
        _loading = true;
        var mailFolder = _session.Tracker.Emails.EmailsFolder(project.Id);
        _where.Text = $"Save mails from Outlook into \"{mailFolder?.RelativePath ?? "Emails"}\" (or a section folder inside it). " +
                      "They appear here. Then set Received or Sent, the date, and which mail each one replies to.";
        _filter.Items.Clear();
        _filter.Items.Add(new Choice<long>(All, "All sections"));
        foreach (var s in _session.Tracker.Emails.Sections(project.Id)) _filter.Items.Add(new Choice<long>(s.Id, s.Name));
        _filter.Items.Add(new Choice<long>(None, "No section"));
        _filter.SelectedItem = _filter.Items.Cast<Choice<long>>().FirstOrDefault(c => c.Value == _section);
        _loading = false;
        LoadTree();
        ShowDetail();
    }

    public void Select(long id)
    {
        if (_project is null) return;
        _section = All;
        _email = id;
        Reload(_project);
    }

    private void LoadTree()
    {
        _loading = true;
        var emails = _session.Tracker.Emails;
        var latest = _session.Tracker.Notes.Summaries(Current.Id, TargetType.Email);
        _tree.Items.Clear();

        TreeViewItem Item(EmailThreadNode node)
        {
            var e = node.Email;
            var date = e.MessageDate is null ? "Date not set" : Time.Show(e.MessageDate);
            var line = $"{date}    {e.Direction?.ToString() ?? "Sent/Received not set"}    {e.Title}";
            if (latest.TryGetValue(e.Id, out var n)) line += $"    — {(n.Latest.Length > 70 ? n.Latest[..70] + "…" : n.Latest)}";
            if (e.FileStatus == ItemStatus.Missing) line += "    (file Missing)";
            var item = new TreeViewItem { Header = new TextBlock { Text = line }, Tag = (long?)e.Id, IsExpanded = true, IsSelected = e.Id == _email };
            foreach (var reply in node.Replies) item.Items.Add(Item(reply));
            return item;
        }

        var groups = new List<(string Name, List<EmailThreadNode> Threads)>();
        foreach (var s in emails.Sections(Current.Id).Where(s => _section == All || _section == s.Id))
            groups.Add((s.Name, emails.Threads(Current.Id, s.Id)));
        if (_section is All or None) groups.Add(("No section", emails.Threads(Current.Id, null, true)));

        foreach (var (name, threads) in groups)
        {
            if (name == "No section" && threads.Count == 0 && _section == All) continue;
            var header = new TreeViewItem { Header = new TextBlock { Text = name, FontWeight = FontWeights.SemiBold }, IsExpanded = true };
            foreach (var node in threads) header.Items.Add(Item(node));
            _tree.Items.Add(header);
        }
        _loading = false;
    }

    private void ShowDetail()
    {
        var e = _session.Tracker.Emails.List(Current.Id).FirstOrDefault(x => x.Id == _email);
        if (e is null)
        {
            _detail.Text = "";
            _notes.Clear("Select a mail to see its notes");
            return;
        }
        _detail.Text = $"{e.Title}\n\nSection: {e.SectionName}\nDirection: {e.Direction?.ToString() ?? "not set"}\n" +
                       $"Message date (entered): {(e.MessageDate is null ? "not set" : Time.Show(e.MessageDate))}\nFile: {e.FilePath}";
        _notes.SetTarget(Current.Id, TargetType.Email, e.Id, "Mail notes (summary, actions)");
    }

    private void AddSection()
    {
        var project = Current;
        var dialog = new FormDialog("Add email section");
        dialog.AddHint("A folder with this name is created inside the mail folder.");
        var name = dialog.AddText("Section name");
        if (dialog.Run(() => _session.Tracker.Emails.AddSection(project.Id, name.Text), "Add")) _session.Refresh();
    }

    private void EditDetails()
    {
        var mail = Selected();
        var emails = _session.Tracker.Emails;
        var dialog = new FormDialog("Mail details: " + mail.Title, 560);
        var direction = dialog.AddChoice("Direction", new[]
        {
            new Choice<EmailDirection>(EmailDirection.Received, "Received"), new Choice<EmailDirection>(EmailDirection.Sent, "Sent")
        }, mail.Direction ?? EmailDirection.Received);
        var date = dialog.AddDate("Message date", mail.MessageDate);
        var section = dialog.AddChoice("Section", new[] { new Choice<long?>(null, "Automatic (from the folder it is saved in)") }
            .Concat(emails.Sections(mail.ProjectId).Select(s => new Choice<long?>(s.Id, s.Name))), mail.PickedSectionId);
        var reply = dialog.AddChoice("Reply to", new[] { new Choice<long?>(null, "Not a reply") }
            .Concat(emails.List(mail.ProjectId).Where(e => e.Id != mail.Id).Reverse()
                .Select(e => new Choice<long?>(e.Id, $"{(e.MessageDate is null ? "no date" : Time.Show(e.MessageDate))}  {e.Title}"))), mail.ReplyToId);
        var note = dialog.AddText("Add a note (optional)", "", true);
        if (dialog.Run(() =>
            {
                emails.SetDetails(mail.Id, FormDialog.Value<EmailDirection>(direction),
                    Ui.Date(date) ?? throw new ArgumentException("Choose the message date."),
                    FormDialog.Value<long?>(section), FormDialog.Value<long?>(reply));
                if (!string.IsNullOrWhiteSpace(note.Text)) _session.Tracker.Notes.Add(mail.ProjectId, TargetType.Email, mail.Id, note.Text);
            }))
            _session.Refresh();
    }
}
