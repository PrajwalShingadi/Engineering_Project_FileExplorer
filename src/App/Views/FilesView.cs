namespace ProjectFileTracker.Desktop;

public sealed class FilesView : DockPanel, IProjectView
{
    private sealed record FileRow(long? Id, string Name, string Folder, string FullPath, string Size, string Created, string Modified,
        int Notes, string Latest, string Status);

    private readonly Session _session;
    private readonly TreeView _tree = new();
    private readonly DataGrid _files = Ui.Table(("Name", "Name", 190), ("Folder", "Folder", 120), ("Size", "Size", 70),
        ("Windows created", "Created", 125), ("Windows last modified", "Modified", 135), ("Notes", "Notes", 55),
        ("Latest note", "Latest", 160), ("Status", "Status", 110), ("Full path", "FullPath", 320));
    private readonly TextBox _detail = Ui.ReadOnly();
    private readonly NotesPanel _notes;
    private Project? _project;
    private long? _folderId; // null means the whole project
    private bool _loading;

    public FilesView(Session session)
    {
        _session = session;
        Margin = new Thickness(8);
        _notes = new NotesPanel(session);
        Ui.Dock(this, Ui.Bar(
            Ui.Button("New folder…", NewFolder),
            Ui.Button("Open", () => Ui.Open(SelectedPath())),
            Ui.Button("Show in Explorer", () => Ui.ShowInExplorer(SelectedPath())),
            Ui.Button("View history", History),
            Ui.Button("Show folder details", () => { _files.SelectedItem = null; ShowDetail(); })),
            System.Windows.Controls.Dock.Top);

        var detail = new DockPanel();
        Ui.Dock(detail, _detail, System.Windows.Controls.Dock.Top);
        detail.Children.Add(_notes);
        Children.Add(Ui.Split(Ui.Split(_tree, _files, 1, 3), detail, 3, 1.2));

        _tree.SelectedItemChanged += (_, e) =>
        {
            if (_loading || e.NewValue is not TreeViewItem item) return;
            if (item.Tag as long? == _folderId) return; // can arrive late after a refresh
            _folderId = item.Tag as long?;
            Ui.Try(() => { LoadFiles(null); ShowDetail(); });
        };
        _files.SelectionChanged += (_, _) => { if (!_loading) Ui.Try(ShowDetail); };
        _files.MouseDoubleClick += (_, _) => { if (_files.SelectedItem is FileRow r) Ui.Try(() => Ui.Open(r.FullPath)); };
    }

    private Project Current => _project ?? throw new InvalidOperationException("Choose a project first.");

    public void Reload(Project project)
    {
        _loading = true;
        var same = _project?.Id == project.Id;
        if (!same) { _folderId = null; _tree.Items.Clear(); }
        var selected = same ? (_files.SelectedItem as FileRow)?.FullPath : null;
        _project = project;
        LoadTree();
        _loading = false;
        LoadFiles(selected);
        ShowDetail();
    }

    private void LoadTree()
    {
        var folders = _session.Tracker.Files.Folders(Current.Id);
        if (_folderId is { } f && folders.All(x => x.Id != f)) _folderId = null;
        var counts = _session.Tracker.Notes.Summaries(Current.Id, TargetType.Folder);
        // Large templates stay readable: folders start closed, and the ones you opened stay open.
        var open = new HashSet<long>();
        Remember(_tree.Items, open);
        var selectedPath = folders.FirstOrDefault(x => x.Id == _folderId)?.CurrentPath;
        _tree.Items.Clear();
        var root = new TreeViewItem { Header = Current.Name + " (all files)", IsExpanded = true, IsSelected = _folderId is null };
        _tree.Items.Add(root);
        var byPath = new Dictionary<string, TreeViewItem>(PathUtil.Comparer) { [Current.RootPath] = root };
        foreach (var folder in folders.OrderBy(x => x.Status).ThenBy(x => x.CurrentPath.Length).ThenBy(x => x.CurrentPath))
        {
            var header = folder.Name;
            if (counts.TryGetValue(folder.Id, out var n)) header += $"  [{n.Count} note{(n.Count == 1 ? "" : "s")}]";
            if (folder.Status == ItemStatus.Missing) header += "  (Missing)";
            var item = new TreeViewItem { Header = header, Tag = (long?)folder.Id, IsSelected = _folderId == folder.Id,
                IsExpanded = open.Contains(folder.Id) || (selectedPath is not null && PathUtil.IsUnder(selectedPath, folder.CurrentPath)) };
            if (folder.Status == ItemStatus.Missing) item.Foreground = Brushes.Gray;
            var parent = byPath.TryGetValue(PathUtil.Parent(folder.CurrentPath), out var p) ? p : root;
            parent.Items.Add(item);
            if (folder.Status == ItemStatus.Present) byPath[folder.CurrentPath] = item;
        }
    }

    private static void Remember(ItemCollection items, HashSet<long> open)
    {
        foreach (var item in items.OfType<TreeViewItem>())
        {
            if (item.IsExpanded && item.Tag is long id) open.Add(id);
            Remember(item.Items, open);
        }
    }

    private void LoadFiles(string? select)
    {
        _loading = true;
        var t = _session.Tracker;
        var root = Current.RootPath;
        var folder = _folderId is { } id ? t.Files.Folder(id) : null;
        bool Shown(string path) => folder is null || PathUtil.IsUnder(path, folder.CurrentPath);
        var notes = t.Notes.Summaries(Current.Id, TargetType.File);
        string Relative(string path) => Path.GetRelativePath(root, PathUtil.Parent(path));

        var rows = t.Files.Files(Current.Id).Where(f => Shown(f.CurrentPath)).Select(f =>
        {
            notes.TryGetValue(f.Id, out var n);
            return new FileRow(f.Id, f.FileName, Relative(f.CurrentPath), f.CurrentPath, Ui.Size(f.SizeBytes), Time.Show(f.WindowsCreatedUtc),
                Time.Show(f.WindowsModifiedUtc), n.Count, n.Latest ?? "", f.Status.ToString());
        }).ToList();
        // Items that are on disk but not linked yet, because the app is waiting for an answer.
        rows.AddRange(t.Matches.Pending(Current.Id).Where(p => !p.IsFolder && Shown(p.CandidatePath))
            .GroupBy(p => p.CandidatePath).Select(g => new FileRow(null, Path.GetFileName(g.Key), Relative(g.Key), g.Key, "", "", "", 0, "",
                "Waiting for match")));
        rows = rows.OrderBy(r => r.Folder).ThenBy(r => r.Name).ToList();
        _files.ItemsSource = rows;
        _files.SelectedItem = rows.FirstOrDefault(r => r.FullPath == select);
        _loading = false;
    }

    private void ShowDetail()
    {
        var t = _session.Tracker;
        if (_files.SelectedItem is FileRow row)
        {
            if (row.Id is not { } fileId)
            {
                _detail.Text = $"{row.FullPath}\n\nWaiting for match. Use \"Review matches\" at the top to answer.";
                _notes.Clear("Notes are available after you answer");
                return;
            }
            var f = t.Files.File(fileId);
            _detail.Text = $"{f.CurrentPath}\n\nStatus: {f.Status}\nSize: {Ui.Size(f.SizeBytes)}\nWindows created: {Time.Show(f.WindowsCreatedUtc)}\n" +
                           $"Windows last modified: {Time.Show(f.WindowsModifiedUtc)}\nLast seen: {Time.Show(f.LastSeenAt)}";
            _notes.SetTarget(Current.Id, TargetType.File, f.Id, "File notes");
        }
        else if (_folderId is { } id)
        {
            var folder = t.Files.Folder(id);
            var notes = t.Notes.For(TargetType.Folder, id);
            var corrected = notes.Where(n => n.CorrectsNoteId is not null).Select(n => n.CorrectsNoteId!.Value).ToHashSet();
            var about = notes.FirstOrDefault(n => !corrected.Contains(n.Id))?.Body ?? "Not written yet. Add a note below.";
            _detail.Text = $"{folder.CurrentPath}\n\nStatus: {folder.Status}\nWindows created: {Time.Show(folder.WindowsCreatedUtc)}\n" +
                           $"Number of notes: {notes.Count}\n\nAbout this folder (latest note):\n{about}";
            _notes.SetTarget(Current.Id, TargetType.Folder, id, "About this folder: what it is and related info");
        }
        else
        {
            _detail.Text = Current.RootPath;
            _notes.SetTarget(Current.Id, TargetType.Project, Current.Id, "Project general notes");
        }
    }

    private string SelectedPath() =>
        _files.SelectedItem is FileRow r ? r.FullPath
        : _folderId is { } id ? _session.Tracker.Files.Folder(id).CurrentPath
        : Current.RootPath;

    private void History()
    {
        if (_files.SelectedItem is FileRow { Id: { } file } r) _session.ShowHistory(TargetType.File, file, r.Name);
        else if (_files.SelectedItem is null && _folderId is { } id) _session.ShowHistory(TargetType.Folder, id, _session.Tracker.Files.Folder(id).Name);
        else Ui.Info("Select a tracked file or folder first.");
    }

    private void NewFolder()
    {
        var project = Current;
        var parent = _folderId is { } id ? _session.Tracker.Files.Folder(id).CurrentPath : project.RootPath;
        var dialog = new FormDialog("New folder");
        dialog.AddHint("The folder is created on disk inside:\n" + parent);
        var name = dialog.AddText("Folder name");
        var note = dialog.AddText("About this folder (optional)", "", true);
        if (dialog.Run(() =>
            {
                var folder = _session.Tracker.Projects.AddFolder(project.Id, parent, name.Text);
                if (!string.IsNullOrWhiteSpace(note.Text)) _session.Tracker.Notes.Add(project.Id, TargetType.Folder, folder.Id, note.Text);
            }, "Create"))
            _session.Refresh();
    }
}
