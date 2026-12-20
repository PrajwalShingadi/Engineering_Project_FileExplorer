using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;

namespace ProjectFileTracker.Desktop;

/// <summary>The window: the mind map and the other screens on the left; details and notes on the right.</summary>
public sealed class MainWindow : Window
{
    private readonly Tracker _tracker;
    private readonly WatchService _watch;
    private readonly Session _session;

    // Toolbar and side panel
    private readonly ToolStrip _tools;
    private readonly ColumnDefinition _sideColumn = new() { Width = new GridLength(320), MinWidth = 280, MaxWidth = 560 };
    private readonly UIElement _side;
    private readonly ColumnDefinition _placesColumn = new() { Width = new GridLength(250), MinWidth = 200, MaxWidth = 520 };
    private readonly PlacesPanel _places;
    private readonly GridSplitter _placesSplitter = new() { Width = 4, HorizontalAlignment = HorizontalAlignment.Stretch, Background = Brushes.Transparent };
    private GridLength _placesWidth = new(250);
    private readonly UIElement _placesHost;
    private bool _detailsWanted = true, _placesWanted = true; // what the user asked for; both are shown only on the map
    private readonly GridSplitter _splitter = new() { Width = 4, HorizontalAlignment = HorizontalAlignment.Stretch, Background = Brushes.Transparent };
    private GridLength _sideWidth = new(320);
    private readonly DetailsPanel _details;
    private readonly TextBlock _status;

    // Top bar
    private readonly ComboBox _projects = new() { Height = 36 };
    private readonly TextBox _query = new() { Height = 36 };
    private readonly ComboBox _scope = new() { Width = 128, Height = 36, Margin = new Thickness(6, 0, 0, 0) };
    private readonly DispatcherTimer _typing = new() { Interval = TimeSpan.FromMilliseconds(300) };
    private readonly Border _timer = new() { Visibility = Visibility.Collapsed };
    private readonly TextBlock _timerTask = new() { MaxWidth = 190, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _timerClock = new() { FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 8, 0) };
    private TimeEntry? _running;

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
    private readonly TabItem _timesheetTab;
    private readonly TabItem _timelineTab;

    // Sidebar: the screens, each with a count
    private readonly StackPanel _navList = new();
    private readonly List<(TabItem Tab, RadioButton Item, Border Pill, TextBlock Count)> _nav = new();

    private const long AllProjects = 0; // record ids start at 1
    private const double WideEnough = 1240; // narrower than this, Places gives its room to the map
    private readonly Dictionary<long, bool> _rootMissing = new();
    private readonly Dictionary<long, string> _watched = new(); // project id -> folder being watched
    private Action _bannerAction = () => { };
    private bool _loading;

    public MainWindow(Tracker tracker, WatchService watch, string? startupProblem)
    {
        _tracker = tracker;
        _watch = watch;
        _session = new Session(tracker, RefreshAll, ShowHistory, CheckNow, ReviewMatches, (p, type, id) => Ui.Try(() => Go(p, type, id)))
        {
            OpenTimesheet = () => Ui.Try(() => { ClearSearch(); _tabs.SelectedItem = _timesheetTab; })
        };
        TimeActions.Tick += () => { if (_running is not null) _timerClock.Text = TimeActions.Elapsed(_running); };
        Ui.Dress(this);
        Title = $"{Ui.AppName} {Ui.Version}";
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
        _mapTab = Tab("\uE8B7", "Map", _map);
        _overviewTab = Tab("\uE80F", "Overview", new OverviewView(_session), 700, 750);
        _emailsTab = Tab("\uE715", "Emails", new EmailsView(_session), 640, 580);
        _tasksTab = Tab("\uE73A", "Tasks", new TasksView(_session), 760, 560);
        _progressTab = Tab("\uE9D2", "Progress", new ProgressView(_session), 640, 500);
        _timesheetTab = Tab("\uE823", "Timesheet", new TimesheetView(_session), 760, 640);
        _timelineTab = Tab("\uE81C", "Timeline", _timeline, 640, 440);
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
            Child = bannerRow, Background = Ui.Colour("WarnSoft"), CornerRadius = new CornerRadius(6),
            Padding = new Thickness(14, 9, 10, 9), Margin = new Thickness(14, 12, 14, 0), Visibility = Visibility.Collapsed
        };

        Ui.Dock(_main, _banner, Dock.Top);
        _body.Children.Add(_tabs);
        _body.Children.Add(_results);
        _main.Children.Add(_body);

        var hello = Ui.Text("Welcome", false, 38);
        hello.FontFamily = Ui.Font("DisplayFont");
        hello.FontWeight = FontWeights.Bold;
        hello.HorizontalAlignment = HorizontalAlignment.Center;
        _welcome.Children.Add(hello);
        _welcome.Children.Add(Ui.Muted("Create your first project, or open a project folder you already have, to see it as a map with notes on every folder and file.", 13));
        var start = Ui.Button("+  New project", NewProject, "Primary");
        var existing = Ui.Button("Open existing project folder…", AddExistingProject);
        existing.Margin = new Thickness(10, 0, 0, 0);
        var starts = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 16, 0, 0) };
        starts.Children.Add(start);
        starts.Children.Add(existing);
        _welcome.Children.Add(starts);

        var content = new Grid();
        content.Children.Add(_main);
        content.Children.Add(_welcome);

        // The map takes the room on the left; the details sit on the right, as the details pane does in File Explorer.
        // Places (Desktop, Downloads, the drives) sit on the far left, so a downloaded file can be dragged onto the map.
        var layout = new Grid();
        layout.ColumnDefinitions.Add(_placesColumn);
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        layout.ColumnDefinitions.Add(_sideColumn);
        _side = SidePanel();
        _places = new PlacesPanel(() => _map.TargetFolder, paths => _map.CopyInto(paths));
        var placesCard = new Border
        {
            Child = _places, Background = Ui.Colour("Surface"), BorderBrush = Ui.Colour("Line"), BorderThickness = new Thickness(0, 0, 1, 0)
        };
        _placesHost = placesCard;
        Grid.SetColumn(placesCard, 0);
        Grid.SetColumn(_placesSplitter, 1);
        Grid.SetColumn(content, 2);
        Grid.SetColumn(_splitter, 3);
        Grid.SetColumn(_side, 4);
        layout.Children.Add(placesCard);
        layout.Children.Add(_placesSplitter);
        layout.Children.Add(_side);
        layout.Children.Add(_splitter);
        layout.Children.Add(content);
        _tools = new ToolStrip(OpenNewMenu, () => _map.CutSelected(), () => _map.CopySelected(), () => _map.PasteHere(),
            () => _map.RenameSelected(), () => _map.DeleteSelected(), ShowDetails, ShowPlaces, TimerPill());
        var work = new DockPanel();
        Ui.Dock(work, _tools, Dock.Top);
        work.Children.Add(layout);
        // The sidebar runs the whole height on the left, as in File Explorer: where you are, and where you can go.
        var all = new DockPanel();
        Ui.Dock(all, Sidebar(), Dock.Left);
        all.Children.Add(work);
        Content = all;

        _map.SelectionChanged += () => Ui.Try(ShowSelection);
        _map.NoteRequested += () => Ui.Try(() => { ShowDetails(true); _details.WriteNote(); });
        _map.ToolsChanged += () => Ui.Try(UpdateTools);
        _map.Said += text => _status.Text = text;
        Activated += (_, _) => Ui.Try(UpdateTools); // something may have been copied in another program
        Closing += (_, e) =>
        {
            if (!_map.Busy) return;
            e.Cancel = true;
            Ui.Info("A file operation is still running. Wait for it to finish, or press Cancel in the Windows progress window.");
        };
        _projects.SelectionChanged += (_, _) =>
        {
            if (_loading || _projects.SelectedItem is not Choice<long> c) return;
            Ui.Try(() =>
            {
                _map.ShowAll = c.Value == AllProjects;
                if (_map.ShowAll)
                {
                    _map.Load();
                    ShowSelection();
                }
                else _map.Select(new MapKey(c.Value, TargetType.Project, c.Value), true);
                if (_results.Visibility == Visibility.Visible) RunSearch();
                else ReloadTab();
                CountNav();
            });
        };
        _tabs.SelectionChanged += (_, e) =>
        {
            if (e.Source != _tabs) return;
            MarkNav();
            if (_loading) return;
            Ui.Try(() =>
            {
                if (_tabs.SelectedItem == _mapTab) { _map.Load(); ShowSelection(); }
                else { ReloadTab(); UpdateTools(); }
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
        SizeChanged += (_, e) => { if (e.WidthChanged && (e.PreviousSize.Width >= WideEnough) != (e.NewSize.Width >= WideEnough)) Ui.Try(ApplyPanels); };
        _watch.Scanned += (id, result) => Dispatcher.BeginInvoke(new Action(() => Ui.Try(() => OnScanned(id, result))));
        _watch.Failed += (_, error) => Dispatcher.BeginInvoke(new Action(() => _status.Text = "Could not check files: " + error.Message + " Trying again."));

        // Most colours follow by themselves; what is drawn by hand, or mixed from two colours, is drawn again.
        Themes.Changed += () => Ui.Try(() => { _map.InvalidateVisual(); RefreshView(); });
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

    private UIElement SidePanel()
    {
        var template = Ui.Button("Template folders…", TemplateSettings, "Quiet");
        template.Margin = new Thickness(-9, 0, 0, 0);
        var projects = Ui.Button("Projects folder…", ProjectsFolderSettings, "Quiet");
        projects.Margin = new Thickness(0, 0, 8, 0);
        _status.VerticalAlignment = VerticalAlignment.Center;
        _status.TextWrapping = TextWrapping.NoWrap;
        _status.TextTrimming = TextTrimming.CharacterEllipsis;
        // The status line has a row of its own, so that it is never squeezed by the buttons.
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        buttons.Children.Add(template);
        buttons.Children.Add(projects);
        _status.Margin = new Thickness(0, 0, 0, 4);
        var bottom = new DockPanel();
        Ui.Dock(bottom, _status, Dock.Top);
        bottom.Children.Add(buttons);
        var foot = new Border
        {
            Child = bottom, BorderBrush = Ui.Colour("Line"), BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(0, 8, 0, 0), Margin = new Thickness(0, 8, 0, 0)
        };

        var panel = new DockPanel { Margin = new Thickness(16, 14, 12, 10) };
        Ui.Dock(panel, foot, Dock.Bottom);
        panel.Children.Add(_details);
        return new Border { Child = panel, Background = Ui.Colour("Surface"), BorderBrush = Ui.Colour("Line"), BorderThickness = new Thickness(1, 0, 0, 0) };
    }

    // ---- the toolbar ----

    /// <summary>The file tools act on what is selected on the map, so they rest while something else is on screen.</summary>
    private void UpdateTools()
    {
        var onMap = OnMap();
        _tools.Show(onMap ? _map.Tools() : ToolState.None);
        ApplyPanels();
    }

    private bool OnMap() => _main.Visibility == Visibility.Visible && _results.Visibility != Visibility.Visible && _tabs.SelectedItem == _mapTab;

    private void OpenNewMenu()
    {
        var menu = Ui.Menu();
        var here = _main.Visibility == Visibility.Visible && _results.Visibility != Visibility.Visible && _tabs.SelectedItem == _mapTab
                   && _map.Tools().New;
        Ui.Entry(menu, "Folder", () => _map.NewItem(null), "Ctrl+Shift+N", here);
        Ui.Entry(menu, "Word document", () => _map.NewItem(NewFileKind.Word), "", here);
        Ui.Entry(menu, "Excel workbook", () => _map.NewItem(NewFileKind.Excel), "", here);
        Ui.Entry(menu, "Text document", () => _map.NewItem(NewFileKind.Text), "", here);
        Ui.Line(menu);
        Ui.Entry(menu, "Project…", NewProject);
        Ui.Entry(menu, "Existing project folder…", AddExistingProject);
        Ui.Line(menu);
        Ui.Entry(menu, "Template folders…", TemplateSettings);
        Ui.Entry(menu, "Projects folder…", ProjectsFolderSettings);
        menu.PlacementTarget = _tools.New;
        menu.Placement = PlacementMode.Bottom;
        _tools.New.ContextMenu = menu;
        menu.IsOpen = true;
    }

    private void ShowDetails(bool show)
    {
        _detailsWanted = show;
        ApplyPanels();
    }

    private void ShowPlaces(bool show)
    {
        _placesWanted = show;
        ApplyPanels();
    }

    /// <summary>The details on the right and the places on the left belong to the map, so the other tabs get the whole width.</summary>
    private void ApplyPanels()
    {
        var onMap = OnMap();
        _tools.Details.IsChecked = _detailsWanted;
        _tools.Places.IsChecked = _placesWanted;
        _tools.Details.IsEnabled = onMap;

        var details = onMap && _detailsWanted;
        if (details != (_side.Visibility == Visibility.Visible))
        {
            if (!details) _sideWidth = _sideColumn.Width;
            _sideColumn.MinWidth = details ? 280 : 0;
            _sideColumn.Width = details ? _sideWidth : new GridLength(0);
            _side.Visibility = _splitter.Visibility = details ? Visibility.Visible : Visibility.Collapsed;
        }

        // Places is a help for dragging files in; in a narrow window the map needs the room more.
        var wide = ActualWidth == 0 || ActualWidth >= WideEnough;
        _tools.Places.IsEnabled = onMap && wide;
        var places = onMap && _placesWanted && wide;
        if (places != (_placesHost.Visibility == Visibility.Visible))
        {
            if (!places) _placesWidth = _placesColumn.Width;
            _placesColumn.MinWidth = places ? 200 : 0;
            _placesColumn.Width = places ? _placesWidth : new GridLength(0);
            _placesHost.Visibility = _placesSplitter.Visibility = places ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    /// <summary>
    /// The sidebar: the app, search, the project, then the screens with a count each, such as open tasks. Light or dark
    /// sits at the foot.
    /// </summary>
    private UIElement Sidebar()
    {
        // The app's mark: a blue plate with a folder on it, like the tag on a piece of plant.
        var mark = new Grid { Width = 30, Height = 30, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
        mark.Children.Add(new Border { Background = Ui.Colour("AccentFill"), CornerRadius = new CornerRadius(6) });
        mark.Children.Add(new TextBlock
        {
            Text = "\uE8B7", FontFamily = Ui.Font("IconFont"), FontSize = 14, Foreground = Ui.Colour("OnAccent"),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
        });
        var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        names.Children.Add(new TextBlock
        {
            Text = Ui.AppName, FontFamily = Ui.Font("DisplayFont"), FontWeight = FontWeights.Bold, FontSize = 16, TextTrimming = TextTrimming.CharacterEllipsis
        });
        names.Children.Add(new TextBlock { Text = "Version " + Ui.Version, FontFamily = Ui.Font("MonoFont"), FontSize = 10.5, Foreground = Ui.Colour("RailMuted") });
        var brand = new DockPanel { Margin = new Thickness(2, 0, 0, 18) };
        Ui.Dock(brand, mark, Dock.Left);
        brand.Children.Add(names);

        _query.Height = 34;
        _query.Padding = new Thickness(_query.Padding.Left, _query.Padding.Top, 52, _query.Padding.Bottom);
        var search = Ui.Hinted(_query, "Search");
        ((TextBlock)search.Children[1]).Foreground = Ui.Colour("RailMuted");
        search.Children.Add(new Border
        {
            Child = new TextBlock { Text = "Ctrl F", FontFamily = Ui.Font("MonoFont"), FontSize = 10, Foreground = Ui.Colour("RailMuted") },
            BorderBrush = Ui.Colour("RailLine"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4), Padding = new Thickness(5, 1, 5, 1),
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0),
            IsHitTestVisible = false
        });
        search.ToolTip = "Search the names and notes of folders, files, mails and tasks (Ctrl+F)";
        _scope.Items.Add(new Choice<bool>(true, "In all projects"));
        _scope.Items.Add(new Choice<bool>(false, "In this project"));
        _scope.SelectedIndex = 0;
        _scope.Width = double.NaN;
        _scope.Height = 32;
        _scope.Margin = new Thickness(0, 6, 0, 0);
        _scope.Visibility = Visibility.Collapsed; // only while searching

        _projects.Height = 36;
        _projects.ToolTip = "The project shown on the map and on the other screens. All projects shows every project.";

        var top = new StackPanel();
        top.Children.Add(brand);
        top.Children.Add(search);
        top.Children.Add(_scope);
        top.Children.Add(Caption("Project"));
        top.Children.Add(_projects);
        top.Children.Add(Caption("Screens"));
        top.Children.Add(_navList);

        var foot = new Border
        {
            Child = ThemeButton(), BorderBrush = Ui.Colour("RailLine"), BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(0, 8, 0, 0)
        };
        var panel = new DockPanel { Margin = new Thickness(14, 16, 14, 10) };
        Ui.Dock(panel, foot, Dock.Bottom);
        panel.Children.Add(new ScrollViewer { Content = top, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false });
        // A steel rail, dark in both themes, like the frame of a control panel. The boxes and buttons on it take the
        // rail's colours: the theme's brushes are swapped for the rail's inside it.
        var rail = new Border { Child = panel, Width = 236, Background = Ui.Colour("Rail") };
        foreach (var (key, railKey) in new[]
                 {
                     ("Surface", "RailBox"), ("Raised", "RailBox"), ("Line", "RailLine"), ("LineSoft", "RailLine"), ("Ink", "RailInk"),
                     ("Muted", "RailMuted"), ("Faint", "RailMuted"), ("Hover", "RailHover"), ("Pressed", "RailChosen"), ("Chosen", "RailChosen"),
                     ("Knob", "RailChosen"), ("Track", "Rail")
                 })
            rail.Resources[key] = Ui.Colour(railKey);
        System.Windows.Documents.TextElement.SetForeground(rail, Ui.Colour("RailInk"));
        return rail;
    }

    /// <summary>A small grey label over a group in the sidebar.</summary>
    private static TextBlock Caption(string text) => new()
    {
        Text = text, FontFamily = Ui.Font("DisplayFont"), FontSize = 12.5, FontWeight = FontWeights.Medium, Foreground = Ui.Colour("RailMuted"),
        Margin = new Thickness(2, 18, 0, 6)
    };

    /// <summary>Light, dark, or as Windows is set: a sun or a moon and what is in use, with a menu.</summary>
    private Button ThemeButton()
    {
        var sign = new TextBlock { FontFamily = Ui.Font("IconFont"), FontSize = 15, Width = 26, VerticalAlignment = VerticalAlignment.Center };
        var words = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(sign);
        row.Children.Add(words);
        var button = Ui.Button("", () => { }, "Quiet");
        button.Content = row;
        button.Margin = new Thickness(0);
        button.Padding = new Thickness(9, 5, 9, 5);
        button.HorizontalAlignment = HorizontalAlignment.Stretch;
        button.HorizontalContentAlignment = HorizontalAlignment.Left;
        button.ToolTip = "Light or dark";
        void Show()
        {
            sign.Text = Themes.Dark ? Moon : Sun;
            words.Text = (Themes.Dark ? "Dark" : "Light") + (Themes.Choice == ThemeChoice.Windows ? ", as Windows is set" : "");
        }
        Show();
        button.Click += (_, _) => Ui.Try(() =>
        {
            var menu = Ui.Menu();
            foreach (var (choice, text) in new[] { (ThemeChoice.Windows, "As Windows is set"), (ThemeChoice.Light, "Light"), (ThemeChoice.Dark, "Dark") })
                Ui.Entry(menu, text, () => ChooseTheme(choice), Themes.Choice == choice ? "\u2713" : "");
            menu.PlacementTarget = button;
            menu.Placement = PlacementMode.Top;
            button.ContextMenu = menu;
            menu.IsOpen = true;
        });
        Themes.Changed += Show;
        return button;
    }

    private const string Sun = "\uE706", Moon = "\uE708";

    private void ChooseTheme(ThemeChoice choice)
    {
        _tracker.Theme = choice;
        Themes.Choose(choice);
    }

    /// <summary>The running timer, wherever the user is: what it times, for how long, and a button to stop it.</summary>
    private UIElement TimerPill()
    {
        var dot = new TextBlock { Text = "●", Foreground = Ui.Colour("Accent"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
        var stop = Ui.Button("Stop", () => TimeActions.Stop(_session), "Primary");
        stop.Margin = new Thickness(0);
        stop.MinHeight = 26;
        stop.Padding = new Thickness(10, 2, 10, 2);
        var start = Ui.IconButton("\uE70F", "Started earlier? Change when the timer started", () => TimeActions.ChangeStart(_session));
        var discard = Ui.IconButton("\uE74D", "Discard the timer: no time is logged", () => TimeActions.Discard(_session));
        start.Margin = new Thickness(4, 0, 0, 0);
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(dot);
        row.Children.Add(_timerTask);
        row.Children.Add(_timerClock);
        row.Children.Add(stop);
        row.Children.Add(start);
        row.Children.Add(discard);
        _timer.Child = row;
        _timer.Background = Ui.Colour("AccentSoft");
        _timer.CornerRadius = new CornerRadius(6);
        _timer.Padding = new Thickness(12, 4, 5, 4);
        _timer.Margin = new Thickness(10, 0, 0, 0);
        _timer.Cursor = Cursors.Hand;
        _timer.ToolTip = "The timer is running. Click to open the task.";
        _timer.MouseLeftButtonUp += (_, e) =>
        {
            if (Ui.Within<Button>(e.OriginalSource) is not null || _running?.TaskId is not { } task) return;
            Ui.Try(() => Go(_running.ProjectId, TargetType.Task, task));
        };
        return _timer;
    }

    private void ShowTimer()
    {
        _running = _tracker.Time.Running();
        _timer.Visibility = _running is null ? Visibility.Collapsed : Visibility.Visible;
        if (_running is null) return;
        _timerTask.Text = _running.TaskTitle;
        _timerClock.Text = TimeActions.Elapsed(_running);
    }

    /// <param name="width">The room the screen needs; with less it scrolls. 0 means it adapts by itself.</param>
    private TabItem Tab(string glyph, string title, UIElement view, double width = 0, double height = 0)
    {
        var header = new StackPanel { Orientation = Orientation.Horizontal };
        header.Children.Add(new TextBlock
        {
            Text = glyph, FontFamily = Ui.Font("IconFont"), FontSize = 14, FontWeight = FontWeights.Normal,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 1, 8, 0)
        });
        header.Children.Add(new TextBlock { Text = title, VerticalAlignment = VerticalAlignment.Center });
        System.Windows.Automation.AutomationProperties.SetName(header, title);
        var tab = new TabItem { Header = header, Content = width > 0 ? Ui.Roomy(view, width, height) : view, Tag = view };
        _tabs.Items.Add(tab);

        var icon = new TextBlock
        {
            Text = glyph, FontFamily = Ui.Font("IconFont"), FontSize = 14, FontWeight = FontWeights.Normal, Width = 26, VerticalAlignment = VerticalAlignment.Center
        };
        var count = new TextBlock { FontFamily = Ui.Font("MonoFont"), FontSize = 11, FontWeight = FontWeights.Medium, VerticalAlignment = VerticalAlignment.Center };
        var pill = new Border { Child = count, CornerRadius = new CornerRadius(4), Padding = new Thickness(6, 1, 6, 1), VerticalAlignment = VerticalAlignment.Center };
        var row = new DockPanel();
        Ui.Dock(row, icon, Dock.Left);
        Ui.Dock(row, pill, Dock.Right);
        row.Children.Add(new TextBlock { Text = title, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
        var item = new RadioButton { Content = row, Style = Ui.Look("NavItem"), GroupName = "Screens", ToolTip = $"{title} (Ctrl+{_nav.Count + 1})" };
        System.Windows.Automation.AutomationProperties.SetName(item, title);
        item.Click += (_, _) => Ui.Try(() => OpenScreen(tab));
        _navList.Children.Add(item);
        _nav.Add((tab, item, pill, count));
        return tab;
    }

    /// <summary>A screen chosen in the sidebar. Choosing the open one again reads it again.</summary>
    private void OpenScreen(TabItem tab)
    {
        if (_results.Visibility == Visibility.Visible) ClearSearch();
        if (_tabs.SelectedItem != tab)
        {
            _tabs.SelectedItem = tab;
            return;
        }
        if (tab == _mapTab) { _map.Load(); ShowSelection(); }
        else { ReloadTab(); UpdateTools(); }
        MarkNav();
    }

    /// <summary>The open screen is marked in the sidebar.</summary>
    private void MarkNav()
    {
        foreach (var n in _nav) n.Item.IsChecked = n.Tab == _tabs.SelectedItem && _results.Visibility != Visibility.Visible;
    }

    /// <summary>
    /// The counts beside the screens: what is waiting on the map, mails, open tasks and progress. A count that needs a
    /// look (an overdue task, a mail without details, a project behind plan) is red.
    /// </summary>
    private void CountNav()
    {
        foreach (var n in _nav) Count(n.Tab, "", false);
        if (_map.ProjectId is null) return;
        var today = DateOnly.FromDateTime(DateTime.Today);
        if (_map.ShowAll)
        {
            var all = _tracker.Summaries.All(today);
            Count(_tasksTab, all.OpenTasks > 0 ? all.OpenTasks.ToString() : "", all.OverdueTasks > 0);
            return;
        }
        if (Current is not { } p) return;
        var s = _tracker.Summaries.Summary(p.Id, today);
        var pending = _tracker.Matches.Pending(p.Id).Select(m => (m.IsFolder, m.MissingId)).Distinct().Count();
        Count(_mapTab, pending > 0 ? pending.ToString() : "", true);
        Count(_emailsTab, s.Mails > 0 ? s.Mails.ToString() : "", s.MailsWithoutDetails > 0);
        Count(_tasksTab, s.OpenTasks > 0 ? s.OpenTasks.ToString() : "", s.OverdueTasks > 0);
        Count(_progressTab, $"{s.Progress.Percent:0}%", s.Progress.Behind > 0);
    }

    private void Count(TabItem tab, string text, bool needsLook)
    {
        var (_, _, pill, count) = _nav.First(n => n.Tab == tab);
        count.Text = text;
        pill.Visibility = text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        // A count that needs you is a solid red badge, like an alarm on a panel; the others are quiet.
        pill.Background = needsLook ? Ui.Colour("Alarm") : Brushes.Transparent;
        count.Foreground = Ui.Colour(needsLook ? "OnAccent" : "RailMuted");
    }

    private void Switch(TabItem tab)
    {
        var was = _loading;
        _loading = true;
        _tabs.SelectedItem = tab;
        _loading = was;
    }

    /// <summary>The details panel, the project box and the warning banner follow what is selected on the map.</summary>
    private void ShowSelection()
    {
        var choices = _tracker.Projects.List().Select(p => new Choice<long>(p.Id, p.Name)).Prepend(new Choice<long>(AllProjects, "All projects")).ToList();
        var was = _loading;
        _loading = true;
        if (!_projects.Items.Cast<Choice<long>>().SequenceEqual(choices))
        {
            _projects.Items.Clear();
            foreach (var c in choices) _projects.Items.Add(c);
        }
        var shown = _map.ShowAll ? AllProjects : _map.ProjectId;
        _projects.SelectedItem = _projects.Items.Cast<Choice<long>>().FirstOrDefault(c => c.Value == shown);
        _loading = was;

        var item = _map.Details();
        _details.Visibility = item is null ? Visibility.Collapsed : Visibility.Visible;
        if (item is not null) _details.Display(item);
        if (Current is { } current) ShowBanner(current);
        else _banner.Visibility = Visibility.Collapsed;
        UpdateTools();
    }

    private void Shortcut(KeyEventArgs e)
    {
        var keys = Keyboard.Modifiers;
        if (keys == (ModifierKeys.Alt | ModifierKeys.Shift) && (e.Key == Key.System ? e.SystemKey : e.Key) == Key.P)
        {
            ShowDetails(!_detailsWanted);
            e.Handled = true;
            return;
        }
        if (keys == (ModifierKeys.Alt | ModifierKeys.Shift) && (e.Key == Key.System ? e.SystemKey : e.Key) == Key.L)
        {
            ShowPlaces(!_placesWanted);
            e.Handled = true;
            return;
        }
        if (_map.ProjectId is not { } current) return;
        if (keys == ModifierKeys.Control && e.Key is >= Key.D1 and <= Key.D9 && e.Key - Key.D1 < _nav.Count) OpenScreen(_nav[e.Key - Key.D1].Tab);
        else if (keys == ModifierKeys.Control && e.Key == Key.F) FocusSearch();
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
        _scope.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        MarkNav();
        UpdateTools();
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

    /// <summary>
    /// Opens a record from another screen, such as the Overview's "Needs attention" list. A task stays in the list of all
    /// projects if that is shown; a general task (no project) always opens there. Anything else opens its project.
    /// </summary>
    private void Go(long? projectId, TargetType type, long id)
    {
        ClearSearch();
        if (projectId is null || (type == TargetType.Task && _map.ShowAll))
        {
            if (!_map.ShowAll) { _map.ShowAll = true; _map.Load(); }
            Switch(_tasksTab);
            ShowSelection();
            ReloadTab();
            if (id > 0) ((ISelects)_tasksTab.Tag).Select(id);
            return;
        }
        if (_map.ShowAll) { _map.ShowAll = false; }
        var project = new MapKey(projectId.Value, TargetType.Project, projectId.Value);
        switch (type)
        {
            case TargetType.Folder or TargetType.File:
                Switch(_mapTab);
                _map.Select(new MapKey(projectId.Value, type, id));
                break;
            case TargetType.Email: OpenRecord(project, _emailsTab, id); break;
            case TargetType.Task: OpenRecord(project, _tasksTab, id); break;
            case TargetType.Milestone: OpenRecord(project, _progressTab, id); break;
            default: OpenRecord(project, _overviewTab, id); break;
        }
    }

    private void OpenRecord(MapKey project, TabItem tab, long id)
    {
        Switch(tab);
        _map.Select(project);
        ReloadTab();
        if (tab.Tag is ISelects view && id > 0) view.Select(id);
    }

    // ---- keeping the window up to date ----

    /// <summary>With All projects in the box, a tab that can show every project does so; the others show the selected project.</summary>
    private void ReloadTab()
    {
        ShowTimer();
        var view = (_tabs.SelectedItem as TabItem)?.Tag;
        if (_map.ShowAll && view is IAllProjects all) all.ReloadAll();
        else if (Current is { } p && view is IProjectView one) one.Reload(p);
    }

    /// <summary>Reads everything again, staying where the user is.</summary>
    private void RefreshView()
    {
        _map.Load();
        var any = _map.ProjectId is not null;
        _main.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
        _welcome.Visibility = any ? Visibility.Collapsed : Visibility.Visible;
        _navList.IsEnabled = _projects.IsEnabled = any;
        ApplyPanels();
        ShowSelection();
        MarkNav();
        CountNav();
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

    /// <summary>Where new projects are created. It was chosen when the app was installed.</summary>
    private void ProjectsFolderSettings()
    {
        var dialog = new FormDialog("Projects folder", 560);
        var path = dialog.AddFolderPath("Projects folder", _tracker.ProjectsFolder);
        dialog.AddHint("New projects are created in this folder. Projects you opened from an existing folder stay where they are. " +
                       "Changing it moves nothing.");
        dialog.Run(() =>
        {
            var folder = path.Text.Trim();
            if (folder.Length > 0 && !Path.IsPathFullyQualified(folder)) throw new ArgumentException("Enter a full path, such as D:\\Projects.");
            _tracker.ProjectsFolder = folder;
        });
    }

    private void NewProject()
    {
        var dialog = new FormDialog("New project", 560);
        var name = dialog.AddText("Name");
        var projects = _tracker.ProjectsFolder;
        var path = dialog.AddFolderPath("Local folder for this project", projects);
        dialog.AddHint(projects.Length > 0 ? $"The folder is created if it does not exist. New projects go into {projects} unless you choose another place."
            : "The folder is created if it does not exist.");
        // The projects folder plus the name is offered until the user types a path of their own.
        var offered = projects;
        name.TextChanged += (_, _) =>
        {
            if (projects.Length == 0 || path.Text != offered) return;
            offered = name.Text.Trim().Length == 0 ? projects : Path.Combine(projects, name.Text.Trim());
            path.Text = offered;
        };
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

    /// <summary>Adds a project folder that is already on disk, as it is. Nothing is created or copied.</summary>
    private void AddExistingProject()
    {
        var dialog = new FormDialog("Open existing project folder", 560);
        var path = dialog.AddFolderPath("Project folder");
        dialog.AddHint("Its folders and files are added to the map as they are. Nothing on disk is created, copied or changed.\n" +
                       "A folder called \"... Correspondence\", \"Emails\", \"Email\", \"Mails\" or \"Mail\" becomes the mail folder.");
        var name = dialog.AddText("Name");
        // The folder's own name is offered as the project name until the user types one.
        var offered = "";
        path.TextChanged += (_, _) =>
        {
            if (name.Text != offered) return;
            var trimmed = path.Text.Trim().TrimEnd('\\', '/');
            offered = trimmed.Length == 0 ? "" : Path.GetFileName(trimmed);
            name.Text = offered;
        };
        var description = dialog.AddText("Description (optional)", "", true);
        var type = dialog.AddChoice("Project type", ProjectService.ProjectTypes.Select(t => new Choice<string>(t, t)), "Engineering");
        var notes = dialog.AddText("General notes (optional)", "", true);
        Project? added = null;
        if (!dialog.Run(() => added = _tracker.Projects.AddExisting(name.Text, path.Text, description.Text,
                FormDialog.Value<string>(type), notes.Text), "Open"))
            return;
        Switch(_mapTab);
        _map.Select(new MapKey(added!.Id, TargetType.Project, added.Id), true);
        RefreshView();
        _watched[added.Id] = added.RootPath;
        _watch.Start(added);
        _status.Text = "Reading the folders and files of " + added.Name + "…";
    }
}
