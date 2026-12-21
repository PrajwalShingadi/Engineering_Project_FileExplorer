using System.Windows.Documents;
using System.Windows.Input;

namespace ProjectFileTracker.Desktop;

/// <summary>
/// The task list, kept as simple as a to-do app: type a title and press Enter to add a task, tick its box when it is done,
/// click its status to change it, and press the play button to time the work. The panel on the right changes the selected
/// task in place: there is no separate edit window. With All projects in the project box the list holds every project's
/// tasks and the general tasks, which belong to no project, grouped by project first: each project under a heading with
/// its colour, code and counts, and the general tasks last.
/// A task that is not wanted is deleted; the deletion stays on the timeline and its logged time stays in the time log.
/// </summary>
public sealed class TasksView : DockPanel, IProjectView, IAllProjects, ISelects
{
    private const string ShowAllTasks = "All tasks", ShowOpen = "Open tasks", ShowDone = "Done", ShowImportant = "Important";
    private const string ByDue = "Due date", ByStatus = "Status", ByGroup = "Group", ByMilestone = "Milestone", ByNone = "No groups";
    private const string DoneGroup = "Done", CancelledGroup = "Cancelled";
    private const string Play = "\uE768", Stop = "\uE71A", Star = "\uE734", StarFilled = "\uE735", Cross = "\uE711";

    private readonly Session _session;
    private readonly TextBox _quick = new() { VerticalContentAlignment = VerticalAlignment.Center };
    private readonly DatePicker _quickDue = new() { Width = 124, Margin = new Thickness(8, 0, 0, 0), ToolTip = "Due date (optional)" };
    private readonly ComboBox _quickProject = new() { Width = 150, Margin = new Thickness(8, 0, 0, 0), ToolTip = "Where the new task goes" };
    private readonly ComboBox _show = new() { Width = 112, Margin = new Thickness(0, 0, 8, 0), ToolTip = "Which tasks to show" };
    private readonly ComboBox _groupBy = new() { Width = 116, ToolTip = "How the list is grouped" };
    private readonly TextBlock _scope = new() { FontSize = 20, FontFamily = Ui.Font("UiFont"), FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _counts = new() { FontSize = 12, FontFamily = Ui.Font("MonoFont"), Foreground = Ui.Colour("Muted"), TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 3, 0, 0) };
    private readonly StackPanel _list = new() { Focusable = true, Background = Brushes.Transparent };
    private readonly StackPanel _detail = new();
    private readonly NotesPanel _notes;
    private readonly Border _notesHost;
    private readonly Dictionary<long, Border> _rows = new();
    private readonly HashSet<string> _toggled = new(); // groups opened or closed by hand
    private readonly List<Run> _listClocks = new();    // where the running timer shows its time in the list
    private TextBlock? _detailClock;
    private List<ProjectTask> _all = new();
    private List<ProjectTask> _shown = new();
    private Dictionary<long, int> _minutes = new();
    private Dictionary<long, string> _projects = new();
    private Dictionary<long, (string Hue, int Order)> _places = new(); // each project's colour and place in the project list
    private Dictionary<long, (string Name, int Order)> _milestones = new();
    private TimeEntry? _running;
    private Project? _project; // null when every project is shown
    private bool _everything;
    private long? _selected;
    private long? _detailFor;
    private bool _reveal;
    private bool _loading;
    private bool _building;
    private TextBox? _titleBox;
    private TextBox? _descriptionBox;
    private ComboBox? _groupBox;
    private readonly List<Action> _unsaved = new(); // saves what was typed in the panel, before it is built again

    public TasksView(Session session)
    {
        _session = session;
        Margin = new Thickness(14);
        _notes = new NotesPanel(session);
        foreach (var s in new[] { ShowAllTasks, ShowOpen, ShowImportant, ShowDone }) _show.Items.Add(s);
        _show.SelectedIndex = 0;
        Grid.SetIsSharedSizeScope(_list, true);

        // The scope and the counts, then adding a task: a title and Enter.
        var head = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
        head.Children.Add(_scope);
        head.Children.Add(_counts);
        var add = Ui.Button("+  Add", QuickAdd, "Primary");
        add.Margin = new Thickness(8, 0, 0, 0);
        var adding = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        Ui.Dock(adding, add, System.Windows.Controls.Dock.Right);
        Ui.Dock(adding, _quickProject, System.Windows.Controls.Dock.Right);
        Ui.Dock(adding, _quickDue, System.Windows.Controls.Dock.Right);
        adding.Children.Add(Ui.Hinted(_quick, "Add a task: type its title and press Enter (Ctrl+N)"));

        var filters = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
        filters.Children.Add(new TextBlock { Text = "Show", Foreground = Ui.Colour("Muted"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
        filters.Children.Add(_show);
        filters.Children.Add(new TextBlock { Text = "Group by", Foreground = Ui.Colour("Muted"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 6, 0) });
        filters.Children.Add(_groupBy);

        var listPart = new DockPanel();
        Ui.Dock(listPart, head, System.Windows.Controls.Dock.Top);
        Ui.Dock(listPart, adding, System.Windows.Controls.Dock.Top);
        Ui.Dock(listPart, filters, System.Windows.Controls.Dock.Top);
        listPart.Children.Add(new ScrollViewer { Content = _list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false });

        // The selected task, changed in place, with its notes under it.
        var detail = new Grid();
        detail.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        detail.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        detail.Children.Add(new ScrollViewer { Content = _detail, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false });
        _notesHost = new Border
        {
            Child = _notes, Height = 230, BorderBrush = Ui.Colour("Line"), BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(0, 10, 0, 0), Margin = new Thickness(0, 8, 0, 0)
        };
        Grid.SetRow(_notesHost, 1);
        detail.Children.Add(_notesHost);
        Children.Add(Ui.Split(Ui.Card(listPart, 12), Ui.Card(detail, 14), 1.6, 1));

        _quick.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Ui.Try(QuickAdd); } };
        _show.SelectionChanged += (_, _) => { if (!_loading) Ui.Try(ShowList); };
        _groupBy.SelectionChanged += (_, _) => { if (!_loading) Ui.Try(ShowList); };
        _list.KeyDown += (_, e) => Ui.Try(() => { if (Press(e.Key)) e.Handled = true; });
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.N && Keyboard.Modifiers == ModifierKeys.Control) { e.Handled = true; _quick.Focus(); }
        };
        TimeActions.Tick += ShowClock;
    }

    public void Reload(Project project)
    {
        if (_everything || _project?.Id != project.Id) _toggled.Clear();
        _everything = false;
        _project = project;
        Load();
    }

    public void ReloadAll()
    {
        if (!_everything) _toggled.Clear();
        _everything = true;
        _project = null;
        Load();
    }

    public void Select(long id)
    {
        if (_all.All(x => x.Id != id)) return;
        if (!_rows.ContainsKey(id)) _show.SelectedItem = ShowAllTasks;
        _selected = id;
        _reveal = true;
        ShowList();
        _reveal = false;
        ShowDetail();
        if (_rows.TryGetValue(id, out var row)) row.BringIntoView();
    }

    /// <summary>Reads the tasks again. A task being typed into keeps its panel, so that nothing typed is lost.</summary>
    private void Load()
    {
        _loading = true;
        var t = _session.Tracker;
        var today = DateOnly.FromDateTime(DateTime.Today);
        var projects = t.Projects.List();
        _projects = projects.ToDictionary(p => p.Id, p => p.Name);
        _places = projects.Select((p, i) => (p.Id, i)).ToDictionary(x => x.Id, x => (ProjectHues.Key(x.i), x.i));
        _all = _everything ? t.Tasks.All() : t.Tasks.List(_project!.Id);
        _minutes = t.Time.MinutesByTask(_project?.Id, _everything);
        _running = t.Time.Running();
        _milestones = new();
        foreach (var p in _everything ? projects : projects.Where(p => p.Id == _project!.Id))
        {
            var order = 0;
            foreach (var m in t.Milestones.List(p.Id)) _milestones[m.Id] = (m.Name, order++);
        }
        if (_selected is { } s && _all.All(x => x.Id != s)) _selected = null;

        _scope.Text = _everything ? "All projects and general tasks" : _project!.Name;
        var open = _all.Where(x => x.IsOpen).ToList();
        _counts.Inlines.Clear();
        if (_all.Count == 0) _counts.Inlines.Add(new Run("No tasks yet."));
        else
            Counts(_counts, new (string?, string)[]
            {
                ($"{open.Count} open", "Muted"),
                (open.Count(x => x.IsOverdueOn(today)) is var late and > 0 ? $"{late} overdue" : null, "LateInk"),
                (open.Count(x => x.DueDate == today) is var now and > 0 ? $"{now} due today" : null, "WarnInk"),
                ($"{_all.Count(x => x.Status == WorkStatus.Done)} done", "Muted"),
                (_minutes.Values.Sum() is var minutes and > 0 ? TimeService.Hours(minutes) + " logged" : null, "Muted")
            });

        var ways = new[] { ByDue, ByStatus, ByGroup, ByMilestone, ByNone };
        var way = _groupBy.SelectedItem as string;
        if (!_groupBy.Items.Cast<string>().SequenceEqual(ways))
        {
            _groupBy.Items.Clear();
            foreach (var w in ways) _groupBy.Items.Add(w);
        }
        _groupBy.SelectedItem = way is not null && ways.Contains(way) ? way : ByDue;

        var places = new List<Choice<long?>> { new(null, "General task") };
        places.AddRange(projects.Select(p => new Choice<long?>(p.Id, p.Name)));
        var place = (_quickProject.SelectedItem as Choice<long?>)?.Value;
        _quickProject.Items.Clear();
        foreach (var c in places) _quickProject.Items.Add(c);
        _quickProject.SelectedItem = places.FirstOrDefault(c => c.Value == place) ?? places[0];
        _quickProject.Visibility = _everything ? Visibility.Visible : Visibility.Collapsed;
        _loading = false;

        ShowList();
        var typing = _detailFor == _selected && _selected is not null
            && (_titleBox?.IsKeyboardFocusWithin == true || _descriptionBox?.IsKeyboardFocusWithin == true || _groupBox?.IsKeyboardFocusWithin == true);
        if (!typing) ShowDetail();
    }

    // ---- the list ----

    private string Way => _groupBy.SelectedItem as string ?? ByDue;

    /// <summary>The group a task is in. Done tasks always gather at the end, closed, as in a to-do app.</summary>
    private (string Name, int Order) GroupOf(ProjectTask task, DateOnly today)
    {
        if (task.Status == WorkStatus.Done) return (DoneGroup, 1000);
        if (task.Status == WorkStatus.Cancelled) return (CancelledGroup, 1001);
        switch (Way)
        {
            case ByStatus:
                return (TaskService.Words(task.Status), Array.IndexOf(TaskService.Offered, task.Status));
            case ByGroup:
                return task.GroupName.Length == 0 ? ("No group", 999) : (task.GroupName, 0);
            case ByMilestone:
                return task.MilestoneId is { } m && _milestones.TryGetValue(m, out var ms) ? (ms.Name, ms.Order) : ("No milestone", 999);
            case ByNone:
                return ("", 0);
            default:
                var group = TaskService.GroupOf(task, today);
                return (group, Array.IndexOf(TaskService.Groups, group));
        }
    }

    /// <summary>Whether a group is closed. Done and cancelled tasks start closed; a click on a heading turns it over.</summary>
    private bool Closed(string key, string group) => _toggled.Contains(key) ^ group is DoneGroup or CancelledGroup;

    private void ShowList()
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var show = _show.SelectedItem as string ?? ShowAllTasks;
        var wanted = _all.Where(x => show switch
        {
            ShowOpen => x.IsOpen,
            ShowDone => !x.IsOpen,
            ShowImportant => x.Important,
            _ => true
        }).ToList();

        _list.Children.Clear();
        _rows.Clear();
        _listClocks.Clear();
        _shown = new();
        if (_everything)
        {
            // Every project, in the order of the project list, then the general tasks; each with its own groups inside.
            var projects = wanted.GroupBy(x => x.ProjectId)
                .OrderBy(g => g.Key is { } id ? _places.TryGetValue(id, out var place) ? place.Order : int.MaxValue - 1 : int.MaxValue);
            var first = true;
            foreach (var project in projects)
            {
                var scope = project.Key is { } id ? "Project " + id : "General";
                if (_reveal && _selected is { } s && project.Any(x => x.Id == s)) _toggled.Remove(scope);
                var closed = _toggled.Contains(scope);
                _list.Children.Add(ProjectHeading(project.Key, scope, closed, first, today));
                first = false;
                if (!closed) ShowGroups(project, scope, today);
            }
        }
        else ShowGroups(wanted, "", today);
        if (wanted.Count == 0)
            _list.Children.Add(Ui.Muted(_all.Count == 0 ? "No tasks yet. Type a title above and press Enter to add the first one."
                : "No tasks to show. Choose All tasks above to see every task.", 12.5));
        Mark();
    }

    /// <summary>The tasks in their groups (by due date, status, group or milestone), each group under a heading.</summary>
    private void ShowGroups(IEnumerable<ProjectTask> tasks, string scope, DateOnly today)
    {
        var groups = tasks.GroupBy(x => GroupOf(x, today))
            .OrderBy(g => g.Key.Order).ThenBy(g => g.Key.Name, StringComparer.CurrentCultureIgnoreCase);
        foreach (var group in groups)
        {
            var name = group.Key.Name;
            var key = scope + "|" + Way + "|" + name;
            if (_reveal && _selected is { } s && group.Any(x => x.Id == s) && Closed(key, name)) _toggled.Symmetric(key);
            var closed = Closed(key, name);
            if (name.Length > 0) _list.Children.Add(GroupHeading(key, name, group.Count(), closed, scope.Length > 0));
            if (closed) continue;
            foreach (var task in group)
            {
                var row = Row(task, today);
                _rows[task.Id] = row;
                _list.Children.Add(row);
                _shown.Add(task);
            }
        }
    }

    /// <summary>
    /// A project's heading in the list of all projects: its colour and code, its name, and its open and overdue tasks.
    /// A click hides or shows its tasks.
    /// </summary>
    private UIElement ProjectHeading(long? projectId, string scope, bool closed, bool first, DateOnly today)
    {
        var mine = _all.Where(x => x.ProjectId == projectId).ToList();
        var open = mine.Count(x => x.IsOpen);
        var overdue = mine.Count(x => x.IsOverdueOn(today));
        var name = projectId is { } id ? _projects.GetValueOrDefault(id, "Removed project") : "General tasks";
        var hue = projectId is { } p && _places.TryGetValue(p, out var place) ? place.Hue : "Faint";

        var counts = new TextBlock { FontFamily = Ui.Font("MonoFont"), FontSize = 11.5, Foreground = Ui.Colour("Muted"), VerticalAlignment = VerticalAlignment.Center };
        Counts(counts, new (string?, string)[]
        {
            ($"{open} open", "Muted"),
            (overdue > 0 ? $"{overdue} overdue" : null, "LateInk"),
            (open == 0 && mine.Count > 0 ? $"{mine.Count - open} closed" : null, "Faint")
        });
        var chevron = new TextBlock
        {
            Text = closed ? "▸" : "▾", Width = 16, FontSize = 12, Foreground = Ui.Colour("Muted"), VerticalAlignment = VerticalAlignment.Center
        };
        var swatch = new SquircleBorder
        {
            Width = 10, Height = 10, CornerRadius = new CornerRadius(3.6), Background = Ui.Colour(hue), VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 9, 0)
        };
        var code = new TextBlock
        {
            Text = projectId is null ? "–" : ProjectHues.Code(name), Width = 28, FontFamily = Ui.Font("MonoFont"), FontSize = 11.5,
            FontWeight = FontWeights.Medium, Foreground = Ui.Colour("Faint"), VerticalAlignment = VerticalAlignment.Center
        };
        var title = new TextBlock
        {
            Text = name, FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = Ui.Colour("Ink"), TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center
        };
        var line = new DockPanel();
        Ui.Dock(line, counts, System.Windows.Controls.Dock.Right);
        Ui.Dock(line, chevron, System.Windows.Controls.Dock.Left);
        Ui.Dock(line, swatch, System.Windows.Controls.Dock.Left);
        Ui.Dock(line, code, System.Windows.Controls.Dock.Left);
        line.Children.Add(title);
        var heading = new SquircleBorder
        {
            Child = line, CornerRadius = new CornerRadius(12), Padding = new Thickness(10, 9, 12, 9), Margin = new Thickness(0, first ? 0 : 16, 0, 4),
            Background = Ui.Colour("Sunk"), Cursor = Cursors.Hand,
            ToolTip = closed ? "Click to show the tasks of " + name : "Click to hide the tasks of " + name
        };
        System.Windows.Automation.AutomationProperties.SetName(heading, $"{name}: {open} open" + (overdue > 0 ? $", {overdue} overdue" : ""));
        heading.MouseEnter += (_, _) => heading.Background = Ui.Colour("Hover");
        heading.MouseLeave += (_, _) => heading.Background = Ui.Colour("Sunk");
        heading.MouseLeftButtonUp += (_, _) => Ui.Try(() =>
        {
            _toggled.Symmetric(scope);
            ShowList();
        });
        return heading;
    }

    private UIElement GroupHeading(string key, string group, int count, bool closed, bool inProject)
    {
        var (ink, _) = Glance.Colours(group == "Overdue" ? "Late" : group);
        var calm = group is DoneGroup or CancelledGroup or "Later" or "No due date" or "No group" or "No milestone" or "Not started" or "On hold";
        var text = new TextBlock
        {
            FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = calm || Way is ByGroup or ByMilestone ? Ui.Colour("Muted") : ink
        };
        text.Inlines.Add(new Run($"{(closed ? "▸" : "▾")}  {group}"));
        text.Inlines.Add(new Run($"   {count}") { FontFamily = Ui.Font("MonoFont"), FontWeight = FontWeights.Medium, Foreground = Ui.Colour("Faint") });
        var heading = new SquircleBorder
        {
            Child = text, Capsule = true, Padding = new Thickness(8, 4, 12, 4), Margin = new Thickness(inProject ? 4 : 0, 10, 0, 2),
            Background = Brushes.Transparent, HorizontalAlignment = HorizontalAlignment.Left, Cursor = Cursors.Hand,
            ToolTip = closed ? "Click to show these tasks" : "Click to hide these tasks"
        };
        heading.MouseEnter += (_, _) => heading.Background = Ui.Colour("Hover");
        heading.MouseLeave += (_, _) => heading.Background = Brushes.Transparent;
        heading.MouseLeftButtonUp += (_, _) => Ui.Try(() =>
        {
            _toggled.Symmetric(key);
            ShowList();
        });
        return heading;
    }

    /// <summary>Counts in a line, "7 open  ·  1 overdue", each in its colour. Parts that are null are left out.</summary>
    private static void Counts(TextBlock line, IEnumerable<(string? Text, string Key)> parts)
    {
        line.Inlines.Clear();
        foreach (var (text, key) in parts.Where(p => p.Text is not null))
        {
            if (line.Inlines.Count > 0) line.Inlines.Add(new Run("  ·  ") { Foreground = Ui.Colour("Faint") });
            line.Inlines.Add(new Run(text) { Foreground = Ui.Colour(key) });
        }
    }

    private Border Row(ProjectTask task, DateOnly today)
    {
        var open = task.IsOpen;
        var running = _running?.TaskId == task.Id;
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        foreach (var size in new[] { "Due", "Status", "Timer", "Star" })
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, SharedSizeGroup = size });

        var box = new CheckBox
        {
            IsChecked = task.Status == WorkStatus.Done, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0),
            ToolTip = task.Status == WorkStatus.Done ? "Mark as not done" : "Mark as done", Focusable = false
        };
        box.Click += (_, _) => Ui.Try(() => SetStatus(task.Id, task.Status == WorkStatus.Done ? WorkStatus.NotStarted : WorkStatus.Done));
        grid.Children.Add(box);

        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        words.Children.Add(new TextBlock
        {
            Text = task.Title, FontSize = 13.5, TextTrimming = TextTrimming.CharacterEllipsis,
            Foreground = open ? Ui.Colour("Ink") : Ui.Colour("Muted"), TextDecorations = open ? null : TextDecorations.Strikethrough
        });
        var about = Facts(task);
        if (about.Length > 0 || running)
        {
            var line = new TextBlock { FontSize = 11.5, Foreground = Ui.Colour("Muted"), TextTrimming = TextTrimming.CharacterEllipsis };
            if (running)
            {
                var clock = new Run(TimeActions.Elapsed(_running!)) { Foreground = Ui.Colour("Accent"), FontWeight = FontWeights.SemiBold, FontFamily = Ui.Font("MonoFont") };
                line.Inlines.Add(new Run("● ") { Foreground = Ui.Colour("Accent") });
                line.Inlines.Add(clock);
                if (about.Length > 0) line.Inlines.Add(new Run("  ·  " + about));
                _listClocks.Add(clock);
            }
            else line.Text = about;
            words.Children.Add(line);
        }
        Grid.SetColumn(words, 1);
        grid.Children.Add(words);

        if (task.DueDate is not null)
        {
            var group = TaskService.GroupOf(task, today);
            var due = Glance.Chip(TaskService.When(task, today), !open ? "Closed" : group == "Overdue" ? "Late" : group);
            due.Margin = new Thickness(8, 0, 0, 0);
            Grid.SetColumn(due, 2);
            grid.Children.Add(due);
        }

        var status = StatusChip(task);
        status.Margin = new Thickness(8, 0, 0, 0);
        Grid.SetColumn(status, 3);
        grid.Children.Add(status);

        var timer = Ui.IconButton(running ? Stop : Play, running ? "Stop the timer" : "Start the timer: logs the time spent on this task",
            () => { if (running) TimeActions.Stop(_session); else StartTimer(task.Id); });
        timer.Width = timer.Height = 30;
        timer.Margin = new Thickness(6, 0, 0, 0);
        if (running) timer.Foreground = Ui.Colour("Accent");
        timer.Visibility = open ? Visibility.Visible : Visibility.Hidden;
        Grid.SetColumn(timer, 4);
        grid.Children.Add(timer);

        var star = Ui.IconButton(task.Important ? StarFilled : Star, task.Important ? "Important. Click to remove the star." : "Mark as important",
            () => Change(() => _session.Tracker.Tasks.SetImportant(task.Id, !task.Important), task.Id));
        star.Width = star.Height = 30;
        star.Foreground = task.Important ? Ui.Colour("Soon") : Ui.Colour("Faint");
        Grid.SetColumn(star, 5);
        grid.Children.Add(star);

        // A hairline under each row; the row under the mouse or chosen lights up as a squircle inside it.
        var face = new SquircleBorder
        {
            Child = grid, Padding = new Thickness(10, 6, 6, 6), CornerRadius = new CornerRadius(12), Background = Brushes.Transparent
        };
        var row = new Border
        {
            Child = face, Padding = new Thickness(0, 2, 0, 2), Background = Brushes.Transparent, Cursor = Cursors.Hand, Tag = task.Id,
            BorderBrush = Ui.Colour("LineSoft"), BorderThickness = new Thickness(0, 0, 0, 1),
            ToolTip = task.Description.Length > 0 ? task.Description : null
        };
        row.MouseLeftButtonDown += (_, e) =>
        {
            if (Ui.Within<Button>(e.OriginalSource) is not null || Ui.Within<CheckBox>(e.OriginalSource) is not null) return;
            Ui.Try(() => Choose(task.Id));
            _list.Focus();
            if (e.ClickCount == 2) { _titleBox?.Focus(); _titleBox?.SelectAll(); }
        };
        row.MouseRightButtonDown += (_, _) => Ui.Try(() => Choose(task.Id));
        row.MouseEnter += (_, _) => { if (_selected != task.Id) face.Background = Ui.Colour("Hover"); };
        row.MouseLeave += (_, _) => { if (_selected != task.Id) face.Background = Brushes.Transparent; };
        row.ContextMenu = Ui.Menu();
        row.ContextMenuOpening += (_, _) => Ui.Try(() => FillMenu(row.ContextMenu, task.Id));
        return row;
    }

    /// <summary>The small line under a task's title: its group, milestone and the time logged on it. With All projects the
    /// project is the heading above it.</summary>
    private string Facts(ProjectTask task)
    {
        var parts = new List<string>();
        if (task.GroupName.Length > 0 && Way != ByGroup) parts.Add(task.GroupName);
        if (task.MilestoneId is { } m && Way != ByMilestone && _milestones.TryGetValue(m, out var ms)) parts.Add(ms.Name);
        if (_minutes.TryGetValue(task.Id, out var minutes) && minutes > 0) parts.Add(TimeService.Hours(minutes) + " logged");
        return string.Join("  ·  ", parts);
    }

    /// <summary>The status as a chip. One click opens the statuses to choose from.</summary>
    private FrameworkElement StatusChip(ProjectTask task)
    {
        var chip = Glance.Chip(TaskService.Words(task.Status) + "  ▾", TaskService.Words(task.Status));
        chip.Cursor = Cursors.Hand;
        chip.ToolTip = "Change the status";
        chip.MouseLeftButtonDown += (_, e) => e.Handled = true;
        chip.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            Ui.Try(() =>
            {
                Choose(task.Id);
                var menu = Ui.Menu();
                foreach (var s in TaskService.Offered)
                    Ui.Entry(menu, (s == task.Status ? "✓  " : "      ") + TaskService.Words(s), () => SetStatus(task.Id, s));
                menu.PlacementTarget = chip;
                menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
                menu.IsOpen = true;
            });
        };
        return chip;
    }

    private void FillMenu(ContextMenu menu, long id)
    {
        menu.Items.Clear();
        var task = _session.Tracker.Tasks.Get(id);
        foreach (var s in TaskService.Offered)
            Ui.Entry(menu, TaskService.Words(s), () => SetStatus(id, s), s == WorkStatus.Done ? "Space" : "", task.Status != s);
        Ui.Line(menu);
        if (_running?.TaskId == id) Ui.Entry(menu, "Stop the timer", () => TimeActions.Stop(_session));
        else Ui.Entry(menu, "Start the timer", () => StartTimer(id), "", task.IsOpen);
        Ui.Entry(menu, "Log time…", () => TimeActions.Log(_session, id, task.ProjectId));
        Ui.Entry(menu, task.Important ? "Remove the star" : "Mark as important",
            () => Change(() => _session.Tracker.Tasks.SetImportant(id, !task.Important), id));
        Ui.Line(menu);
        Ui.Entry(menu, "View history", () => _session.ShowHistory(TargetType.Task, id, task.Title));
        Ui.Entry(menu, "Delete task…", () => Delete(id), "Del");
    }

    private void Choose(long? id)
    {
        if (_selected == id && _detailFor == id) return;
        _selected = id;
        Mark();
        ShowDetail();
        if (id is { } i && _rows.TryGetValue(i, out var row)) row.BringIntoView();
    }

    private void Mark()
    {
        foreach (var (id, row) in _rows)
            if (row.Child is SquircleBorder face) face.Background = id == _selected ? Ui.Colour("Chosen") : Brushes.Transparent;
    }

    /// <summary>Up and Down move through the list, Space ticks a task off, Enter edits its title, Delete deletes it.</summary>
    private bool Press(Key key)
    {
        var at = _selected is { } id ? _shown.FindIndex(x => x.Id == id) : -1;
        switch (key)
        {
            case Key.Down when _shown.Count > 0:
                Choose(_shown[Math.Min(at + 1, _shown.Count - 1)].Id);
                return true;
            case Key.Up when _shown.Count > 0:
                Choose(_shown[Math.Max(at - 1, 0)].Id);
                return true;
            case Key.Space when at >= 0:
                SetStatus(_shown[at].Id, _shown[at].Status == WorkStatus.Done ? WorkStatus.NotStarted : WorkStatus.Done);
                return true;
            case Key.Enter when at >= 0:
                _titleBox?.Focus();
                _titleBox?.SelectAll();
                return true;
            case Key.Delete when at >= 0:
                Delete(_shown[at].Id);
                return true;
        }
        return false;
    }

    private void ShowClock()
    {
        if (_running is null) return;
        var text = TimeActions.Elapsed(_running);
        foreach (var run in _listClocks) run.Text = text;
        if (_detailClock is not null) _detailClock.Text = text;
    }

    // ---- the selected task, changed in place ----

    private void ShowDetail()
    {
        // Typing in the panel and then clicking another task keeps what was typed.
        var unsaved = _unsaved.ToList();
        _unsaved.Clear();
        if (_detailFor is { } before && _session.Tracker.Tasks.Exists(before))
            foreach (var save in unsaved) Ui.Try(save);
        _building = true;
        _detail.Children.Clear();
        _detailClock = null;
        _titleBox = _descriptionBox = null;
        _groupBox = null;
        _detailFor = _selected;
        try
        {
            if (_selected is not { } id)
            {
                _detail.Children.Add(Ui.Text("No task selected", true, 15));
                _detail.Children.Add(Ui.Muted("Click a task to see it here and change it. Tick its box when it is done. " +
                                              "Press the play button to time your work: the time is logged when you stop.", 12.5));
                _notes.Clear("Task notes");
                _notesHost.Visibility = Visibility.Collapsed;
                return;
            }
            var t = _session.Tracker;
            var task = t.Tasks.Get(id);
            var where = task.ProjectId is { } p ? "In " + _projects.GetValueOrDefault(p, "a removed project") : "General task, in no project";
            var place = new DockPanel { Margin = new Thickness(0, 0, 0, 2) };
            var hue = task.ProjectId is { } q && _places.TryGetValue(q, out var at) ? at.Hue : "Faint";
            Ui.Dock(place, new SquircleBorder
            {
                Width = 9, Height = 9, CornerRadius = new CornerRadius(3.4), Background = Ui.Colour(hue), VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0)
            }, System.Windows.Controls.Dock.Left);
            place.Children.Add(Ui.Muted(where, 11.5));
            _detail.Children.Add(place);
            _detail.Children.Add(TitleLine(task));
            _detail.Children.Add(StatusLine(task));
            _detail.Children.Add(TimeBox(task));
            _detail.Children.Add(Fields(task));
            _detail.Children.Add(Description(task));
            if (task.ProjectId is not null) _detail.Children.Add(LinkedFiles(task));

            var dates = new List<string> { "Added " + Time.Show(task.RecordedAtUtc) };
            if (task.StartedUtc is { } started) dates.Add("started " + Time.Show(started));
            if (task.CompletedUtc is { } done && task.Status == WorkStatus.Done) dates.Add("done " + Time.Show(done));
            var footer = Ui.Muted(string.Join("  ·  ", dates), 11);
            footer.Margin = new Thickness(0, 6, 0, 4);
            _detail.Children.Add(footer);
            var history = Ui.Button("View history", () => _session.ShowHistory(TargetType.Task, id, task.Title), "Quiet");
            history.Margin = new Thickness(-9, 0, 4, 0);
            var delete = Ui.Button("Delete task…", () => Delete(id), "Quiet");
            delete.Foreground = Glance.LateInk;
            delete.Margin = new Thickness(0);
            _detail.Children.Add(Ui.Bar(history, delete));

            if (task.ProjectId is { } project)
            {
                _notes.SetTarget(project, TargetType.Task, id, "Task notes");
                _notesHost.Visibility = Visibility.Visible;
            }
            else
            {
                _notes.Clear("Task notes");
                _notesHost.Visibility = Visibility.Collapsed;
                _detail.Children.Add(Ui.Muted("Notes are kept for project tasks. Use the description for a general task.", 11.5));
            }
        }
        finally { _building = false; }
    }

    private UIElement TitleLine(ProjectTask task)
    {
        var box = new TextBox
        {
            Text = task.Title, FontSize = 20, FontFamily = Ui.Font("UiFont"), FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap,
            BorderBrush = Brushes.Transparent, Background = Brushes.Transparent, Padding = new Thickness(4), Margin = new Thickness(-5, 2, 0, 6),
            ToolTip = "Click to change the title"
        };
        var saved = task.Title;
        void Save()
        {
            if (box.Text.Trim() == saved || box.Text.Trim().Length == 0) { box.Text = saved; return; }
            Change(() => _session.Tracker.Tasks.SetTitle(task.Id, box.Text), task.Id);
            saved = box.Text.Trim();
        }
        box.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { e.Handled = true; _list.Focus(); }
            else if (e.Key == Key.Escape) { e.Handled = true; box.Text = saved; _list.Focus(); }
        };
        box.LostKeyboardFocus += (_, _) => Ui.Try(Save);
        _unsaved.Add(Save);
        _titleBox = box;
        return box;
    }

    /// <summary>The statuses side by side: one click changes it.</summary>
    private UIElement StatusLine(ProjectTask task)
    {
        var segments = new WrapPanel();
        var statuses = TaskService.Offered.ToList();
        if (task.Status == WorkStatus.Cancelled) statuses.Add(WorkStatus.Cancelled);
        foreach (var s in statuses)
        {
            var button = new RadioButton
            {
                // "Waiting" alone keeps the five on one line in the details panel; the tooltip has the full words.
                Content = s == WorkStatus.Waiting ? "Waiting" : TaskService.Words(s), ToolTip = TaskService.Words(s),
                Style = Ui.Look("Segment"), GroupName = "TaskStatus", IsChecked = task.Status == s, FontSize = 12
            };
            var status = s;
            button.Checked += (_, _) => { if (!_building) Ui.Try(() => SetStatus(task.Id, status)); };
            segments.Children.Add(button);
        }
        var groove = Ui.Track(segments);
        groove.Margin = new Thickness(0, 0, 0, 10);
        groove.HorizontalAlignment = HorizontalAlignment.Left;
        return groove;
    }

    /// <summary>The timer, time entered by hand, and what has been logged so far.</summary>
    private UIElement TimeBox(ProjectTask task)
    {
        var t = _session.Tracker;
        var body = new StackPanel();
        var top = new WrapPanel();
        if (_running?.TaskId == task.Id)
        {
            _detailClock = new TextBlock
            {
                Text = TimeActions.Elapsed(_running), FontSize = 24, FontFamily = Ui.Font("MonoFont"), FontWeight = FontWeights.SemiBold, Foreground = Ui.Colour("Accent"),
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 8)
            };
            top.Children.Add(_detailClock);
            top.Children.Add(Ui.Button("■  Stop", () => TimeActions.Stop(_session), "Primary"));
        }
        else
        {
            var start = Ui.Button("▶  Start timer", () => StartTimer(task.Id), "Primary");
            start.IsEnabled = task.IsOpen;
            start.ToolTip = task.IsOpen ? "Times your work on this task. Starting it sets the task in progress." : "Reopen the task to time more work.";
            top.Children.Add(start);
        }
        top.Children.Add(Ui.Button("Log time…", () => TimeActions.Log(_session, task.Id, task.ProjectId)));
        body.Children.Add(top);

        var entries = t.Time.OfTask(task.Id);
        var now = DateTime.UtcNow;
        var total = entries.Sum(e => e.MinutesAt(now));
        body.Children.Add(new TextBlock
        {
            Text = entries.Count == 0 ? "No time logged yet." : $"{TimeService.Hours(total)} logged in {Glance.Count(entries.Count, "entry", "entries")}",
            FontSize = 12, FontWeight = entries.Count == 0 ? FontWeights.Normal : FontWeights.SemiBold,
            Foreground = entries.Count == 0 ? Ui.Colour("Muted") : Ui.Colour("Ink")
        });
        foreach (var e in entries.Take(6))
        {
            var line = new DockPanel { Margin = new Thickness(0, 2, 0, 0) };
            if (!e.Running)
            {
                var entry = e;
                var remove = Ui.IconButton(Cross, "Delete this entry", () => TimeActions.DeleteEntry(_session, entry));
                remove.Width = remove.Height = 22;
                remove.FontSize = 10;
                remove.Foreground = Ui.Colour("Faint");
                Ui.Dock(line, remove, System.Windows.Controls.Dock.Right);
            }
            var how = e.StartUtc is { } s ? $"{s.ToLocalTime():HH:mm} to {(e.EndUtc is { } end ? end.ToLocalTime().ToString("HH:mm") : "now")}" : "entered by hand";
            var text = $"{Time.Show(e.WorkDate)}    {(e.Running ? "running" : TimeService.Hours(e.Minutes ?? 0))}    {how}" + (e.Note.Length > 0 ? "    " + e.Note : "");
            line.Children.Add(new TextBlock
            {
                Text = text, FontSize = 11.5, FontFamily = Ui.Font("MonoFont"), Foreground = Ui.Colour("Muted"), TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center, ToolTip = text
            });
            body.Children.Add(line);
        }
        if (entries.Count > 6) body.Children.Add(Ui.Muted($"and {entries.Count - 6} older entries", 11.5));
        return new SquircleBorder
        {
            Child = body, Background = Ui.Colour("Sunk"), CornerRadius = new CornerRadius(14), Padding = new Thickness(14, 12, 14, 12),
            Margin = new Thickness(0, 0, 0, 12)
        };
    }

    private UIElement Fields(ProjectTask task)
    {
        var t = _session.Tracker;
        var grid = new Grid { Margin = new Thickness(0, 0, 0, 4) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(84) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        void Add(string label, FrameworkElement control)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var text = new TextBlock { Text = label, Foreground = Ui.Colour("Muted"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 8) };
            control.Margin = new Thickness(0, 0, 0, 8);
            Grid.SetRow(text, grid.RowDefinitions.Count - 1);
            Grid.SetRow(control, grid.RowDefinitions.Count - 1);
            Grid.SetColumn(control, 1);
            grid.Children.Add(text);
            grid.Children.Add(control);
        }

        var due = new DatePicker { SelectedDate = task.DueDate?.ToDateTime(TimeOnly.MinValue), HorizontalAlignment = HorizontalAlignment.Left, Width = 150 };
        due.SelectedDateChanged += (_, _) =>
        {
            if (_building || Ui.Date(due) == task.DueDate) return;
            Ui.Try(() => Change(() => t.Tasks.SetDue(task.Id, Ui.Date(due)), task.Id));
        };
        Add("Due date", due);

        var group = new ComboBox { IsEditable = true, ToolTip = "Any name, such as Site, Drawings or Admin. Leave it empty for none." };
        foreach (var g in t.Tasks.GroupNames(task.ProjectId)) group.Items.Add(g);
        group.Text = task.GroupName;
        var saved = task.GroupName;
        void SaveGroup()
        {
            if (_building || group.Text.Trim() == saved) return;
            Change(() => t.Tasks.SetGroup(task.Id, group.Text), task.Id);
            saved = group.Text.Trim();
        }
        group.LostKeyboardFocus += (_, _) => { if (!group.IsKeyboardFocusWithin) Ui.Try(SaveGroup); };
        group.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; _list.Focus(); } };
        group.DropDownClosed += (_, _) => Ui.Try(SaveGroup);
        _groupBox = group;
        _unsaved.Add(SaveGroup);
        Add("Group", group);

        if (task.ProjectId is { } project)
        {
            var milestone = new ComboBox { ToolTip = "A task in a milestone counts toward the project's progress." };
            milestone.Items.Add(new Choice<long?>(null, "No milestone"));
            foreach (var m in t.Milestones.List(project)) milestone.Items.Add(new Choice<long?>(m.Id, $"{m.Name} ({m.Percent}%)"));
            milestone.SelectedItem = milestone.Items.Cast<Choice<long?>>().FirstOrDefault(c => c.Value == task.MilestoneId);
            milestone.SelectionChanged += (_, _) =>
            {
                if (_building || milestone.SelectedItem is not Choice<long?> c || c.Value == task.MilestoneId) return;
                Ui.Try(() => Change(() => t.Tasks.SetMilestone(task.Id, c.Value), task.Id));
            };
            Add("Milestone", milestone);
        }
        return grid;
    }

    private UIElement Description(ProjectTask task)
    {
        var box = new TextBox
        {
            Text = task.Description, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 64, MaxHeight = 160,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        var saved = task.Description;
        void Save()
        {
            if (box.Text.Trim() == saved) return;
            Change(() => _session.Tracker.Tasks.SetDescription(task.Id, box.Text), task.Id);
            saved = box.Text.Trim();
        }
        box.LostKeyboardFocus += (_, _) => Ui.Try(Save);
        _unsaved.Add(Save);
        _descriptionBox = box;
        var holder = Ui.Hinted(box, "Add a description");
        holder.Margin = new Thickness(0, 0, 0, 8);
        return holder;
    }

    private UIElement LinkedFiles(ProjectTask task)
    {
        var t = _session.Tracker;
        var panel = new StackPanel { Margin = new Thickness(0, 0, 0, 4) };
        var head = new DockPanel();
        var link = Ui.Button("Link files…", () => LinkFiles(task.Id), "Quiet");
        link.Margin = new Thickness(0);
        Ui.Dock(head, link, System.Windows.Controls.Dock.Right);
        head.Children.Add(new TextBlock { Text = "Linked files", Foreground = Ui.Colour("Muted"), VerticalAlignment = VerticalAlignment.Center });
        panel.Children.Add(head);
        var files = t.Tasks.LinkedFiles(task.Id);
        if (files.Count == 0) panel.Children.Add(Ui.Muted("None. Link the drawings or documents this task is about.", 11.5));
        foreach (var fileId in files)
        {
            var f = t.Files.File(fileId);
            var line = new TextBlock
            {
                Text = f.FileName + (f.Status == ItemStatus.Missing ? " (Missing)" : ""), FontSize = 12.5, Cursor = Cursors.Hand,
                Foreground = f.Status == ItemStatus.Missing ? Ui.Colour("Muted") : Ui.Colour("Ink"), TextTrimming = TextTrimming.CharacterEllipsis,
                ToolTip = "Open " + f.CurrentPath, Margin = new Thickness(0, 1, 0, 1)
            };
            line.MouseLeftButtonUp += (_, _) => Ui.Try(() => Ui.Open(f.CurrentPath));
            panel.Children.Add(line);
        }
        return panel;
    }

    private void LinkFiles(long id)
    {
        var t = _session.Tracker;
        var task = t.Tasks.Get(id);
        var project = t.Projects.Get(task.ProjectId ?? throw new InvalidOperationException("Only a project's task can link files."));
        var dialog = new FormDialog("Link files", 560);
        var files = dialog.AddMultiChoice("Files of this project (click to select)", t.Files.Files(project.Id)
            .Select(f => new Choice<long>(f.Id, Path.GetRelativePath(project.RootPath, f.CurrentPath))), t.Tasks.LinkedFiles(id));
        if (dialog.Run(() => t.Tasks.SetFileLinks(id, files.SelectedItems.Cast<Choice<long>>().Select(c => c.Value).ToList())))
            Changed(id);
    }

    // ---- changes ----

    /// <summary>Saves a change, then reads everything again once the click or key that made it is over.</summary>
    private void Change(Action change, long id)
    {
        change();
        Changed(id);
    }

    /// <summary>The selection stays as it is: a change saved when the user clicked another task must not pull it back.</summary>
    private void Changed(long id)
    {
        if (!_session.Tracker.Tasks.Exists(id) && _selected == id) _selected = null;
        Dispatcher.BeginInvoke(new Action(() => Ui.Try(_session.Refresh)));
    }

    private void QuickAdd()
    {
        var title = _quick.Text.Trim();
        if (title.Length == 0) { _quick.Focus(); return; }
        var project = _everything ? (_quickProject.SelectedItem as Choice<long?>)?.Value : _project?.Id;
        var task = _session.Tracker.Tasks.Create(project, title, "", Ui.Date(_quickDue), WorkStatus.NotStarted, null);
        _quick.Text = "";
        _quickDue.SelectedDate = null;
        _selected = task.Id;
        if (_show.SelectedItem as string is ShowDone or ShowImportant) _show.SelectedItem = ShowAllTasks;
        _session.Refresh();
        _quick.Focus();
    }

    private void SetStatus(long id, WorkStatus status)
    {
        _session.Tracker.Tasks.SetStatus(id, status);
        Changed(id);
    }

    private void StartTimer(long id)
    {
        _selected = id;
        TimeActions.Start(_session, id);
    }

    private void Delete(long id)
    {
        var t = _session.Tracker;
        var task = t.Tasks.Get(id);
        var logged = t.Time.OfTask(id).Sum(e => e.MinutesAt(DateTime.UtcNow));
        if (!Ui.Ask($"Delete the task \"{task.Title}\"?\n\nIt is removed from the list for good. The deletion stays on the timeline" +
                    (logged > 0 ? $", and the {TimeService.Hours(logged)} logged on it stay in the time log." : ".")))
            return;
        var at = _shown.FindIndex(x => x.Id == id);
        t.Tasks.Delete(id);
        var next = _shown.Where(x => x.Id != id).ToList();
        _selected = next.Count == 0 ? null : next[Math.Clamp(at, 0, next.Count - 1)].Id;
        _session.Refresh();
    }
}

internal static class SetExtensions
{
    /// <summary>Adds the item if it is missing, removes it if it is there.</summary>
    public static void Symmetric(this HashSet<string> set, string item)
    {
        if (!set.Remove(item)) set.Add(item);
    }
}
