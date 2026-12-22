using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;

namespace ProjectFileTracker.Desktop;

/// <summary>
/// The window. Along the top: the app, the screens as tabs, the running timer, search, and light or dark. Under it the
/// project bar says which project is shown and holds the open screen's own actions, such as the file tools on the map.
/// On the map, places sit on the left and the details on the right, as in File Explorer.
/// </summary>
public sealed class MainWindow : Window
{
    private readonly Tracker _tracker;
    private readonly WatchService _watch;
    private readonly Session _session;

    // File tools (in the project bar while the map is shown) and the side panels
    private readonly ToolStrip _tools;
    private readonly ColumnDefinition _sideColumn = new() { Width = new GridLength(320), MinWidth = 280, MaxWidth = 560 };
    private readonly UIElement _side;
    private readonly ColumnDefinition _placesColumn = new() { Width = new GridLength(250), MinWidth = 200, MaxWidth = 520 };
    private readonly PlacesPanel _places;
    private readonly GridSplitter _placesSplitter = Splitter(true);
    private GridLength _placesWidth = new(250);
    private readonly UIElement _placesHost;
    private bool _detailsWanted = true, _placesWanted = true; // what the user asked for; both are shown only on the map
    private readonly GridSplitter _splitter = Splitter(false);
    private GridLength _sideWidth = new(320);
    private readonly DetailsPanel _details;
    private readonly TextBlock _status;

    // Top bar
    private readonly TopBar _top;
    private readonly TabBar _tabBar = new();
    private readonly List<TabItem> _screens = new(); // in the order of the tab bar
    private readonly TextBox _query = new();
    private readonly Grid _search = new();
    private readonly Button _searchButton;
    private readonly SquircleBorder _searchRing = new() { Capsule = true, BorderThickness = 2, Margin = new Thickness(-4), IsHitTestVisible = false, Visibility = Visibility.Hidden };
    private readonly SquircleBorder _searchKey = new() { CornerRadius = new CornerRadius(7), BorderThickness = 1, Height = 22, Padding = new Thickness(7, 0, 7, 0), IsHitTestVisible = false };
    private bool _searchOpen; // the narrow search button was pressed: the box opens until it loses the focus
    private readonly ComboBox _scope = new() { Width = 150, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly DispatcherTimer _typing = new() { Interval = TimeSpan.FromMilliseconds(300) };
    private readonly SquircleBorder _timer = new() { Visibility = Visibility.Collapsed };
    private readonly TextBlock _timerClock = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(9, 0, 10, 0) };
    private TimeEntry? _running;

    // Content
    private readonly ProjectBar _projectBar = new() { Margin = new Thickness(20, 2, 20, 0) };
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

    private const long AllProjects = 0; // record ids start at 1
    private const double WideEnough = 1240; // narrower than this, Places gives its room to the map and only the open tab keeps its name
    private readonly Dictionary<long, bool> _rootMissing = new();
    private readonly Dictionary<long, string> _watched = new(); // project id -> folder being watched
    private Action _bannerAction = () => { };
    private long _counted = long.MinValue; // the project (or All projects) the counts and the project bar were read for
    private bool _loading;

    public MainWindow(Tracker tracker, WatchService watch, string? startupProblem)
    {
        _tracker = tracker;
        _watch = watch;
        tracker.Db.ReadWithoutWaiting(); // the window never waits for a save to show what it has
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
        // The Overview scrolls by itself, and puts its buttons in the project bar.
        _overviewTab = Tab("\uE80F", "Overview", new OverviewView(_session)
        {
            NewProject = NewProject, AddExisting = AddExistingProject,
            Settings = menu => { Ui.Entry(menu, "Template folders…", TemplateSettings); Ui.Entry(menu, "Projects folder…", ProjectsFolderSettings); }
        });
        _emailsTab = Tab("\uE715", "Emails", new EmailsView(_session), 640, 580);
        _tasksTab = Tab("\uE73A", "Tasks", new TasksView(_session), 760, 560);
        _progressTab = Tab("\uE9D2", "Progress", new ProgressView(_session), 640, 500);
        _timesheetTab = Tab("\uE823", "Timesheet", new TimesheetView(_session), 760, 640);
        _timelineTab = Tab("\uE81C", "Timeline", _timeline, 640, 440);
        // Chosen here: left to itself the tab control picks it while the window is being laid out.
        _tabs.SelectedItem = _mapTab;
        _tabBar.SelectedIndex = 0;
        _tabBar.Compact = Width < WideEnough;

        _body.Children.Add(_tabs);
        _body.Children.Add(_results);
        _main.Children.Add(_body);

        var hello = Ui.Text("Welcome", false, 38);
        hello.FontFamily = Ui.Font("DisplayFont");
        hello.FontWeight = FontWeights.SemiBold;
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

        // The map takes the room in the middle; the details sit on the right, as the details pane does in File Explorer.
        // Places (Desktop, Downloads, the drives) sit on the far left, so a downloaded file can be dragged onto the map.
        // Each is a card. The screens keep 14 px around their own cards, so the page is set in by 6 px: every card's
        // edge is then 20 px from the window's, in line with the project bar, and 14 px from the next card.
        var layout = new Grid { Margin = new Thickness(6, 0, 6, 6) };
        layout.ColumnDefinitions.Add(_placesColumn);
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        layout.ColumnDefinitions.Add(_sideColumn);
        _side = SidePanel();
        _places = new PlacesPanel(() => _map.TargetFolder, paths => _map.CopyInto(paths));
        var placesCard = Ui.Card(_places, 4);
        placesCard.ClipContent = true;
        placesCard.Margin = new Thickness(14, 14, 0, 14);
        _placesHost = placesCard;
        Grid.SetColumn(placesCard, 0);
        Grid.SetColumn(_placesSplitter, 1);
        Grid.SetColumn(content, 2);
        Grid.SetColumn(_splitter, 3);
        Grid.SetColumn(_side, 4);
        layout.Children.Add(placesCard);
        layout.Children.Add(_side);
        layout.Children.Add(content);
        layout.Children.Add(_placesSplitter);
        layout.Children.Add(_splitter);
        _tools = new ToolStrip(OpenNewMenu, () => _map.CutSelected(), () => _map.CopySelected(), () => _map.PasteHere(),
            () => _map.RenameSelected(), () => _map.DeleteSelected(), ShowDetails, ShowPlaces);

        _searchButton = Ui.SquircleButton("\uE721", "Search (Ctrl+F)", OpenSearch, 38, true);
        var (brand, names) = Brand();
        _top = new TopBar(brand, names, _tabBar, RightSide(), SearchActive, ShowSearch) { Margin = new Thickness(20, 0, 20, 0) };
        var all = new DockPanel();
        Ui.Dock(all, _top, Dock.Top);
        Ui.Dock(all, _projectBar, Dock.Top);
        all.Children.Add(layout);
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
            Ui.Info("A file operation is still running. Close the app when it has finished. If Windows shows a progress window, you can press Cancel there.");
        };
        _projectBar.Chosen += id =>
        {
            if (_loading) return;
            Ui.Try(() =>
            {
                _map.ShowAll = id == AllProjects;
                if (_map.ShowAll) _map.Load();
                else _map.Select(new MapKey(id, TargetType.Project, id), true);
                ShowSelection();
                if (_results.Visibility == Visibility.Visible) RunSearch();
                else ReloadTab();
            });
        };
        _tabBar.Picked += index => Ui.Try(() => OpenScreen(_screens[index]));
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
            ShowSearchHints();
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
        SizeChanged += (_, e) =>
        {
            if (!e.WidthChanged) return;
            _tabBar.Compact = e.NewSize.Width < WideEnough;
            if ((e.PreviousSize.Width >= WideEnough) != (e.NewSize.Width >= WideEnough)) Ui.Try(ApplyPanels);
        };
        _watch.Scanned += (id, result) => Dispatcher.BeginInvoke(new Action(() => Ui.Try(() => OnScanned(id, result))));
        _watch.Failed += (_, error) => Dispatcher.BeginInvoke(new Action(() => _status.Text = "Could not check files: " + error.Message + " Trying again."));

        // Most colours follow by themselves; what is drawn by hand, or mixed from two colours, is drawn again.
        Themes.Changed += () => Ui.Try(() => { _map.InvalidateVisual(); _tabBar.InvalidateVisual(); RefreshView(); });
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

    /// <summary>What the project bar shows: a project, All projects (0), or nothing yet (-1).</summary>
    private long Shown => _map.ShowAll ? AllProjects : _map.ProjectId ?? -1;

    // ---- building the window ----

    /// <summary>A splitter between two cards: it fills the 14 px gap between them, so it takes no room of its own.</summary>
    private static GridSplitter Splitter(bool onLeft)
    {
        var splitter = new GridSplitter
        {
            Width = 14, HorizontalAlignment = HorizontalAlignment.Stretch, Background = Brushes.Transparent, Focusable = false,
            Margin = onLeft ? new Thickness(0, 14, -14, 14) : new Thickness(-14, 14, 0, 14)
        };
        Panel.SetZIndex(splitter, 1);
        return splitter;
    }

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
            Child = bottom, BorderBrush = Ui.Colour("LineSoft"), BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(0, 8, 0, 0), Margin = new Thickness(0, 8, 0, 0)
        };

        var panel = new DockPanel { Margin = new Thickness(18, 16, 14, 10) };
        Ui.Dock(panel, foot, Dock.Bottom);
        panel.Children.Add(_details);
        var card = Ui.Card(panel, 0);
        card.ClipContent = true;
        card.Margin = new Thickness(0, 14, 14, 14);
        return card;
    }

    /// <summary>
    /// The app's mark and name, on the left of the top bar: an ink squircle with a folder in the page colour and a small
    /// orange lamp, then the name over the version. The name gives way when the bar is short of room.
    /// </summary>
    private static (FrameworkElement Brand, FrameworkElement Names) Brand()
    {
        var mark = new Grid { Width = 34, Height = 34, Margin = new Thickness(0, 0, 11, 0), VerticalAlignment = VerticalAlignment.Center };
        mark.Children.Add(new SquircleBorder { Background = Ui.Colour("Ink"), CornerRadius = new CornerRadius(11) });
        mark.Children.Add(new TextBlock
        {
            Text = "\uE8B7", FontFamily = Ui.Font("IconFont"), FontSize = 15, Foreground = Ui.Colour("Canvas"),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
        });
        mark.Children.Add(new Dot
        {
            Fill = Ui.Colour("Accent"), Size = 6, Glow = true, HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 5, 5, 0)
        });
        var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        names.Children.Add(new TextBlock
        {
            Text = Ui.AppName, FontFamily = Ui.Font("DisplayFont"), FontWeight = FontWeights.SemiBold, FontSize = 13, Foreground = Ui.Colour("Ink")
        });
        names.Children.Add(new TextBlock
        {
            Text = "Version " + Ui.Version, FontFamily = Ui.Font("MonoFont"), FontSize = 10.5, Foreground = Ui.Colour("Faint"), Margin = new Thickness(0, 1, 0, 0)
        });
        var brand = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        brand.Children.Add(mark);
        brand.Children.Add(names);
        System.Windows.Automation.AutomationProperties.SetName(brand, $"{Ui.AppName}, version {Ui.Version}");
        return (brand, names);
    }

    /// <summary>The right of the top bar: the running timer, where search looks while it shows results, search, and light or dark.</summary>
    private UIElement RightSide()
    {
        _scope.Items.Add(new Choice<bool>(true, "In all projects"));
        _scope.Items.Add(new Choice<bool>(false, "In this project"));
        _scope.SelectedIndex = 0;
        _scope.ToolTip = "Where search looks";
        _scope.Visibility = Visibility.Collapsed; // only while searching

        var theme = ThemeButton();
        theme.Margin = new Thickness(10, 0, 0, 0);
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(TimerPill());
        row.Children.Add(_scope);
        row.Children.Add(SearchBox());
        row.Children.Add(theme);
        return row;
    }

    // ---- search box ----

    /// <summary>
    /// Search: a capsule with a symbol, the box and the "Ctrl F" key. When the top bar is short of room it is a search
    /// button, and opens into the capsule while it is used.
    /// </summary>
    private UIElement SearchBox()
    {
        _query.Style = Ui.Look("Bare");
        _query.VerticalAlignment = VerticalAlignment.Center;
        _query.Margin = new Thickness(0, 0, 10, 0);
        System.Windows.Automation.AutomationProperties.SetName(_query, "Search");
        var field = Ui.Hinted(_query, "Search");
        ((TextBlock)field.Children[1]).Margin = new Thickness(2, 0, 0, 0);
        var icon = new TextBlock
        {
            Text = "\uE721", FontFamily = Ui.Font("IconFont"), FontSize = 13, Foreground = Ui.Colour("Muted"), Width = 38,
            TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 1, 0, 0)
        };
        _searchKey.Child = new TextBlock
        {
            Text = "Ctrl F", FontFamily = Ui.Font("MonoFont"), FontSize = 10.5, Foreground = Ui.Colour("Faint"), VerticalAlignment = VerticalAlignment.Center
        };
        _searchKey.BorderBrush = Ui.Colour("Line");
        _searchKey.Margin = new Thickness(0, 0, 8, 0);
        _searchKey.VerticalAlignment = VerticalAlignment.Center;
        var row = new DockPanel();
        Ui.Dock(row, icon, Dock.Left);
        Ui.Dock(row, _searchKey, Dock.Right);
        row.Children.Add(field);
        var capsule = new SquircleBorder
        {
            Child = row, Capsule = true, Background = Ui.Colour("Surface"), BorderBrush = Ui.Colour("LineSoft"), BorderThickness = 1,
            Width = 220, Height = 38, Cursor = Cursors.IBeam,
            ToolTip = "Search the names and notes of folders, files, mails and tasks (Ctrl+F)"
        };
        // A click anywhere on the capsule goes to the box.
        capsule.MouseLeftButtonDown += (_, e) =>
        {
            if (_query.IsKeyboardFocusWithin) return;
            e.Handled = true;
            _query.Focus();
        };
        _searchRing.BorderBrush = Ui.Colour("Accent");
        _query.GotKeyboardFocus += (_, _) =>
        {
            _searchOpen = false; // the focus keeps it open now
            ShowSearchHints();
            _top.InvalidateMeasure();
        };
        _query.LostKeyboardFocus += (_, _) =>
        {
            _searchOpen = false;
            ShowSearchHints();
            _top.InvalidateMeasure();
        };
        var wide = new Grid { VerticalAlignment = VerticalAlignment.Center };
        wide.Children.Add(capsule);
        wide.Children.Add(_searchRing);
        _search.Children.Add(wide);
        _search.Children.Add(_searchButton);
        _search.VerticalAlignment = VerticalAlignment.Center;
        ShowSearch(true);
        return _search;
    }

    /// <summary>The capsule (true) or the search button (false). The top bar chooses, from the room it has.</summary>
    private void ShowSearch(bool wide)
    {
        _search.Children[0].Visibility = wide ? Visibility.Visible : Visibility.Collapsed;
        _searchButton.Visibility = wide ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>Search is in use, so it keeps the capsule even when the top bar is short of room.</summary>
    private bool SearchActive() => _searchOpen || _query.IsKeyboardFocusWithin || _query.Text.Length > 0;

    /// <summary>The ring shows while the box has the focus; the "Ctrl F" key only while it has neither the focus nor text.</summary>
    private void ShowSearchHints()
    {
        var focused = _query.IsKeyboardFocusWithin;
        _searchRing.Visibility = focused ? Visibility.Visible : Visibility.Hidden;
        _searchKey.Visibility = focused || _query.Text.Length > 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>The narrow search button: the capsule opens, with the focus in the box.</summary>
    private void OpenSearch()
    {
        _searchOpen = true;
        _top.InvalidateMeasure();
        _top.UpdateLayout();
        _query.Focus();
        _query.SelectAll();
    }

    // ---- the toolbar ----

    /// <summary>
    /// The file tools act on what is selected on the map, so they rest while something else is on screen. They sit in
    /// the project bar while the map is shown, and leave it on the other screens.
    /// </summary>
    private void UpdateTools()
    {
        var onMap = OnMap();
        _tools.Show(onMap ? _map.Tools() : ToolState.None);
        _projectBar.SetActions(TabActions());
        ApplyPanels();
    }

    /// <summary>The open tab's own buttons for the project bar: the file tools on the map, the Overview's buttons there.</summary>
    private UIElement? TabActions() => OnMap() ? _tools
        : _main.Visibility == Visibility.Visible && _results.Visibility != Visibility.Visible && _tabs.SelectedItem == _overviewTab
            ? ((OverviewView)_overviewTab.Tag).Actions : null;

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
        menu.VerticalOffset = 4;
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

    // ---- top bar: light or dark, and the timer ----

    /// <summary>Light, dark, or as Windows is set: a sun or a moon on a squircle, with a menu.</summary>
    private Button ThemeButton()
    {
        var button = Ui.SquircleButton(Sun, "Light or dark", () => { }, 38, true);
        button.Click += (_, _) => Ui.Try(() =>
        {
            var menu = Ui.Menu();
            foreach (var (choice, text) in new[] { (ThemeChoice.Windows, "As Windows is set"), (ThemeChoice.Light, "Light"), (ThemeChoice.Dark, "Dark") })
                Ui.Entry(menu, text, () => ChooseTheme(choice), Themes.Choice == choice ? "\u2713" : "");
            Under(menu, button);
        });
        void Show()
        {
            button.Content = Themes.Dark ? Moon : Sun;
            button.ToolTip = "Light or dark. Now: " + (Themes.Dark ? "dark" : "light") + (Themes.Choice == ThemeChoice.Windows ? ", as Windows is set" : "");
        }
        Show();
        Themes.Changed += Show;
        return button;
    }

    /// <summary>
    /// Opens a menu under something on the right of the top bar, lined up with its right edge. The menu is built
    /// afresh each time, so it is not kept as the element's own right-click menu.
    /// </summary>
    private static void Under(ContextMenu menu, FrameworkElement target)
    {
        menu.PlacementTarget = target;
        menu.Placement = PlacementMode.Custom;
        menu.CustomPopupPlacementCallback = (popup, at, _) =>
            new[] { new CustomPopupPlacement(new Point(at.Width - popup.Width, at.Height + 6), PopupPrimaryAxis.Horizontal) };
        menu.IsOpen = true;
    }

    private const string Sun = "\uE706", Moon = "\uE708";

    private void ChooseTheme(ThemeChoice choice)
    {
        _tracker.Theme = choice;
        Themes.Choose(choice);
    }

    /// <summary>
    /// The running timer, wherever the user is: a capsule with a glowing orange lamp, the time in mono and a button to
    /// stop it. The task is in its tip; a click opens the task. The arrow, or a right-click, offers the rest.
    /// </summary>
    private UIElement TimerPill()
    {
        _timerClock.FontFamily = Ui.Font("MonoFont");
        _timerClock.FontSize = 13;
        _timerClock.FontWeight = FontWeights.Medium;
        _timerClock.Foreground = Ui.Colour("Ink");
        var stop = Ui.SquircleButton("\uE71A", "Stop the timer and log the time", () => TimeActions.Stop(_session), 28);
        stop.Background = Ui.Colour("AccentSoft");
        stop.Foreground = Ui.Colour("AccentDark");
        stop.BorderBrush = Brushes.Transparent;
        stop.FontSize = 11;
        Ui.SetCorner(stop, new CornerRadius(10));
        var more = Ui.SquircleButton("\uE70D", "More: open the task, change when the timer started, or discard it", () => { }, 28);
        more.FontSize = 10;
        more.Margin = new Thickness(2, 0, 0, 0);
        more.Click += (_, _) => Ui.Try(() => OpenTimerMenu(more));
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(new Dot { Fill = Ui.Colour("Accent"), Size = 7, Glow = true, VerticalAlignment = VerticalAlignment.Center });
        row.Children.Add(_timerClock);
        row.Children.Add(stop);
        row.Children.Add(more);
        _timer.Child = row;
        _timer.Capsule = true;
        _timer.Background = Ui.Colour("Surface");
        _timer.BorderBrush = Ui.Colour("LineSoft");
        _timer.BorderThickness = 1;
        _timer.Height = 38;
        _timer.Padding = new Thickness(15, 0, 4, 0);
        _timer.Margin = new Thickness(0, 0, 10, 0);
        _timer.VerticalAlignment = VerticalAlignment.Center;
        _timer.Cursor = Cursors.Hand;
        System.Windows.Automation.AutomationProperties.SetName(_timer, "Timer");
        _timer.MouseLeftButtonUp += (_, e) =>
        {
            if (Ui.Within<ButtonBase>(e.OriginalSource) is not null || _running?.TaskId is not { } task) return;
            Ui.Try(() => Go(_running.ProjectId, TargetType.Task, task));
        };
        _timer.MouseRightButtonUp += (_, e) =>
        {
            e.Handled = true;
            Ui.Try(() => OpenTimerMenu(_timer));
        };
        return _timer;
    }

    private void OpenTimerMenu(FrameworkElement under)
    {
        if (_running is null) return;
        var menu = Ui.Menu();
        if (_running.TaskId is { } task) Ui.Entry(menu, "Open the task", () => Go(_running.ProjectId, TargetType.Task, task));
        Ui.Entry(menu, "Stop and log the time", () => TimeActions.Stop(_session));
        Ui.Line(menu);
        Ui.Entry(menu, "Started earlier? Change when the timer started…", () => TimeActions.ChangeStart(_session));
        Ui.Entry(menu, "Discard the timer: no time is logged…", () => TimeActions.Discard(_session));
        Under(menu, under);
    }

    private void ShowTimer()
    {
        _running = _tracker.Time.Running();
        _timer.Visibility = _running is null ? Visibility.Collapsed : Visibility.Visible;
        if (_running is null) return;
        _timerClock.Text = TimeActions.Elapsed(_running);
        _timer.ToolTip = $"The timer is running: {_running.TaskTitle}. Click to open the task.";
    }

    // ---- screens ----

    /// <param name="width">The room the screen needs; with less it scrolls. 0 means it adapts by itself.</param>
    private TabItem Tab(string glyph, string title, UIElement view, double width = 0, double height = 0)
    {
        var tab = new TabItem { Header = title, Content = width > 0 ? Ui.Roomy(view, width, height) : view, Tag = view };
        System.Windows.Automation.AutomationProperties.SetName(tab, title);
        _tabs.Items.Add(tab);
        _tabBar.Add(glyph, title);
        _screens.Add(tab);
        return tab;
    }

    /// <summary>A screen chosen in the tab bar. Choosing the open one again reads it again.</summary>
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

    /// <summary>
    /// The open screen is marked in the tab bar; none while search results are shown. The project bar has its fuller
    /// form on the Overview, and holds the file tools on the map.
    /// </summary>
    private void MarkNav()
    {
        var results = _results.Visibility == Visibility.Visible;
        _tabBar.SelectedIndex = results ? -1 : _screens.IndexOf((TabItem)_tabs.SelectedItem);
        _projectBar.Full = !results && _tabs.SelectedItem == _overviewTab;
        _projectBar.SetActions(TabActions());
    }

    /// <summary>
    /// The counts in the tabs: what is waiting on the map, mails, open tasks and progress. A count that needs a look
    /// (an overdue task, a mail without details, a project behind plan) is orange. The project bar's facts are read
    /// at the same time.
    /// </summary>
    private void CountNav()
    {
        _counted = Shown;
        for (var i = 0; i < _screens.Count; i++) _tabBar.SetCount(i, "", false);
        if (_map.ProjectId is null) return;
        var today = DateOnly.FromDateTime(DateTime.Today);
        if (_map.ShowAll)
        {
            var all = _tracker.Summaries.All(today);
            Count(_tasksTab, all.OpenTasks > 0 ? all.OpenTasks.ToString() : "", all.OverdueTasks > 0);
            var behind = all.Projects.Count(r => r.Progress.Behind > 0);
            _projectBar.Show("Portfolio", "All projects", new[]
            {
                Glance.Count(all.Projects.Count, "project", "projects"),
                Glance.Count(all.OpenTasks, "open task", "open tasks"),
                all.OverdueTasks > 0 ? $"{all.OverdueTasks} overdue" : "",
                behind > 0 ? $"{behind} behind plan" : "",
                all.OpenGeneralTasks > 0 ? Glance.Count(all.OpenGeneralTasks, "general task", "general tasks") + " open" : ""
            });
            return;
        }
        if (Current is not { } p) return;
        var s = _tracker.Summaries.Summary(p.Id, today);
        var pending = _tracker.Matches.Pending(p.Id).Select(m => (m.IsFolder, m.MissingId)).Distinct().Count();
        Count(_mapTab, pending > 0 ? pending.ToString() : "", true);
        Count(_emailsTab, s.Mails > 0 ? s.Mails.ToString() : "", s.MailsWithoutDetails > 0);
        Count(_tasksTab, s.OpenTasks > 0 ? s.OpenTasks.ToString() : "", s.OverdueTasks > 0);
        Count(_progressTab, $"{s.Progress.Percent:0}%", s.Progress.Behind > 0);

        var projects = _tracker.Projects.List();
        var at = projects.FindIndex(x => x.Id == p.Id) + 1;
        _projectBar.Show(at > 0 ? $"Project · {at} of {projects.Count}" : "Project", p.Name, new[]
        {
            p.ProjectType,
            p.RootPath,
            Glance.Count(s.Files, "file", "files") + (s.MissingFiles > 0 ? $" · {s.MissingFiles} missing" : ""),
            "Added " + Time.Show(DateOnly.FromDateTime(p.CreatedRecordedAt.ToLocalTime()))
        });
    }

    private void Count(TabItem tab, string text, bool needsLook) => _tabBar.SetCount(_screens.IndexOf(tab), text, needsLook);

    private void Switch(TabItem tab)
    {
        var was = _loading;
        _loading = true;
        _tabs.SelectedItem = tab;
        _loading = was;
    }

    /// <summary>The details panel, the project bar and its notice follow what is selected on the map.</summary>
    private void ShowSelection()
    {
        var choices = _tracker.Projects.List().Select(p => new Choice<long>(p.Id, p.Name)).Prepend(new Choice<long>(AllProjects, "All projects")).ToList();
        _projectBar.SetProjects(choices, Shown);
        if (Shown != _counted) CountNav();

        var item = _map.Details();
        _details.Visibility = item is null ? Visibility.Collapsed : Visibility.Visible;
        if (item is not null) _details.Display(item);
        if (Current is { } current) ShowBanner(current);
        else _projectBar.SetNotice(null);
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
        if (keys == ModifierKeys.Control && e.Key is >= Key.D1 and <= Key.D9 && e.Key - Key.D1 < _screens.Count) OpenScreen(_screens[e.Key - Key.D1]);
        else if (keys == ModifierKeys.Control && e.Key == Key.F) FocusSearch();
        else if (keys == ModifierKeys.None && e.Key == Key.F5) CheckNow(current);
        else return;
        e.Handled = true;
    }

    // ---- search ----

    private void FocusSearch()
    {
        if (_search.Children[0].Visibility != Visibility.Visible)
        {
            OpenSearch();
            return;
        }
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

    /// <summary>With All projects chosen, a tab that can show every project does so; the others show the selected project.</summary>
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
        _projectBar.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
        _tabBar.IsEnabled = any;
        ApplyPanels();
        _counted = long.MinValue; // the counts and the project's facts are read again
        ShowSelection();
        MarkNav();
        if (!any) return;
        if (_results.Visibility == Visibility.Visible) RunSearch();
        else ReloadTab();
    }

    /// <summary>The notice in the project bar: a missing folder, matches to confirm, or a warning about where the folder is.</summary>
    private void ShowBanner(Project p)
    {
        var pending = _tracker.Matches.Pending(p.Id).Select(m => (m.IsFolder, m.MissingId)).Distinct().Count();
        var warning = PathUtil.LocationWarning(p.RootPath);
        string text, action;
        if (_rootMissing.GetValueOrDefault(p.Id))
        {
            text = "Folder not found: " + p.RootPath + "\nNothing was changed. Reconnect the drive, or locate the folder.";
            action = "Locate folder…";
            _bannerAction = () => Locate(p);
        }
        else if (pending > 0)
        {
            text = $"{p.Name}: {pending} item(s) are waiting for you to confirm a match.";
            action = "Review matches";
            _bannerAction = () => ReviewMatches(p.Id);
        }
        else if (warning is not null && _map.Selected?.IsProject == true)
        {
            text = warning;
            action = "Check now";
            _bannerAction = () => CheckNow(p.Id);
        }
        else
        {
            _projectBar.SetNotice(null);
            return;
        }
        _projectBar.SetNotice(text, action, () => _bannerAction());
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

    /// <summary>
    /// The top bar, 68 px: the app on the left, the actions on the right, and the tabs in the middle of the window.
    /// The tabs move off the middle only when the sides need the room. Short of room, search becomes a button first
    /// (unless it is in use), then the tabs keep only the open one's name, then the app's name gives way to its mark.
    /// </summary>
    private sealed class TopBar : Panel
    {
        private const double Space = 16, WideSearch = 220, NarrowSearch = 38;
        private readonly FrameworkElement _left, _names, _right;
        private readonly TabBar _tabs;
        private readonly Func<bool> _searchActive;
        private readonly Action<bool> _showSearch;
        private bool _wide = true;
        private double _leftFull;

        public TopBar(FrameworkElement left, FrameworkElement names, TabBar tabs, UIElement right, Func<bool> searchActive, Action<bool> showSearch)
        {
            _left = left;
            _names = names;
            _tabs = tabs;
            _right = (FrameworkElement)right;
            _searchActive = searchActive;
            _showSearch = showSearch;
            Height = 68;
            Children.Add(_left);
            Children.Add(_tabs);
            Children.Add(_right);
        }

        protected override Size MeasureOverride(Size available)
        {
            var free = new Size(double.PositiveInfinity, available.Height);
            var width = available.Width;
            var unlimited = double.IsInfinity(width);

            // The tabs as they would like to be: every name, or below 1240 px only the open one's.
            _tabs.Measure(free);
            var tabs = _tabs.DesiredSize.Width;

            _left.Measure(free);
            if (_names.Visibility == Visibility.Visible) _leftFull = _left.DesiredSize.Width;
            _right.Measure(free);
            var right = _right.DesiredSize.Width;

            // Search keeps the capsule while the tabs can stay in the middle with it, or while it is in use.
            var rightWide = right + (_wide ? 0 : WideSearch - NarrowSearch);
            var wide = unlimited || 2 * Math.Max(_leftFull, rightWide) + tabs + 2 * Space <= width || _searchActive();
            if (wide != _wide)
            {
                _wide = wide;
                _showSearch(wide);
                _right.Measure(free);
                right = _right.DesiredSize.Width;
            }

            // Last, the app's name gives way, when even the shortest tabs would not fit beside it.
            var names = unlimited || _leftFull + right + _tabs.CompactWidth + 2 * Space <= width;
            if (names != (_names.Visibility == Visibility.Visible))
            {
                _names.Visibility = names ? Visibility.Visible : Visibility.Collapsed;
                _left.Measure(free);
            }
            var left = _left.DesiredSize.Width;

            var room = unlimited ? double.PositiveInfinity : Math.Max(0, width - left - right - 2 * Space);
            _tabs.Measure(new Size(room, available.Height));
            return new Size(unlimited ? left + right + _tabs.DesiredSize.Width + 2 * Space : width, Height);
        }

        protected override Size ArrangeOverride(Size size)
        {
            double Middle(UIElement e) => Math.Round((size.Height - e.DesiredSize.Height) / 2);
            var left = _left.DesiredSize;
            var right = _right.DesiredSize;
            var tabs = _tabs.DesiredSize;
            _left.Arrange(new Rect(0, Middle(_left), left.Width, left.Height));
            _right.Arrange(new Rect(Math.Max(0, size.Width - right.Width), Middle(_right), right.Width, right.Height));
            var x = Math.Round((size.Width - tabs.Width) / 2);
            x = Math.Min(x, size.Width - right.Width - Space - tabs.Width);
            x = Math.Max(x, left.Width + Space);
            _tabs.Arrange(new Rect(x, Middle(_tabs), tabs.Width, tabs.Height));
            return size;
        }
    }
}
