using System.ComponentModel;
using System.Windows.Input;

namespace ProjectFileTracker.Desktop;

/// <summary>The main screen: the contents of one folder, with details of what is selected.</summary>
public sealed class ExplorerView : DockPanel, IProjectView
{
    private sealed class Row(BrowseEntry entry)
    {
        public BrowseEntry Entry { get; } = entry;
        public ImageSource Icon => Icons.For(Entry.Kind);
        public string Name => Entry.Name;
        public double Fade => Entry.Missing || Entry.Waiting ? 0.45 : 1;
        public string Chip => Entry.Missing ? "Missing" : Entry.Waiting ? "Waiting for match" : "";
        public Visibility ChipVisibility => Chip.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        public string Tip => Entry.FullPath;
        public string Modified => Entry.ModifiedUtc is { } m ? Time.Show(m) : "";
        public string Type => Entry.Kind.Label;
        public string Size => Entry.SizeBytes is { } s ? Ui.Size(s) : "";
        public int Count => Entry.Notes;
        public string? Latest => Entry.LatestNote.Length == 0 ? null : Entry.LatestNote;
        public Visibility CountVisibility => Entry.Notes == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private readonly Session _session;
    private readonly DataGrid _grid = Ui.EmptyTable();
    private readonly DetailsPanel _details;
    private readonly TextBlock _count = Ui.Muted();
    private readonly TextBox _about = Ui.ReadOnly();
    private readonly Border _aboutBox;
    private readonly TextBlock _empty = Ui.Muted("This folder is empty.", 13);
    private readonly Button _open;
    private Project? _project;
    private Location _at;
    private List<BrowseEntry> _entries = new();
    private (long? Id, bool IsFolder, string Path)? _selected;
    private SortColumn _column = SortColumn.Name;
    private bool _ascending = true;
    private bool _loading;

    public ExplorerView(Session session)
    {
        _session = session;
        Margin = new Thickness(14);
        _details = new DetailsPanel(session);

        AddColumns();
        _grid.ContextMenu = Ui.Menu();

        _open = Ui.Button("Open", OpenSelected);
        var toolbar = new DockPanel { Margin = new Thickness(14, 12, 14, 4) };
        _count.VerticalAlignment = VerticalAlignment.Center;
        _count.Margin = new Thickness(8, 0, 0, 8);
        Ui.Dock(toolbar, _count, System.Windows.Controls.Dock.Right);
        toolbar.Children.Add(Ui.Bar(
            Ui.Button("+  New folder", () => NewFolder(HerePath()), "Primary"),
            _open,
            Ui.Button("Show in Explorer", () => Ui.ShowInExplorer(SelectedPath())),
            Ui.Button("Check now", () => _session.CheckNow(Current.Id), "Quiet")));

        _about.Margin = new Thickness(0);
        _about.MaxHeight = 66;
        var aboutPanel = new DockPanel();
        var label = Ui.Text("About this folder", true, 11);
        label.Foreground = Ui.Colour("AccentDark");
        label.Margin = new Thickness(0, 0, 0, 2);
        Ui.Dock(aboutPanel, label, System.Windows.Controls.Dock.Top);
        aboutPanel.Children.Add(_about);
        _aboutBox = new Border
        {
            Child = aboutPanel, Background = Ui.Colour("AccentSoft"), CornerRadius = new CornerRadius(9),
            Padding = new Thickness(12, 8, 12, 8), Margin = new Thickness(14, 0, 14, 8)
        };

        _empty.HorizontalAlignment = HorizontalAlignment.Center;
        _empty.VerticalAlignment = VerticalAlignment.Center;
        _empty.IsHitTestVisible = false;
        var table = new Grid();
        table.Children.Add(_grid);
        table.Children.Add(_empty);

        var list = new DockPanel();
        Ui.Dock(list, toolbar, System.Windows.Controls.Dock.Top);
        Ui.Dock(list, _aboutBox, System.Windows.Controls.Dock.Top);
        list.Children.Add(table);

        var layout = Ui.Split(Ui.Card(list, 0), Ui.Card(_details), 1, 1);
        layout.ColumnDefinitions[0].MinWidth = 320;
        layout.ColumnDefinitions[2].Width = new GridLength(330);
        layout.ColumnDefinitions[2].MinWidth = 270;
        Children.Add(layout);

        // A narrow window drops the less important columns instead of squeezing them all.
        _grid.SizeChanged += (_, e) => FitColumns(e.NewSize.Width);
        SizeChanged += (_, e) =>
        {
            if (e.WidthChanged) layout.ColumnDefinitions[2].Width = new GridLength(Math.Clamp(e.NewSize.Width * 0.31, 270, 340));
        };

        _grid.SelectionChanged += (_, _) =>
        {
            if (_loading) return;
            _selected = _grid.SelectedItem is Row r ? (r.Entry.Id, r.Entry.IsFolder, r.Entry.FullPath) : null;
            Ui.Try(ShowDetails);
        };
        _grid.Sorting += (_, e) =>
        {
            e.Handled = true;
            Ui.Try(() => SortBy(e.Column));
        };
        _grid.MouseDoubleClick += (_, e) =>
        {
            if (Ui.Within<DataGridRow>(e.OriginalSource) is not null) Ui.Try(OpenSelected);
        };
        _grid.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && _grid.SelectedItem is not null) { e.Handled = true; Ui.Try(OpenSelected); }
            else if (e.Key == Key.C && Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
            {
                e.Handled = true;
                Ui.Try(() => Ui.Copy(SelectedPath()));
            }
            else if (e.Key == Key.Escape) _grid.SelectedItem = null;
        };
        // A right click selects the row under the pointer first, as Windows File Explorer does.
        _grid.PreviewMouseRightButtonDown += (_, e) => _grid.SelectedItem = Ui.Within<DataGridRow>(e.OriginalSource)?.Item;
        _grid.ContextMenuOpening += (_, _) => Ui.Try(FillMenu);
    }

    private Project Current => _project ?? throw new InvalidOperationException("Choose a project first.");
    private Row? Chosen => _grid.SelectedItem as Row;
    private string HerePath() => _session.Tracker.Browse.PathOf(_at);
    private string SelectedPath() => Chosen?.Entry.FullPath ?? HerePath();

    private void AddColumns()
    {
        _grid.Columns.Add(new DataGridTemplateColumn
        {
            Header = "Name", SortMemberPath = nameof(SortColumn.Name), CellTemplate = Ui.Template("NameCell"),
            Width = new DataGridLength(1, DataGridLengthUnitType.Star), MinWidth = 180, SortDirection = ListSortDirection.Ascending
        });
        var modified = Ui.Column("Date modified", "Modified", 132, "CellMuted");
        modified.SortMemberPath = nameof(SortColumn.Modified);
        var type = Ui.Column("Type", "Type", 112, "CellMuted");
        type.SortMemberPath = nameof(SortColumn.Type);
        var size = Ui.Column("Size", "Size", 84, "CellRight");
        size.SortMemberPath = nameof(SortColumn.Size);
        _grid.Columns.Add(modified);
        _grid.Columns.Add(type);
        _grid.Columns.Add(size);
        _grid.Columns.Add(new DataGridTemplateColumn
        {
            Header = "Notes", SortMemberPath = nameof(SortColumn.Notes), CellTemplate = Ui.Template("CountCell"),
            Width = new DataGridLength(68), MinWidth = 60
        });
    }

    private void FitColumns(double width)
    {
        const double room = 16; // the scroll bar
        var used = _grid.Columns[0].MinWidth + _grid.Columns[^1].Width.Value + room;
        foreach (var column in new[] { _grid.Columns[1], _grid.Columns[3], _grid.Columns[2] }) // date, then size, then type
        {
            used += column.Width.Value;
            column.Visibility = used <= width ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    /// <summary>Moves to a folder. <paramref name="select"/> is the full path of an item to highlight.</summary>
    public void MoveTo(Location at, string? select)
    {
        if (at != _at) _selected = null;
        _at = at;
        if (select is not null) _selected = (null, false, select);
    }

    public void Reload(Project project)
    {
        if (_at.ProjectId != project.Id) { _at = new Location(project.Id, null); _selected = null; }
        _project = project;
        _entries = _session.Tracker.Browse.List(_at);
        Fill();
    }

    private void Fill()
    {
        _loading = true;
        var rows = BrowseService.Sort(_entries, _column, _ascending).Select(e => new Row(e)).ToList();
        _grid.ItemsSource = rows;
        // Find the same item again, by its record first so that a rename keeps it selected.
        Row? match = null;
        if (_selected is { } s)
            match = rows.FirstOrDefault(r => s.Id is not null && r.Entry.Id == s.Id && r.Entry.IsFolder == s.IsFolder)
                    ?? rows.OrderBy(r => r.Entry.Missing).FirstOrDefault(r => PathUtil.Same(r.Entry.FullPath, s.Path));
        _grid.SelectedItem = match;
        _selected = match is null ? null : (match.Entry.Id, match.Entry.IsFolder, match.Entry.FullPath);
        _loading = false;
        if (match is not null) _grid.ScrollIntoView(match);

        var missing = _entries.Count(e => e.Missing);
        _count.Text = $"{_entries.Count} item{(_entries.Count == 1 ? "" : "s")}" + (missing > 0 ? $" · {missing} missing" : "");
        _empty.Visibility = _entries.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        var about = _session.Tracker.Browse.About(_at);
        _about.Text = about;
        _aboutBox.Visibility = about.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        ShowDetails();
    }

    private void SortBy(DataGridColumn column)
    {
        var chosen = Enum.Parse<SortColumn>(column.SortMemberPath);
        _ascending = chosen != _column || !_ascending;
        _column = chosen;
        foreach (var c in _grid.Columns) c.SortDirection = null;
        column.SortDirection = _ascending ? ListSortDirection.Ascending : ListSortDirection.Descending;
        Fill();
    }

    private void ShowDetails()
    {
        _open.IsEnabled = Chosen is not null;
        _details.Display(Chosen is { } row ? Describe(row.Entry) : DescribeHere());
    }

    private string Relative(string path)
    {
        var parent = PathUtil.Parent(path);
        return PathUtil.Same(parent, Current.RootPath) ? "Project folder" : Path.GetRelativePath(Current.RootPath, parent);
    }

    private DetailItem Describe(BrowseEntry e)
    {
        var onDisk = File.Exists(e.FullPath) || Directory.Exists(e.FullPath);
        var facts = new List<(string, string)>();
        if (e.ModifiedUtc is { } m) facts.Add(("Modified", Time.Show(m)));
        if (e.CreatedUtc is { } c) facts.Add(("Created", Time.Show(c)));
        facts.Add(("Location", Relative(e.FullPath)));
        if (!e.IsFolder && e.Id is { } fileId) facts.Add(("Last seen", Time.Show(_session.Tracker.Files.File(fileId).LastSeenAt)));
        facts.Add(("Full path", e.FullPath));

        var problem = e.Waiting ? "Waiting for match. Use \"Review matches\" at the top to answer."
            : e.Missing ? "Missing: not found on disk. Its record, notes and history are kept." : "";
        var subtitle = e.SizeBytes is { } size ? $"{e.Kind.Label} · {Ui.Size(size)}" : e.Kind.Label;
        TargetType? type = e.Id is null ? null : e.IsFolder ? TargetType.Folder : TargetType.File;
        return new DetailItem(Current.Id, e.Kind, e.Name, subtitle, e.FullPath, type, e.Id ?? 0, facts, problem, onDisk,
            e.IsFolder ? "About this folder: what it is and related info" : "File notes");
    }

    /// <summary>With nothing selected, the panel describes the folder being looked at.</summary>
    private DetailItem DescribeHere()
    {
        var path = HerePath();
        var facts = new List<(string, string)>();
        if (_at.FolderId is { } id)
        {
            var folder = _session.Tracker.Files.Folder(id);
            facts.Add(("Created", Time.Show(folder.WindowsCreatedUtc)));
            facts.Add(("Location", Relative(path)));
            facts.Add(("Full path", path));
            var missing = folder.Status == ItemStatus.Missing;
            return new DetailItem(Current.Id, FileKinds.Folder, folder.Name, "Folder you are in", path, TargetType.Folder, id, facts,
                missing ? "Missing: not found on disk. Its record, notes and history are kept." : "", Directory.Exists(path),
                "About this folder: what it is and related info");
        }
        facts.Add(("Type", Current.ProjectType));
        facts.Add(("Full path", path));
        return new DetailItem(Current.Id, FileKinds.Folder, Current.Name, "Project", path, TargetType.Project, Current.Id, facts, "",
            Directory.Exists(path), "General notes (VM details, notes, guidelines)");
    }

    private void OpenSelected()
    {
        if (Chosen is not { Entry: var e }) return;
        if (e.IsFolder && e.Id is { } id) _session.Go(new Location(Current.Id, id), null);
        else if (e.Missing) Ui.Info("This file is missing on disk. Its notes and history are still shown on the right.");
        else Ui.Open(e.FullPath);
    }

    private void FillMenu()
    {
        var menu = _grid.ContextMenu!;
        menu.Items.Clear();
        if (Chosen is { Entry: var e })
        {
            var onDisk = File.Exists(e.FullPath) || Directory.Exists(e.FullPath);
            Ui.Entry(menu, "Open", OpenSelected, "Enter", onDisk || (e.IsFolder && e.Id is not null));
            Ui.Entry(menu, "Show in Windows Explorer", () => Ui.ShowInExplorer(e.FullPath), "", onDisk);
            Ui.Entry(menu, "Copy path", () => Ui.Copy(e.FullPath), "Ctrl+Shift+C");
            Ui.Entry(menu, "Copy name", () => Ui.Copy(e.Name));
            Ui.Line(menu);
            if (e.Id is { } id)
            {
                Ui.Entry(menu, e.IsFolder ? "Write about this folder" : "Add note", _details.WriteNote);
                Ui.Entry(menu, "View history", () => _session.ShowHistory(e.IsFolder ? TargetType.Folder : TargetType.File, id, e.Name));
                if (e.IsFolder && !e.Missing)
                {
                    Ui.Line(menu);
                    Ui.Entry(menu, "New folder inside…", () => NewFolder(e.FullPath), "", onDisk);
                }
            }
            else Ui.Entry(menu, "Review matches", () => _session.ReviewMatches(Current.Id));
        }
        else
        {
            var path = HerePath();
            var onDisk = Directory.Exists(path);
            Ui.Entry(menu, "New folder…", () => NewFolder(path), "", onDisk);
            Ui.Entry(menu, "Open in Windows Explorer", () => Ui.Open(path), "", onDisk);
            Ui.Entry(menu, "Copy folder path", () => Ui.Copy(path));
            Ui.Line(menu);
            Ui.Entry(menu, "Check files now", () => _session.CheckNow(Current.Id), "F5");
        }
    }

    private void NewFolder(string parent)
    {
        var project = Current;
        var dialog = new FormDialog("New folder");
        dialog.AddHint("The folder is created on disk inside:\n" + parent);
        var name = dialog.AddText("Folder name");
        var note = dialog.AddText("About this folder (optional)", "", true);
        if (dialog.Run(() =>
            {
                var folder = _session.Tracker.Projects.AddFolder(project.Id, parent, name.Text);
                if (!string.IsNullOrWhiteSpace(note.Text)) _session.Tracker.Notes.Add(project.Id, TargetType.Folder, folder.Id, note.Text);
                if (PathUtil.Same(parent, HerePath())) _selected = (folder.Id, true, folder.CurrentPath);
            }, "Create"))
            _session.Refresh();
    }
}
