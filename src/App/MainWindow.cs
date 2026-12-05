using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;

namespace ProjectFileTracker.Desktop;

/// <summary>The window: details and notes on the left; the mind map and the other screens on the right.</summary>
public sealed class MainWindow : Window
{
    private readonly Tracker _tracker;
    private readonly WatchService _watch;
    private readonly Session _session;

    // Left panel
    private readonly DetailsPanel _details;
    private readonly TextBlock _status;

    // Top bar
    private readonly ComboBox _projects = new() { Height = 36 };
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
    private readonly MapView _map;
    private readonly SearchView _results;
    private readonly TimelineView _timeline;
    private readonly TabItem _mapTab;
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
        _session = new Session(tracker, RefreshAll, ShowHistory, CheckNow, ReviewMatches);
        Ui.Dress(this);
        Title = Ui.AppName;
        Width = Math.Min(1380, SystemParameters.WorkArea.Width);
        Height = Math.Min(860, SystemParameters.WorkArea.Height);
        MinWidth = 960;
        MinHeight = 580;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        _status = Ui.Muted("", 11);
        _status.Foreground = Ui.Colour("Faint");
        _details = new DetailsPanel(_session);
        _map = new MapView(_session);
        _results = new SearchView(_session, Reveal) { Visibility = Visibility.Collapsed };
        _timeline = new TimelineView(_session);
        _mapTab = Tab("Map", _map);
        _overviewTab = Tab("Overview", new OverviewView(_session), 640, 600);
        _emailsTab = Tab("Emails", new EmailsView(_session), 640, 580);
        _tasksTab = Tab("Tasks", new TasksView(_session), 640, 530);
        _progressTab = Tab("Progress", new ProgressView(_session), 640, 500);
        _timelineTab = Tab("Timeline", _timeline, 640, 440);
        // Chosen here: left to itself the tab strip picks it while the window is being laid out.
        _tabs.SelectedItem = _mapTab;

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
        _welcome.Children.Add(Ui.Muted("Create your first project to see it as a map, with notes on every folder and file.", 13));
        var start = Ui.Button("+  New project", NewProject, "Primary");
        start.HorizontalAlignment = HorizontalAlignment.Center;
        start.Margin = new Thickness(0, 16, 0, 0);
        _welcome.Children.Add(start);

        var content = new Grid();
        content.Children.Add(_main);
        content.Children.Add(_welcome);

        var layout = new Grid();
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(320), MinWidth = 280, MaxWidth = 560 });
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var left = LeftPanel();
        var splitter = new GridSplitter { Width = 4, HorizontalAlignment = HorizontalAlignment.Stretch, Background = Brushes.Transparent };
        Grid.SetColumn(splitter, 1);
        Grid.SetColumn(content, 2);
        layout.Children.Add(left);
        layout.Children.Add(splitter);
        layout.Children.Add(content);
        Content = layout;

        _map.SelectionChanged += () => Ui.Try(ShowSelection);
        _map.NoteRequested += () => Ui.Try(_details.WriteNote);
        _projects.SelectionChanged += (_, _) =>
        {
            if (_loading || _projects.SelectedItem is not Choice<long> c) return;
            Ui.Try(() =>
            {
                _map.Select(new MapKey(c.Value, TargetType.Project, c.Value), true);
                if (_results.Visibility == Visibility.Visible) RunSearch();
                else ReloadTab();
            });
        };
        _tabs.SelectionChanged += (_, e) =>
        {
            if (_loading || e.Source != _tabs) return;
            Ui.Try(() =>
            {
                if (_tabs.SelectedItem == _mapTab) { _map.Load(); ShowSelection(); }
                else ReloadTab();
            });
        };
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

    private Project? Current => _map.ProjectId is { } id ? _tracker.Projects.Get(id) : null;

    // ---- building the window ----

    private UIElement LeftPanel()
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
        var brand = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 14) };
        brand.Children.Add(logo);
        brand.Children.Add(new TextBlock { Text = Ui.AppName, FontWeight = FontWeights.Bold, FontSize = 14, VerticalAlignment = VerticalAlignment.Center });

        var add = Ui.Button("+  New project", NewProject, "Primary");
        add.Margin = new Thickness(0, 0, 0, 16);
        add.MinHeight = 36;

        var template = Ui.Button("Template folders…", TemplateSettings, "Quiet");
        template.Margin = new Thickness(-9, 0, 8, 0);
        _status.VerticalAlignment = VerticalAlignment.Center;
        _status.TextWrapping = TextWrapping.NoWrap;
        _status.TextTrimming = TextTrimming.CharacterEllipsis;
        var bottom = new DockPanel();
        Ui.Dock(bottom, template, Dock.Left);
        bottom.Children.Add(_status);
        var foot = new Border
        {
            Child = bottom, BorderBrush = Ui.Colour("Line"), BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(0, 8, 0, 0), Margin = new Thickness(0, 8, 0, 0)
        };

        var panel = new DockPanel { Margin = new Thickness(16, 14, 12, 10) };
        Ui.Dock(panel, brand, Dock.Top);
        Ui.Dock(panel, add, Dock.Top);
        Ui.Dock(panel, foot, Dock.Bottom);
        panel.Children.Add(_details);
        return new Border { Child = panel, Background = Ui.Colour("Surface"), BorderBrush = Ui.Colour("Line"), BorderThickness = new Thickness(0, 0, 1, 0) };
    }

    private UIElement TopBar()
    {
        var search = Ui.Hinted(_query, "Search names and notes (Ctrl+F)");
        search.Width = 250;
        search.Margin = new Thickness(10, 0, 0, 0);
        _scope.Items.Add(new Choice<bool>(true, "All projects"));
        _scope.Items.Add(new Choice<bool>(false, "This project"));
        _scope.SelectedIndex = 0;
        _projects.ToolTip = "The project shown in the other tabs";

        var bar = new DockPanel { Margin = new Thickness(14, 12, 14, 4) };
        Ui.Dock(bar, _scope, Dock.Right);
        Ui.Dock(bar, search, Dock.Right);
        // Up to 260 wide, narrower when the window is small.
        var box = new Grid();
        box.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1000, GridUnitType.Star), MaxWidth = 260 });
        box.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        box.Children.Add(_projects);
        bar.Children.Add(box);
        return bar;
    }

    /// <param name="width">The room the screen needs; with less it scrolls. 0 means it adapts by itself.</param>
    private TabItem Tab(string title, UIElement view, double width = 0, double height = 0)
    {
        var tab = new TabItem { Header = title, Content = width > 0 ? Ui.Roomy(view, width, height) : view, Tag = view };
        _tabs.Items.Add(tab);
        return tab;
    }

    private void Switch(TabItem tab)
    {
        var was = _loading;
        _loading = true;
        _tabs.SelectedItem = tab;
        _loading = was;
    }

    /// <summary>The left panel, the project box and the warning banner follow what is selected on the map.</summary>
    private void ShowSelection()
    {
        var choices = _tracker.Projects.List().Select(p => new Choice<long>(p.Id, p.Name)).ToList();
        var was = _loading;
        _loading = true;
        if (!_projects.Items.Cast<Choice<long>>().SequenceEqual(choices))
        {
            _projects.Items.Clear();
            foreach (var c in choices) _projects.Items.Add(c);
        }
        _projects.SelectedItem = _projects.Items.Cast<Choice<long>>().FirstOrDefault(c => c.Value == _map.ProjectId);
        _loading = was;

        var item = _map.Details();
        _details.Visibility = item is null ? Visibility.Collapsed : Visibility.Visible;
        if (item is not null) _details.Display(item);
        if (Current is { } current) ShowBanner(current);
        else _banner.Visibility = Visibility.Collapsed;
    }

    private void Shortcut(KeyEventArgs e)
    {
        if (_map.ProjectId is not { } current) return;
        var keys = Keyboard.Modifiers;
        if (keys == ModifierKeys.Control && e.Key == Key.F) FocusSearch();
        else if (keys == ModifierKeys.None && e.Key == Key.F5) CheckNow(current);
        else return;
        e.Handled = true;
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
        if (text.Length < 2 || _map.ProjectId is not { } current)
        {
            ShowResults(false);
            return;
        }
        var everywhere = (_scope.SelectedItem as Choice<bool>)?.Value ?? true;
        _results.Find(text, everywhere ? null : current);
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
        var project = new MapKey(hit.ProjectId, TargetType.Project, hit.ProjectId);
        ClearSearch();
        switch (hit.Type)
        {
            case TargetType.Folder or TargetType.File:
                Switch(_mapTab);
                _map.Select(new MapKey(hit.ProjectId, hit.Type, hit.Id));
                break;
            case TargetType.Project:
                Switch(_mapTab);
                _map.Select(project, true);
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

    private void OpenRecord(MapKey project, TabItem tab, long id)
    {
        Switch(tab);
        _map.Select(project);
        ReloadTab();
        if (tab.Tag is ISelects view) view.Select(id);
    }

    // ---- keeping the window up to date ----

    private void ReloadTab()
    {
        if (Current is { } p && (_tabs.SelectedItem as TabItem)?.Tag is IProjectView view) view.Reload(p);
    }

    /// <summary>Reads everything again, staying where the user is.</summary>
    private void RefreshView()
    {
        _map.Load();
        var any = _map.ProjectId is not null;
        _main.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
        _welcome.Visibility = any ? Visibility.Collapsed : Visibility.Visible;
        ShowSelection();
        if (!any) return;
        if (_results.Visibility == Visibility.Visible) RunSearch();
        else ReloadTab();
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
            _bannerText.Text = $"{p.Name}: {pending} item(s) are waiting for you to confirm a match.";
            _bannerButton.Content = "Review matches";
            _bannerAction = () => ReviewMatches(p.Id);
        }
        else if (warning is not null && _map.Selected?.IsProject == true)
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
        ClearSearch();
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
        Switch(_mapTab);
        _map.Select(new MapKey(created!.Id, TargetType.Project, created.Id), true);
        RefreshView();
        _watched[created.Id] = created.RootPath;
        _watch.Start(created);
    }
}
