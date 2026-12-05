using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;

namespace ProjectFileTracker.Desktop;

/// <summary>The window: projects and folders on the left, address bar and search on top, the chosen screen below.</summary>
public sealed class MainWindow : Window
{
    private const string BackGlyph = "", ForwardGlyph = "", UpGlyph = "";

    private readonly Tracker _tracker;
    private readonly WatchService _watch;
    private readonly Session _session;
    private readonly NavigationHistory _history = new();

    // Sidebar
    private readonly TreeView _tree = new();
    private readonly Dictionary<Location, TreeViewItem> _nodes = new();
    private readonly HashSet<Location> _open = new();
    private readonly TextBlock _status;

    // Top bar
    private readonly Button _back;
    private readonly Button _forward;
    private readonly Button _up;
    private readonly StackPanel _crumbs = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    private readonly ScrollViewer _crumbScroll = new()
    {
        HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled
    };
    private readonly TextBox _address = new() { Visibility = Visibility.Collapsed };
    private readonly TextBox _query = new() { Height = 36 };
    private readonly ComboBox _scope = new() { Width = 128, Height = 36, Margin = new Thickness(6, 0, 0, 0) };
    private readonly DispatcherTimer _typing = new() { Interval = TimeSpan.FromMilliseconds(300) };

    // Content
    private readonly Border _banner;
    private readonly TextBlock _bannerText = new() { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _bannerButton;
    private readonly TabControl _tabs = new();
    private readonly DockPanel _main = new();
    private readonly Grid _body = new();
    private readonly StackPanel _welcome = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private readonly ExplorerView _explorer;
    private readonly SearchView _results;
    private readonly TimelineView _timeline;
    private readonly TabItem _filesTab;
    private readonly TabItem _overviewTab;
    private readonly TabItem _emailsTab;
    private readonly TabItem _tasksTab;
    private readonly TabItem _progressTab;
    private readonly TabItem _timelineTab;

    private readonly Dictionary<long, bool> _rootMissing = new();
    private readonly Dictionary<long, string> _watched = new(); // project id -> folder being watched
    private Action _bannerAction = () => { };
    private bool _loading;

    public MainWindow(Tracker tracker, WatchService watch, string? startupProblem)
    {
        _tracker = tracker;
        _watch = watch;
        _session = new Session(tracker, RefreshAll, ShowHistory, (at, select) => Go(at, select), CheckNow, ReviewMatches);
        Ui.Dress(this);
        Title = Ui.AppName;
        Width = Math.Min(1380, SystemParameters.WorkArea.Width);
        Height = Math.Min(860, SystemParameters.WorkArea.Height);
        MinWidth = 960;
        MinHeight = 580;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        _status = Ui.Muted("", 11);
        _status.Foreground = Ui.Colour("Faint");
        _back = Ui.IconButton(BackGlyph, "Back (Alt+Left)", GoBack);
        _forward = Ui.IconButton(ForwardGlyph, "Forward (Alt+Right)", GoForward);
        _up = Ui.IconButton(UpGlyph, "Up one folder (Alt+Up)", GoUp);

        _explorer = new ExplorerView(_session);
        _results = new SearchView(_session, Reveal) { Visibility = Visibility.Collapsed };
        _timeline = new TimelineView(_session);
        _filesTab = Tab("Files", _explorer);
        _overviewTab = Tab("Overview", new OverviewView(_session), 920, 600);
        _emailsTab = Tab("Emails", new EmailsView(_session), 760, 560);
        _tasksTab = Tab("Tasks", new TasksView(_session), 860, 530);
        _progressTab = Tab("Progress", new ProgressView(_session), 860, 500);
        _timelineTab = Tab("Timeline", _timeline, 760, 440);

        _bannerButton = Ui.Button("", () => _bannerAction(), "Primary");
        _bannerButton.Margin = new Thickness(12, 0, 0, 0);
        _bannerText.Foreground = Ui.Colour("WarnInk");
        var bannerRow = new DockPanel();
        Ui.Dock(bannerRow, _bannerButton, Dock.Right);
        bannerRow.Children.Add(_bannerText);
        _banner = new Border
        {
            Child = bannerRow, Background = Ui.Colour("WarnSoft"), CornerRadius = new CornerRadius(10),
            Padding = new Thickness(14, 9, 10, 9), Margin = new Thickness(14, 0, 14, 8), Visibility = Visibility.Collapsed
        };

        Ui.Dock(_main, TopBar(), Dock.Top);
        Ui.Dock(_main, _banner, Dock.Top);
        _body.Children.Add(_tabs);
        _body.Children.Add(_results);
        _main.Children.Add(_body);

        var hello = Ui.Text("Welcome", true, 22);
        hello.HorizontalAlignment = HorizontalAlignment.Center;
        _welcome.Children.Add(hello);
        _welcome.Children.Add(Ui.Muted("Create your first project to start browsing, noting and tracking its files.", 13));
        var start = Ui.Button("+  New project", NewProject, "Primary");
        start.HorizontalAlignment = HorizontalAlignment.Center;
        start.Margin = new Thickness(0, 16, 0, 0);
        _welcome.Children.Add(start);

        var content = new Grid();
        content.Children.Add(_main);
        content.Children.Add(_welcome);

        var layout = new Grid();
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(284), MinWidth = 210, MaxWidth = 520 });
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var sidebar = Sidebar();
        var splitter = new GridSplitter { Width = 4, HorizontalAlignment = HorizontalAlignment.Stretch, Background = Brushes.Transparent };
        Grid.SetColumn(splitter, 1);
        Grid.SetColumn(content, 2);
        layout.Children.Add(sidebar);
        layout.Children.Add(splitter);
        layout.Children.Add(content);
        Content = layout;

        _tree.SelectedItemChanged += (_, e) =>
        {
            if (!_loading && (e.NewValue as TreeViewItem)?.Tag is Location at && _history.Current != at)
                Ui.Try(() => Go(at, null, at.FolderId is not null));
        };
        _tabs.SelectionChanged += (_, e) => { if (!_loading && e.Source == _tabs) Ui.Try(ReloadTab); };
        _typing.Tick += (_, _) => Ui.Try(RunSearch);
        _query.TextChanged += (_, _) =>
        {
            if (_loading) return;
            _typing.Stop();
            _typing.Start();
        };
        _query.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { e.Handled = true; Ui.Try(CloseSearch); }
            else if (e.Key == Key.Enter) { e.Handled = true; Ui.Try(() => { RunSearch(); _results.FocusResults(); }); }
            else if (e.Key == Key.Down) { e.Handled = true; _results.FocusResults(); }
        };
        _scope.SelectionChanged += (_, _) => { if (!_loading) Ui.Try(RunSearch); };
        PreviewKeyDown += (_, e) => Ui.Try(() => Shortcut(e));
        PreviewMouseDown += (_, e) =>
        {
            if (e.ChangedButton == MouseButton.XButton1) { e.Handled = true; Ui.Try(GoBack); }
            else if (e.ChangedButton == MouseButton.XButton2) { e.Handled = true; Ui.Try(GoForward); }
        };
        _watch.Scanned += (id, result) => Dispatcher.BeginInvoke(new Action(() => Ui.Try(() => OnScanned(id, result))));
        _watch.Failed += (_, error) => Dispatcher.BeginInvoke(new Action(() => _status.Text = "Could not check files: " + error.Message + " Trying again."));

        Loaded += (_, _) => Ui.Try(() =>
        {
            RefreshView();
            // Check every project once at launch, in the background.
            foreach (var p in _tracker.Projects.List())
            {
                _watched[p.Id] = p.RootPath;
                _watch.Start(p);
            }
            if (startupProblem is not null) Ui.Info(startupProblem);
        });
    }

    private Location? Here => _history.Current;
    private Project? Selected => Here is { } at ? _tracker.Projects.Get(at.ProjectId) : null;

    // ---- building the window ----

    private UIElement Sidebar()
    {
        var logo = new Border
        {
            Width = 28, Height = 28, CornerRadius = new CornerRadius(8), Background = Ui.Colour("Accent"), Margin = new Thickness(0, 0, 10, 0),
            Child = new TextBlock
            {
                Text = "PF", Foreground = Brushes.White, FontWeight = FontWeights.Bold, FontSize = 12,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
            }
        };
        var brand = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(4, 2, 0, 16) };
        brand.Children.Add(logo);
        brand.Children.Add(new TextBlock { Text = Ui.AppName, FontWeight = FontWeights.Bold, FontSize = 14, VerticalAlignment = VerticalAlignment.Center });

        var add = Ui.Button("+  New project", NewProject, "Primary");
        add.Margin = new Thickness(0, 0, 0, 18);
        add.MinHeight = 38;

        var label = Ui.Text("PROJECTS", true, 11);
        label.Foreground = Ui.Colour("Faint");
        label.Margin = new Thickness(6, 0, 0, 6);

        var template = Ui.Button("Template folders…", TemplateSettings, "Quiet");
        template.HorizontalAlignment = HorizontalAlignment.Left;
        template.Margin = new Thickness(0, 0, 0, 4);
        _status.Margin = new Thickness(9, 0, 0, 0);
        var bottom = new StackPanel();
        bottom.Children.Add(template);
        bottom.Children.Add(_status);
        var foot = new Border
        {
            Child = bottom, BorderBrush = Ui.Colour("Line"), BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(0, 8, 0, 0)
        };

        ScrollViewer.SetHorizontalScrollBarVisibility(_tree, ScrollBarVisibility.Disabled);
        var panel = new DockPanel { Margin = new Thickness(12, 14, 8, 10) };
        Ui.Dock(panel, brand, Dock.Top);
        Ui.Dock(panel, add, Dock.Top);
        Ui.Dock(panel, label, Dock.Top);
        Ui.Dock(panel, foot, Dock.Bottom);
        panel.Children.Add(_tree);
        return new Border { Child = panel, Background = Ui.Colour("Surface"), BorderBrush = Ui.Colour("Line"), BorderThickness = new Thickness(0, 0, 1, 0) };
    }

    private UIElement TopBar()
    {
        var arrows = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 8, 0) };
        arrows.Children.Add(_back);
        arrows.Children.Add(_forward);
        arrows.Children.Add(_up);

        _crumbScroll.Content = _crumbs;
        _address.BorderThickness = new Thickness(0);
        _address.VerticalContentAlignment = VerticalAlignment.Center;
        var inside = new Grid();
        inside.Children.Add(_crumbScroll);
        inside.Children.Add(_address);
        var address = new Border
        {
            Child = inside, Height = 36, Background = Ui.Colour("Surface"), BorderBrush = Ui.Colour("Line"), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(9), Padding = new Thickness(6, 0, 6, 0), Cursor = Cursors.IBeam,
            ToolTip = "Click the empty space to type or paste a path (Ctrl+L)"
        };
        // Clicks on a folder name are taken by its button, so this only sees clicks on the empty space.
        address.MouseLeftButtonUp += (_, _) => { if (_address.Visibility != Visibility.Visible) Ui.Try(EditAddress); };
        _address.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { e.Handled = true; EndAddress(); }
            else if (e.Key == Key.Enter) { e.Handled = true; Ui.Try(GoToAddress); }
        };
        _address.LostKeyboardFocus += (_, _) => EndAddress();

        var search = Ui.Hinted(_query, "Search names and notes (Ctrl+F)");
        search.Width = 250;
        search.Margin = new Thickness(10, 0, 0, 0);
        _scope.Items.Add(new Choice<bool>(true, "All projects"));
        _scope.Items.Add(new Choice<bool>(false, "This project"));
        _scope.SelectedIndex = 0;

        var bar = new DockPanel { Margin = new Thickness(10, 12, 14, 6) };
        Ui.Dock(bar, arrows, Dock.Left);
        Ui.Dock(bar, _scope, Dock.Right);
        Ui.Dock(bar, search, Dock.Right);
        bar.Children.Add(address);
        return bar;
    }

    /// <param name="width">The room the screen needs; with less it scrolls. 0 means it adapts by itself.</param>
    private TabItem Tab(string title, UIElement view, double width = 0, double height = 0)
    {
        var tab = new TabItem { Header = title, Content = width > 0 ? Ui.Roomy(view, width, height) : view, Tag = view };
        _tabs.Items.Add(tab);
        return tab;
    }

    // ---- moving around ----

    private void Go(Location to, string? select = null, bool showFiles = true)
    {
        _history.Go(to);
        ShowPlace(select, showFiles);
    }

    private void GoBack()
    {
        var from = Here;
        if (_history.Back() is not null) ShowPlace(PathIfSameProject(from), true);
    }

    private void GoForward()
    {
        if (_history.Forward() is not null) ShowPlace(null, true);
    }

    private void GoUp()
    {
        if (Here is not { } at || _tracker.Browse.Parent(at) is not { } parent) return;
        Go(parent, _tracker.Browse.PathOf(at)); // keep the folder we came out of highlighted
    }

    /// <summary>The folder we are leaving, so that it can be highlighted when we step back out of it.</summary>
    private string? PathIfSameProject(Location? from) =>
        from is { FolderId: not null } f && f.ProjectId == Here?.ProjectId ? _tracker.Browse.PathOf(f) : null;

    private void ShowPlace(string? select, bool showFiles)
    {
        if (Here is not { } at) return;
        ClearSearch();
        EndAddress();
        _explorer.MoveTo(at, select);
        SelectInTree(at);
        ShowChrome();
        if (showFiles) Switch(_filesTab);
        ReloadTab();
    }

    private void Switch(TabItem tab)
    {
        var was = _loading;
        _loading = true;
        _tabs.SelectedItem = tab;
        _loading = was;
    }

    /// <summary>The address bar, the arrows and the warning banner.</summary>
    private void ShowChrome()
    {
        _back.IsEnabled = _history.CanBack;
        _forward.IsEnabled = _history.CanForward;
        _up.IsEnabled = Here?.FolderId is not null;
        _crumbs.Children.Clear();
        if (Here is not { } at) return;
        var first = true;
        foreach (var crumb in _tracker.Browse.Crumbs(at))
        {
            if (first)
            {
                var icon = Icons.Picture(FileKinds.Folder, 18, 16);
                icon.Margin = new Thickness(5, 0, 2, 0);
                _crumbs.Children.Add(icon);
            }
            else
            {
                var arrow = Ui.Muted("›", 15);
                arrow.Foreground = Ui.Colour("Faint");
                arrow.VerticalAlignment = VerticalAlignment.Center;
                _crumbs.Children.Add(arrow);
            }
            first = false;
            var to = crumb.Location;
            var button = new Button { Content = new TextBlock { Text = crumb.Name }, Style = Ui.Look("Crumb"), Cursor = Cursors.Hand };
            if (to == at) button.FontWeight = FontWeights.SemiBold;
            button.Click += (_, _) => Ui.Try(() => Go(to, to == at ? null : _tracker.Browse.PathOf(at)));
            _crumbs.Children.Add(button);
        }
        _crumbScroll.ScrollToRightEnd();
        ShowBanner(_tracker.Projects.Get(at.ProjectId));
    }

    private void EditAddress()
    {
        if (Here is not { } at) return;
        _address.Text = _tracker.Browse.PathOf(at);
        _address.Visibility = Visibility.Visible;
        _crumbScroll.Visibility = Visibility.Hidden;
        _address.Focus();
        _address.SelectAll();
    }

    private void EndAddress()
    {
        _address.Visibility = Visibility.Collapsed;
        _crumbScroll.Visibility = Visibility.Visible;
    }

    private void GoToAddress()
    {
        if (_tracker.Browse.Resolve(_address.Text, Here?.ProjectId) is not { } found)
        {
            Ui.Info("That path is not inside any of your projects.");
            return;
        }
        Go(found.Location, found.Select);
    }

    private void Shortcut(KeyEventArgs e)
    {
        if (Here is not { } at) return;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var keys = Keyboard.Modifiers;
        Action? action =
            (keys == ModifierKeys.Alt && key == Key.Left) || key == Key.BrowserBack ? GoBack
            : (keys == ModifierKeys.Alt && key == Key.Right) || key == Key.BrowserForward ? GoForward
            : keys == ModifierKeys.Alt && key == Key.Up ? GoUp
            : (keys == ModifierKeys.Control && key == Key.L) || (keys == ModifierKeys.Alt && key == Key.D) ? EditAddress
            : keys == ModifierKeys.Control && key == Key.F ? FocusSearch
            : keys == ModifierKeys.None && key == Key.F5 ? () => CheckNow(at.ProjectId)
            : keys == ModifierKeys.None && key == Key.Back && Keyboard.FocusedElement is not TextBoxBase ? GoBack
            : null;
        if (action is null) return;
        e.Handled = true;
        action();
    }

    // ---- search ----

    private void FocusSearch()
    {
        _query.Focus();
        _query.SelectAll();
    }

    private void RunSearch()
    {
        _typing.Stop();
        var text = _query.Text.Trim();
        if (text.Length < 2 || Here is not { } at)
        {
            ShowResults(false);
            return;
        }
        var everywhere = (_scope.SelectedItem as Choice<bool>)?.Value ?? true;
        _results.Find(text, everywhere ? null : at.ProjectId);
        ShowResults(true);
    }

    private void ShowResults(bool show)
    {
        _results.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        _tabs.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
    }

    private void ClearSearch()
    {
        _typing.Stop();
        var was = _loading;
        _loading = true;
        _query.Text = "";
        _loading = was;
        ShowResults(false);
    }

    private void CloseSearch()
    {
        ClearSearch();
        ReloadTab();
    }

    private void Reveal(SearchHit hit)
    {
        var project = new Location(hit.ProjectId, null);
        switch (hit.Type)
        {
            case TargetType.Folder:
                Go(new Location(hit.ProjectId, hit.Id));
                break;
            case TargetType.File:
                var found = _tracker.Browse.Resolve(hit.FullPath!, hit.ProjectId);
                Go(found?.Location ?? project, hit.FullPath);
                break;
            case TargetType.Project:
                OpenRecord(project, _overviewTab, null);
                break;
            case TargetType.Email:
                OpenRecord(project, _emailsTab, hit.Id);
                break;
            case TargetType.Task:
                OpenRecord(project, _tasksTab, hit.Id);
                break;
            case TargetType.Milestone:
                OpenRecord(project, _progressTab, hit.Id);
                break;
            default:
                OpenRecord(project, _overviewTab, hit.Id);
                break;
        }
    }

    private void OpenRecord(Location project, TabItem tab, long? id)
    {
        Go(project, null, false);
        Switch(tab);
        ReloadTab();
        if (id is { } record && tab.Tag is ISelects view) view.Select(record);
    }

    // ---- keeping the window up to date ----

    private void ReloadTab()
    {
        if (Selected is { } p && (_tabs.SelectedItem as TabItem)?.Tag is IProjectView view) view.Reload(p);
    }

    /// <summary>Reads everything again, staying where the user is.</summary>
    private void RefreshView()
    {
        var projects = _tracker.Projects.List();
        _history.Keep(at => projects.Any(p => p.Id == at.ProjectId));
        if (Here is null && projects.Count > 0) _history.Go(new Location(projects[0].Id, null));
        LoadTree(projects);
        _main.Visibility = Here is null ? Visibility.Collapsed : Visibility.Visible;
        _welcome.Visibility = Here is null ? Visibility.Visible : Visibility.Collapsed;
        if (Here is not { } here) return;
        _explorer.MoveTo(here, null);
        ShowChrome();
        if (_results.Visibility == Visibility.Visible) RunSearch();
        else ReloadTab();
    }

    private void LoadTree(List<Project> projects)
    {
        var was = _loading;
        _loading = true;
        _nodes.Clear();
        _tree.Items.Clear();
        foreach (var p in projects) _tree.Items.Add(ProjectNode(p));
        _loading = was;
        if (Here is { } at && _nodes.TryGetValue(at, out var node)) Highlight(node);
    }

    private TreeViewItem ProjectNode(Project p)
    {
        var at = new Location(p.Id, null);
        var folders = _tracker.Files.Folders(p.Id);
        // Where a missing and a present folder share a path, the sub-folders are shown under the present one.
        var owners = folders.GroupBy(f => f.CurrentPath, PathUtil.Comparer)
            .ToDictionary(g => g.Key, g => g.OrderBy(f => f.Status).ThenByDescending(f => f.Id).First().Id, PathUtil.Comparer);
        var inside = folders.ToLookup(f => PathUtil.Parent(f.CurrentPath), PathUtil.Comparer);

        var percent = _tracker.Milestones.Progress(p.Id).Percent;
        var waiting = _tracker.Matches.Pending(p.Id).Select(m => (m.IsFolder, m.MissingId)).Distinct().Count();
        var header = new DockPanel { Background = Brushes.Transparent };
        Ui.Dock(header, Pill($"{percent:0}%", "LineSoft", "Muted", $"Progress: {percent:0.#}%"), Dock.Right);
        if (waiting > 0) Ui.Dock(header, Pill(waiting.ToString(), "WarnSoft", "WarnInk", $"{waiting} match(es) to confirm"), Dock.Right);
        header.Children.Add(new TextBlock
        {
            Text = p.Name, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center, ToolTip = p.RootPath
        });
        return Node(at, header, inside[p.RootPath].ToList(), inside, owners);
    }

    private static Border Pill(string text, string background, string ink, string hint) => new()
    {
        Background = Ui.Colour(background), CornerRadius = new CornerRadius(9), Padding = new Thickness(7, 1, 7, 1),
        Margin = new Thickness(5, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, ToolTip = hint,
        Child = new TextBlock { Text = text, FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = Ui.Colour(ink) }
    };

    private TreeViewItem Node(Location at, FrameworkElement header, List<Folder> children, ILookup<string, Folder> inside,
        Dictionary<string, long> owners)
    {
        var node = new TreeViewItem { Header = header, Tag = at };
        _nodes[at] = node;
        // A click on the folder already shown brings back its file list.
        header.MouseLeftButtonUp += (_, _) => Ui.Try(() => Go(at, null, at.FolderId is not null));

        var filled = false;
        void Fill()
        {
            if (filled) return;
            filled = true;
            node.Items.Clear();
            foreach (var f in children.OrderBy(f => f.Status).ThenBy(f => f.Name, NaturalComparer.Instance))
            {
                var below = owners[f.CurrentPath] == f.Id ? inside[f.CurrentPath].ToList() : new List<Folder>();
                node.Items.Add(Node(new Location(at.ProjectId, f.Id), FolderHeader(f), below, inside, owners));
            }
        }

        if (children.Count == 0) return node;
        node.Items.Add(new TreeViewItem()); // filled when first opened, so large projects stay quick
        node.Expanded += (_, e) =>
        {
            if (e.OriginalSource != node) return;
            _open.Add(at);
            Fill();
        };
        node.Collapsed += (_, e) => { if (e.OriginalSource == node) _open.Remove(at); };
        if (_open.Contains(at)) node.IsExpanded = true;
        return node;
    }

    private static FrameworkElement FolderHeader(Folder f)
    {
        var missing = f.Status == ItemStatus.Missing;
        var header = new DockPanel { Background = Brushes.Transparent, Opacity = missing ? 0.45 : 1 };
        var icon = Icons.Picture(FileKinds.Folder, 16, 15);
        icon.Margin = new Thickness(0, 0, 8, 0);
        Ui.Dock(header, icon, Dock.Left);
        header.Children.Add(new TextBlock
        {
            Text = missing ? f.Name + "  (Missing)" : f.Name, TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center, ToolTip = f.RelativePath
        });
        return header;
    }

    /// <summary>Opens the tree down to a place and highlights it.</summary>
    private void SelectInTree(Location at)
    {
        var was = _loading;
        _loading = true;
        foreach (var crumb in _tracker.Browse.Crumbs(at).SkipLast(1))
        {
            _open.Add(crumb.Location);
            if (_nodes.TryGetValue(crumb.Location, out var parent)) parent.IsExpanded = true;
        }
        if (_nodes.TryGetValue(at, out var node)) Highlight(node);
        _loading = was;
    }

    private void Highlight(TreeViewItem node)
    {
        var was = _loading;
        _loading = true;
        node.IsSelected = true;
        node.BringIntoView();
        _loading = was;
    }

    private void ShowBanner(Project p)
    {
        var pending = _tracker.Matches.Pending(p.Id).Select(m => (m.IsFolder, m.MissingId)).Distinct().Count();
        var warning = PathUtil.LocationWarning(p.RootPath);
        if (_rootMissing.GetValueOrDefault(p.Id))
        {
            _bannerText.Text = "Folder not found: " + p.RootPath + "\nNothing was changed. Reconnect the drive, or locate the folder.";
            _bannerButton.Content = "Locate folder…";
            _bannerAction = () => Locate(p);
        }
        else if (pending > 0)
        {
            _bannerText.Text = $"{pending} item(s) are waiting for you to confirm a match.";
            _bannerButton.Content = "Review matches";
            _bannerAction = () => ReviewMatches(p.Id);
        }
        else if (warning is not null && Here?.FolderId is null)
        {
            _bannerText.Text = warning;
            _bannerButton.Content = "Check now";
            _bannerAction = () => CheckNow(p.Id);
        }
        else
        {
            _banner.Visibility = Visibility.Collapsed;
            return;
        }
        _banner.Visibility = Visibility.Visible;
    }

    private void ReviewMatches(long projectId) => new MatchDialog(_session, projectId).ShowDialog();

    private void CheckNow(long projectId)
    {
        _status.Text = "Checking files…";
        _watch.Request(projectId, TimeSpan.Zero);
    }

    private void Locate(Project p)
    {
        var dialog = new FormDialog("Locate project folder");
        var path = dialog.AddFolderPath("New location of the project folder");
        if (dialog.Run(() => _tracker.Projects.LocateRoot(p.Id, path.Text))) RefreshAll();
    }

    /// <summary>Called after anything the user does.</summary>
    private void RefreshAll()
    {
        var current = _tracker.Projects.List();
        RefreshView();
        // Restart watching where a project's folder changed, and stop for removed projects.
        foreach (var id in _watched.Keys.ToList())
            if (current.All(p => p.Id != id)) { _watch.Stop(id); _watched.Remove(id); }
        foreach (var p in current)
            if (!_watched.TryGetValue(p.Id, out var root) || root != p.RootPath)
            {
                _watched[p.Id] = p.RootPath;
                _rootMissing.Remove(p.Id);
                _watch.Start(p);
            }
    }

    private void OnScanned(long projectId, ScanResult result)
    {
        var wasMissing = _rootMissing.GetValueOrDefault(projectId);
        _rootMissing[projectId] = result.RootMissing;
        _status.Text = "Files last checked at " + DateTime.Now.ToString("HH:mm:ss");
        if (result.Changed || wasMissing != result.RootMissing) RefreshView();
    }

    private void ShowHistory(TargetType type, long id, string name)
    {
        Switch(_timelineTab);
        ReloadTab();
        _timeline.ShowItem(type, id, name);
    }

    // ---- projects ----

    private static TemplatePlan ReadTemplate(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("Choose the template folder first.");
        return TemplatePlan.Read(path.Trim());
    }

    /// <summary>The usual choice of template folders, used for every new project.</summary>
    private void TemplateSettings()
    {
        var ask = new FormDialog("Template folders", 560);
        var path = ask.AddFolderPath("Project template folder", _tracker.LastTemplate);
        TemplatePlan? plan = null;
        if (!ask.Run(() => plan = ReadTemplate(path.Text), "Next")) return;
        var picker = new TemplateFoldersDialog(plan!, _tracker.SkippedFolders(path.Text), this, false);
        if (picker.ShowDialog() != true) return;
        _tracker.SaveSkippedFolders(path.Text, picker.Skipped);
        _tracker.LastTemplate = path.Text;
    }

    private void NewProject()
    {
        var dialog = new FormDialog("New project", 560);
        var name = dialog.AddText("Name");
        var path = dialog.AddFolderPath("Local folder for this project");
        dialog.AddHint("The folder is created if it does not exist.");
        var template = dialog.AddFolderPath("Project template folder (optional)", _tracker.LastTemplate);
        dialog.AddHint("Its folders and starter files are copied into the new project. " +
                       "Leave empty to get only Inputs, Outputs, Q&A, Emails and Notes.");
        (string Template, List<string> Skip)? chosen = null; // folder choice made for this project
        TextBlock? summary = null;
        dialog.AddButton("Choose folders…", () =>
        {
            var plan = ReadTemplate(template.Text);
            var current = chosen is { } c && c.Template == template.Text ? c.Skip : _tracker.SkippedFolders(template.Text);
            var picker = new TemplateFoldersDialog(plan, current, dialog, true);
            if (picker.ShowDialog() != true) return;
            chosen = (template.Text, picker.Skipped);
            if (picker.Remember) _tracker.SaveSkippedFolders(template.Text, picker.Skipped);
            summary!.Text = $"{new FolderSelection(plan, picker.Skipped).CountOn} of {plan.Folders.Count} folders will be created.";
        });
        summary = dialog.AddHint("Folders you switched off under \"Template folders\" are left out.");
        var description = dialog.AddText("Description (optional)", "", true);
        var type = dialog.AddChoice("Project type", ProjectService.ProjectTypes.Select(t => new Choice<string>(t, t)), "Engineering");
        var notes = dialog.AddText("General notes (optional)", "", true);
        Project? created = null;
        if (!dialog.Run(() =>
            {
                var skip = string.IsNullOrWhiteSpace(template.Text) ? null
                    : chosen is { } c && c.Template == template.Text ? c.Skip : _tracker.SkippedFolders(template.Text);
                created = _tracker.Projects.Create(name.Text, path.Text, description.Text,
                    FormDialog.Value<string>(type), notes.Text, template.Text, skip);
            }, "Create"))
            return;
        _tracker.LastTemplate = template.Text;
        _history.Go(new Location(created!.Id, null));
        RefreshView();
        Switch(_filesTab);
        ReloadTab();
        _watched[created.Id] = created.RootPath;
        _watch.Start(created);
    }
}
