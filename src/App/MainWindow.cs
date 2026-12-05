using System.Windows.Threading;

namespace ProjectFileTracker.Desktop;

public sealed class MainWindow : Window
{
    private readonly Tracker _tracker;
    private readonly WatchService _watch;
    private readonly Session _session;
    private readonly ListBox _projects = new();
    private readonly TextBlock _name = Ui.Text("", true, 20);
    private readonly TextBlock _status = new() { Foreground = Brushes.Gray, Margin = new Thickness(8, 2, 8, 4) };
    private readonly Border _banner = new() { Background = Brushes.LightGoldenrodYellow, Padding = new Thickness(8, 6, 8, 0), Visibility = Visibility.Collapsed };
    private readonly TextBlock _bannerText = new() { Margin = new Thickness(0, 4, 10, 6), TextWrapping = TextWrapping.Wrap };
    private readonly Button _bannerButton;
    private readonly TabControl _tabs = new();
    private readonly DockPanel _right = new();
    private readonly TextBlock _empty = new() { Text = "Create a project with \"New project\".", Margin = new Thickness(20) };
    private readonly Dictionary<long, bool> _rootMissing = new();
    private readonly Dictionary<long, string> _watched = new(); // project id -> folder being watched
    private readonly TimelineView _timeline;
    private readonly TabItem _timelineTab;
    private Action _bannerAction = () => { };
    private bool _loading;

    public MainWindow(Tracker tracker, WatchService watch, string? startupProblem)
    {
        _tracker = tracker;
        _watch = watch;
        _session = new Session(tracker, RefreshAll, ShowHistory);
        Title = Ui.AppName;
        Width = 1280;
        Height = 780;
        MinWidth = 900;
        MinHeight = 560;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        var left = new DockPanel { Margin = new Thickness(8) };
        var add = Ui.Button("New project…", NewProject);
        add.Margin = new Thickness(0, 0, 0, 8);
        Ui.Dock(left, add, Dock.Top);
        var folders = Ui.Button("Template folders…", TemplateSettings);
        folders.Margin = new Thickness(0, 8, 0, 0);
        Ui.Dock(left, folders, Dock.Bottom);
        left.Children.Add(_projects);

        _timeline = new TimelineView(_session);
        Tab("Overview", new OverviewView(_session));
        Tab("Files", new FilesView(_session));
        Tab("Emails", new EmailsView(_session));
        Tab("Tasks", new TasksView(_session));
        Tab("Progress", new ProgressView(_session));
        _timelineTab = Tab("Timeline", _timeline);

        _bannerButton = Ui.Button("", () => _bannerAction());
        var bannerRow = new DockPanel();
        Ui.Dock(bannerRow, _bannerButton, Dock.Right);
        bannerRow.Children.Add(_bannerText);
        _banner.Child = bannerRow;

        _name.Margin = new Thickness(8, 8, 8, 4);
        Ui.Dock(_right, _name, Dock.Top);
        Ui.Dock(_right, _banner, Dock.Top);
        Ui.Dock(_right, _status, Dock.Bottom);
        _right.Children.Add(_tabs);

        var main = new Grid();
        main.Children.Add(_right);
        main.Children.Add(_empty);
        Content = Ui.Split(left, main, 1, 4.5);

        _projects.SelectionChanged += (_, _) => { if (!_loading) Ui.Try(ShowProject); };
        _tabs.SelectionChanged += (_, e) => { if (!_loading && e.Source == _tabs) Ui.Try(ReloadTab); };
        _watch.Scanned += (id, result) => Dispatcher.BeginInvoke(() => Ui.Try(() => OnScanned(id, result)));
        _watch.Failed += (_, error) => Dispatcher.BeginInvoke(() => _status.Text = "Could not check files: " + error.Message + " Trying again.");

        Loaded += (_, _) => Ui.Try(() =>
        {
            LoadProjects(null);
            // Check every project once at launch, in the background.
            foreach (var p in _tracker.Projects.List())
            {
                _watched[p.Id] = p.RootPath;
                _watch.Start(p);
            }
            if (startupProblem is not null) Ui.Info(startupProblem);
        });
    }

    private Project? Selected => (_projects.SelectedItem as Choice<Project>)?.Value;

    private TabItem Tab(string title, UIElement view)
    {
        var tab = new TabItem { Header = title, Content = view };
        _tabs.Items.Add(tab);
        return tab;
    }

    private void LoadProjects(long? select)
    {
        _loading = true;
        var keep = select ?? Selected?.Id;
        _projects.Items.Clear();
        foreach (var p in _tracker.Projects.List())
        {
            var waiting = _tracker.Matches.Pending(p.Id).Select(m => (m.IsFolder, m.MissingId)).Distinct().Count();
            _projects.Items.Add(new Choice<Project>(p, waiting == 0 ? p.Name : $"{p.Name}   ({waiting} to confirm)"));
        }
        var items = _projects.Items.Cast<Choice<Project>>().ToList();
        _projects.SelectedItem = items.FirstOrDefault(c => c.Value.Id == keep) ?? items.FirstOrDefault();
        _loading = false;
        ShowProject();
    }

    private void ShowProject()
    {
        var p = Selected;
        _right.Visibility = p is null ? Visibility.Collapsed : Visibility.Visible;
        _empty.Visibility = p is null ? Visibility.Visible : Visibility.Collapsed;
        if (p is null) return;
        _name.Text = $"{p.Name}   —   {_tracker.Milestones.Progress(p.Id).Percent:0.#}%";
        ShowBanner(p);
        ReloadTab();
    }

    private void ReloadTab()
    {
        if (Selected is { } p && (_tabs.SelectedItem as TabItem)?.Content is IProjectView view) view.Reload(p);
    }

    private void ShowBanner(Project p)
    {
        var pending = _tracker.Matches.Pending(p.Id).Select(m => (m.IsFolder, m.MissingId)).Distinct().Count();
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
            _bannerAction = () => new MatchDialog(_session, p.Id).ShowDialog();
        }
        else
        {
            _banner.Visibility = Visibility.Collapsed;
            return;
        }
        _banner.Visibility = Visibility.Visible;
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
        LoadProjects(null);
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
        if (result.Changed || wasMissing != result.RootMissing) LoadProjects(null);
    }

    private void ShowHistory(TargetType type, long id, string name)
    {
        _tabs.SelectedItem = _timelineTab;
        ReloadTab();
        _timeline.ShowItem(type, id, name);
    }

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
        LoadProjects(created!.Id);
        _watched[created.Id] = created.RootPath;
        _watch.Start(created);
    }
}
