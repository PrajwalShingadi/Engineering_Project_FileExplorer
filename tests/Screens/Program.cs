// Opens the screens on real Windows with made-up data, saves a picture of each and fails on any error.
// Run with:  dotnet run --project tests/Screens -- screens
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ProjectFileTracker.Core;
using ProjectFileTracker.Core.Services;
using ProjectFileTracker.Desktop;

public static class Program
{
    private static readonly List<string> Problems = new();
    private static readonly List<string> BindingWarnings = new();
    private static string _output = "";

    [STAThread]
    public static int Main(string[] args)
    {
        _output = Path.GetFullPath(args.Length > 0 ? args[0] : "screens");
        Directory.CreateDirectory(_output);

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        // The app runs inside Application.Run, where work that waits comes back to the window's thread. Do the same here.
        System.Threading.SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(app.Dispatcher));
        app.Resources = (ResourceDictionary)Application.LoadComponent(
            new Uri("/ProjectFileTracker;component/Theme.xaml", UriKind.Relative));
        // Light to start with, whatever this PC is set to, so that the pictures can be compared from run to run.
        Themes.Start(ThemeChoice.Light);
        app.DispatcherUnhandledException += (_, e) => { Problems.Add(e.Exception.ToString()); e.Handled = true; };
        Ui.ErrorHook = e => Problems.Add(e.ToString());
        PresentationTraceSources.Refresh();
        PresentationTraceSources.DataBindingSource.Listeners.Add(new Collector());
        PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Error;

        var work = Path.Combine(Path.GetTempPath(), "pft-screens-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            if (args.Length > 1 && args[1] == "freeze") Freeze.Run(app, work, Problems);
            else if (args.Length > 1 && args[1] == "showcase") Showcase.Run(work, _output);
            else if (args.Length > 1 && args[1] == "film") Film.Run(work, _output);
            else
            {
                Watchdog();
                Run(app, work);
            }
        }
        catch (Exception e) { Problems.Add(e.ToString()); }

        foreach (var warning in BindingWarnings.Distinct().Take(20)) Console.WriteLine("BINDING  " + warning);
        foreach (var problem in Problems) Console.WriteLine("PROBLEM  " + problem);
        Console.WriteLine(Problems.Count == 0 ? "All screens opened without errors." : $"{Problems.Count} problem(s).");
        return Problems.Count == 0 ? 0 : 1;
    }

    private static void Run(Application app, string work)
    {
        using var tracker = new Tracker(Path.Combine(work, "db", "tracker.db"));
        var (project, template) = Sample(tracker, work);
        using var watch = new WatchService(tracker);
        var window = new MainWindow(tracker, watch, null);
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = window.Top = 0;
        window.Width = 1360;
        window.Height = 820;
        window.Show();
        Pump(2500);

        var register = tracker.Files.Files(project.Id).First(f => f.FileName == "Correspondence register.xlsx");
        var emails = tracker.Files.Folders(project.Id).First(f => f.Name == "Emails");
        var file = new MapKey(project.Id, TargetType.File, register.Id);
        var map = Find<MapView>(window).First();
        var canvas = Find<MapCanvas>(window).First();

        Save(window, "01 map");
        CheckMap(tracker, canvas, "at start");
        map.Select(file);
        Save(window, "02 map with a file selected");
        InSight(canvas, "selected file");
        Find<RadioButton>(window).First(r => r.Content as string == "History").IsChecked = true;
        Save(window, "03 file history");
        Find<RadioButton>(window).First(r => r.Content?.ToString()?.StartsWith("Notes") == true).IsChecked = true;
        map.Select(new MapKey(project.Id, TargetType.Folder, emails.Id));

        Call(map, "FillMenu");
        canvas.ContextMenu!.PlacementTarget = canvas;
        canvas.ContextMenu.IsOpen = true;
        Pump();
        SaveElement(canvas.ContextMenu, "04 right-click menu", Brushes.White);
        canvas.ContextMenu.IsOpen = false;

        // At first only the selected project is on the map; "All projects" in the project bar's list shows every one.
        var other = tracker.Projects.List().First(p => p.Id != project.Id);
        if (canvas.Map.Nodes.Count(n => n.Branch.IsProject) != 1) Problems.Add("Only the selected project should be on the map.");
        var box = Field<ProjectBar>(window, "_projectBar");
        if (box.Projects.FirstOrDefault()?.Text != "All projects") Problems.Add("The project list does not start with All projects.");
        box.OpenList();
        Pump();
        if (Field<Button>(box, "_chevron").ContextMenu is not { IsOpen: true } list) Problems.Add("The project list did not open.");
        else
        {
            SaveElement(list, "04 project list", Brushes.White);
            list.IsOpen = false;
        }
        box.Choose(box.Projects.First(c => c.Text == "All projects").Value);
        Pump();
        if (canvas.Map.Nodes.Count(n => n.Branch.IsProject) != 2) Problems.Add("All projects should show every project on the map.");
        Save(window, "04a all projects");

        // Only projects open and close: by clicking a closed one, and by clicking the selected open one.
        int At(long id) => canvas.Map.IndexOf(new MapKey(id, TargetType.Project, id));
        void Expect(bool open, long id, string after)
        {
            Pump(200);
            if (canvas.Map.Nodes[At(id)].Branch.Open != open) Problems.Add($"The project should be {(open ? "open" : "closed")} {after}.");
        }
        Expect(false, other.Id, "at start");
        Call(map, "Click", At(other.Id), 1, false);
        Expect(true, other.Id, "after clicking it");
        Call(map, "Click", At(other.Id), 2, false);
        Expect(true, other.Id, "after the second half of a double click");
        Call(map, "Click", At(other.Id), 1, false);
        Expect(false, other.Id, "after clicking it again");
        Call(map, "Click", At(project.Id), 1, false);
        Expect(true, project.Id, "after only selecting it");
        Call(map, "Click", At(project.Id), 1, true);
        Expect(false, project.Id, "after clicking its arrow");
        Save(window, "04b all projects closed");
        Call(map, "Press", Key.Space, ModifierKeys.None);
        Expect(true, project.Id, "after the space bar");
        foreach (var key in new[] { Key.Right, Key.Down, Key.Down, Key.Right, Key.Left, Key.Up })
            Call(map, "Press", key, ModifierKeys.None);
        Pump();
        InSight(canvas, "after the arrow keys");
        CheckMap(tracker, canvas, "after opening and closing");
        box.Choose(project.Id);
        Pump();
        if (canvas.Map.Nodes.Count(n => n.Branch.IsProject) != 1 || map.ProjectId != project.Id)
            Problems.Add("Choosing a project in the list should show it alone.");

        map.Select(file);
        Call(map, "Zoom", 0.6, new Point(300, 200));
        Save(window, "04c zoomed out");
        Call(map, "Zoom", 1.0, new Point());

        var tabs = Field<TabControl>(window, "_tabs");
        var names = new[] { "05 overview", "06 emails", "07 tasks", "08 progress", "09 timesheet", "09b timeline" };
        for (var i = 0; i < names.Length; i++)
        {
            tabs.SelectedIndex = i + 1;
            Pump();
            if (Field<TabBar>(window, "_tabBar").SelectedIndex != i + 1) Problems.Add($"The tab bar does not mark the open screen ({names[i]}).");
            if (i == 1 && ((TabItem)tabs.SelectedItem).Tag is EmailsView mailsView) CheckMails(app, window, tracker, project, mailsView);
            if (i == 2 && ((TabItem)tabs.SelectedItem).Tag is TasksView tasksView) tasksView.Select(tracker.Tasks.List(project.Id).First().Id);
            if (i == 3 && ((TabItem)tabs.SelectedItem).Tag is ProgressView progressView) progressView.Select(tracker.Milestones.List(project.Id).First().Id);
            Pump();
            Save(window, names[i]);
            if (i == 2) SaveCalendar(app, window, "07b calendar of a date box");
        }

        tabs.SelectedIndex = 3;
        Pump();
        Dialog(app, window, "10 log time window", () => TimeActions.Log(Field<Session>(window, "_session"), tracker.Tasks.List(project.Id).First().Id, project.Id));

        Field<TextBox>(window, "_query").Text = "cable";
        Call(window, "RunSearch");
        Pump();
        if (Field<TabBar>(window, "_tabBar").SelectedIndex != -1) Problems.Add("The tab bar still marks a screen while search results are shown.");
        Save(window, "11 search");
        var scope = Field<ComboBox>(window, "_scope");
        scope.IsDropDownOpen = true;
        Pump();
        scope.IsDropDownOpen = false;
        foreach (var hit in tracker.Search.Search("cable").Hits)
        {
            Call(window, "Reveal", hit);
            Pump(300);
            if (hit.Type is not (TargetType.File or TargetType.Folder)) continue;
            if (map.Selected?.Entry.Id != hit.Id) Problems.Add("Search did not select " + hit.Name + " on the map.");
            InSight(canvas, "search result " + hit.Name);
        }

        Dialog(app, window, "12 new project window", () => Call(window, "NewProject"));
        Dialog(app, window, "13 template folders window",
            () => new TemplateFoldersDialog(TemplatePlan.Read(template), new List<string>(), window, true).ShowDialog());
        var session = Field<Session>(window, "_session");
        Dialog(app, window, "14 confirm matches window", () => new MatchDialog(session, project.Id).ShowDialog());
        TryFolding(window, tracker, project, map, canvas);
        TryTools(app, window, tracker, project, map);

        // A smaller window, to see that nothing important is cut off.
        window.Width = 1000;
        window.Height = 640;
        tabs.SelectedIndex = 0;
        map.Select(file);
        Save(window, "15 small window");
        InSight(canvas, "selected file in a small window");

        window.Width = window.MinWidth;
        window.Height = window.MinHeight;
        Save(window, "16 smallest window");
        for (var i = 0; i < names.Length; i++)
        {
            tabs.SelectedIndex = i + 1;
            Save(window, $"{17 + i} smallest {names[i].Split(' ', 2)[1]}");
        }
        Field<TextBox>(window, "_query").Text = "cable";
        Call(window, "RunSearch");
        Save(window, "23 smallest search");
        window.Width = 1360;
        window.Height = 820;
        Field<TextBox>(window, "_query").Text = "";
        Call(window, "RunSearch");
        TryPreviewAndMenu(window, tracker, project, map);
        TryPlaces(window, tracker, project, map, work);
        TryWorkTabs(app, window, tracker, project, map);
        TryFonts(app);
        TryDark(app, window, tracker, project, map);
        TryMailFolder(window, tracker, map, work);
        TryRemove(window, tracker, map, work);
        window.Close();
        TrySetup(app, work);

        using var empty = new Tracker(Path.Combine(work, "empty", "tracker.db"));
        using var none = new WatchService(empty);
        var window2 = new MainWindow(empty, none, null) { WindowStartupLocation = WindowStartupLocation.Manual, Left = 0, Top = 0 };
        window2.Show();
        Save(window2, "23 first start");
        window2.Close();
    }

    /// <summary>Closes and opens folders like the user: with the arrow, with the keys and for the whole project.</summary>
    private static void TryFolding(Window window, Tracker t, Project project, MapView map, MapCanvas canvas)
    {
        void Expect(bool ok, string what)
        {
            if (ok) Console.WriteLine("FOLD     ok: " + what);
            else Problems.Add("Folding failed: " + what);
        }
        int At(string name) => canvas.Map.Nodes.FindIndex(n => n.Branch.Entry.Name == name && n.Branch.Entry.IsFolder);
        var all = canvas.Map.Nodes.Count;
        var emails = t.Files.Folders(project.Id).First(f => f.Name == "Emails");
        var file = new MapKey(project.Id, TargetType.File, t.Files.Files(project.Id).First(f => f.FileName == "Correspondence register.xlsx").Id);

        var i = At("Emails");
        Expect(i >= 0 && canvas.Map.Nodes[i].Branch.CanFold, "a folder with something inside has an arrow");
        Expect(canvas.OnArrow(i, new Point(canvas.Place(i).X + 12, canvas.Place(i).Y + 10)), "the arrow can be clicked");
        Call(map, "Click", i, 1, true);
        Pump(200);
        Expect(canvas.Map.Nodes.Count < all && !canvas.Map.Nodes[At("Emails")].Branch.Open, "clicking the arrow closes it");
        Expect(canvas.Map.Nodes[At("Emails")].Branch.Inside > 0, "and it says how many items are inside");
        Save(window, "30 a folder closed");

        Call(map, "Click", At("Emails"), 1, true);
        Pump(200);
        Expect(canvas.Map.Nodes.Count == all, "clicking again opens it");

        map.Select(file);
        map.FoldAll(project.Id, false);
        Pump(200);
        Expect(canvas.Map.Nodes.Count < all && map.Selected is not null, "closing all folders keeps something selected");
        Save(window, "31 all folders closed");
        map.Select(file);
        Pump(200);
        Expect(canvas.Map.IndexOf(file) >= 0 && map.Selected?.Key == file, "selecting an item inside closed folders opens the way to it");
        map.FoldAll(project.Id, true);
        Pump(200);
        Expect(canvas.Map.Nodes.Count == all, "open all folders brings everything back");
        CheckMap(t, canvas, "after folding");
    }

    /// <summary>The preview tab of the details panel, and the Windows right-click menu.</summary>
    private static void TryPreviewAndMenu(MainWindow window, Tracker t, Project project, MapView map)
    {
        var path = Path.Combine(project.RootPath, "Preview check.txt");
        File.WriteAllText(path, "Cable schedule, revision B.\r\nChecked by the site team.");
        t.Scans.Scan(project.Id);
        var file = t.Files.Files(project.Id).First(f => PathUtil.Same(f.CurrentPath, path));
        var tabs = Field<TabControl>(window, "_tabs");
        tabs.SelectedIndex = 0;
        map.Select(new MapKey(project.Id, TargetType.File, file.Id));
        Pump();
        var panel = Find<DetailsPanel>(window).First();
        Field<RadioButton>(panel, "_previewChoice").IsChecked = true;
        Pump(4000);
        var message = Field<TextBlock>(panel.Preview, "_message").Text;
        Console.WriteLine(panel.Preview.Showing ? "PREVIEW  showing the text file" : "PREVIEW  none: " + message);
        if (message.Contains("could not be previewed")) Problems.Add("The preview of a text file failed: " + message);
        Save(window, "06d preview of a text file");
        // Nothing may hold the file while the app renames it.
        PreviewPane.ReleaseAll();
        if (panel.Preview.Showing) Problems.Add("The preview did not let go of the file.");
        map.Select(new MapKey(project.Id, TargetType.Folder, t.Files.Folders(project.Id).First(f => f.Name == "Emails").Id));
        Pump();
        if (panel.Preview.Showing) Problems.Add("A folder shows a file preview.");
        Field<RadioButton>(panel, "_notesChoice").IsChecked = true;
        Pump();

        map.Select(new MapKey(project.Id, TargetType.File, file.Id));
        Pump();
        Call(map, "FillMenu");
        var canvas = Find<MapCanvas>(window).First();
        var headers = canvas.ContextMenu!.Items.OfType<MenuItem>().Where(m => m.IsEnabled).Select(m => m.Header as string ?? "").ToList();
        if (!headers.Any(h => h.StartsWith("Show more options")))
            Problems.Add("The right-click menu has no Show more options.");
        foreach (var wanted in new[] { "Properties", "Copy as path (in quotes)" })
            if (!headers.Contains(wanted)) Problems.Add("The right-click menu has no " + wanted + ".");
        TryWindowsMenuOpens(map);
        var items = ShellMenu.Items(new System.Windows.Interop.WindowInteropHelper(window).Handle, new[] { path });
        Console.WriteLine("WINMENU  " + string.Join(" | ", items.Select(i => i.Verb.Length > 0 ? $"{i.Text} [{i.Verb}]" : i.Text)));
        if (items.Count(i => i.Text.Length > 0) < 3) Problems.Add("The Windows menu is nearly empty.");
        foreach (var verb in new[] { "delete", "rename", "cut", "paste" })
            if (items.Any(i => i.Verb.Equals(verb, StringComparison.OrdinalIgnoreCase))) Problems.Add("The Windows menu still has " + verb + ".");
        if (!items.Any(i => i.Verb.Equals("properties", StringComparison.OrdinalIgnoreCase))) Problems.Add("The Windows menu has no Properties.");
    }

    /// <summary>
    /// Show more options must really open the Windows menu and keep it open until it is closed. It used to close at
    /// once because it opened while the app's own menu still held the mouse.
    /// </summary>
    private static void TryWindowsMenuOpens(MapView map)
    {
        var opened = DateTime.MinValue;
        var closed = DateTime.MinValue;
        void Open(IntPtr menu)
        {
            opened = DateTime.UtcNow;
            var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1500) };
            timer.Tick += (_, _) => { timer.Stop(); closed = DateTime.UtcNow; ShellMenu.EndMenu(); };
            timer.Start();
        }
        ShellMenu.Opened += Open;
        try
        {
            map.WindowsMenu();
            var until = DateTime.UtcNow.AddSeconds(8);
            while (closed == DateTime.MinValue && DateTime.UtcNow < until) Pump(100);
            Pump(300);
        }
        finally { ShellMenu.Opened -= Open; }
        if (opened == DateTime.MinValue) { Problems.Add("Show more options did not open the Windows menu."); return; }
        var open = (closed - opened).TotalSeconds;
        Console.WriteLine($"WINMENU  stayed open {open:0.0} s until closed");
        if (closed == DateTime.MinValue || open < 1.2) Problems.Add($"The Windows menu closed by itself after {open:0.0} s.");
    }

    /// <summary>
    /// The Places panel on the left lists a folder, and what is copied from it into the selected folder of the map
    /// arrives there while the original stays. The side panels belong to the map tab only.
    /// </summary>
    private static void TryPlaces(MainWindow window, Tracker t, Project project, MapView map, string work)
    {
        var tabs = Field<TabControl>(window, "_tabs");
        tabs.SelectedIndex = 0;
        Pump();
        var places = Find<PlacesPanel>(window).First();
        if (!places.IsVisible) Problems.Add("The Places panel is not shown on the map.");
        var list = PlacesPanel.Places();
        Console.WriteLine("PLACES   " + string.Join(" | ", list.Select(p => p.Name)));
        if (!list.Any(p => p.Name == "Downloads")) Problems.Add("Places has no Downloads.");
        if (!list.Any(p => p.Name.Contains("(C:)"))) Problems.Add("Places has no C: drive.");
        if (list.FirstOrDefault(p => p.Name.Contains("(C:)")) is { } c && (c.Detail is null || !c.Detail.Contains(" free of ")))
            Problems.Add("Places does not show the size of the C: drive.");
        if (places.Folder is null && places.Entries.Count != 0) Problems.Add("Places lists files before a place is chosen.");
        Save(window, "06e places panel, nothing chosen");

        var downloads = Path.Combine(work, "Downloads check");
        Directory.CreateDirectory(downloads);
        var sheet = Path.Combine(downloads, "Relay datasheet.pdf");
        File.WriteAllText(sheet, "%PDF-1.4 datasheet");
        Directory.CreateDirectory(Path.Combine(downloads, "Older"));
        places.Show(downloads);
        Pump(800);
        if (places.Entries.Count != 2 || !places.Entries[0].IsFolder) Problems.Add("Places does not list the folder with folders first.");
        Save(window, "06e places panel, a folder");

        var folder = t.Files.Folders(project.Id).First(f => f.Status == ItemStatus.Present && f.Name != "Emails");
        map.Select(new MapKey(project.Id, TargetType.Folder, folder.Id));
        Pump();
        map.CopyInto(new List<string> { sheet });
        var until = DateTime.UtcNow.AddSeconds(10);
        while ((map.Busy || !File.Exists(Path.Combine(folder.CurrentPath, "Relay datasheet.pdf"))) && DateTime.UtcNow < until) Pump(100);
        Pump();
        if (!File.Exists(Path.Combine(folder.CurrentPath, "Relay datasheet.pdf"))) Problems.Add("Copy from Places did not arrive in the selected folder.");
        if (!File.Exists(sheet)) Problems.Add("Copy from Places moved the original.");
        Console.WriteLine("PLACES   copied a datasheet into " + folder.Name);

        tabs.SelectedIndex = 1;
        Pump();
        if (places.IsVisible || Find<DetailsPanel>(window).First().IsVisible) Problems.Add("The side panels show on a tab other than the map.");
        Save(window, "06f progress without side panels");
        tabs.SelectedIndex = 0;
        Pump();
        if (!places.IsVisible) Problems.Add("The Places panel did not come back on the map.");
    }

    /// <summary>
    /// Overview, Tasks and Progress: the overview lists what needs attention, a task is added from the quick box, timed,
    /// ticked off and deleted, a milestone is marked reached from its card, and All projects shows general tasks too.
    /// </summary>
    private static void TryWorkTabs(Application app, MainWindow window, Tracker t, Project project, MapView map)
    {
        var tabs = Field<TabControl>(window, "_tabs");
        map.Select(new MapKey(project.Id, TargetType.Project, project.Id), true);
        tabs.SelectedIndex = 1;
        Pump();
        var overview = (OverviewView)((TabItem)tabs.SelectedItem).Tag;
        var attention = Field<StackPanel>(overview, "_attention");
        var tiles = Field<Grid>(overview, "_tiles");
        if (tiles.Children.Count != 5) Problems.Add($"The overview shows {tiles.Children.Count} tiles instead of 5.");
        WholeWeek(overview, "a project");
        var summary = t.Summaries.Summary(project.Id, DateOnly.FromDateTime(DateTime.Today));
        if (summary.Attention.Count > 0 && attention.Children.Count != Math.Min(40, summary.Attention.Count))
            Problems.Add("The overview's Needs attention list does not match the summary.");
        Console.WriteLine($"OVERVIEW {summary.OpenTasks} open, {summary.OverdueTasks} overdue, attention: " + string.Join(" | ", summary.Attention.Select(a => a.What + " (" + a.Why + ")")));
        Save(window, "24 overview at a glance");

        tabs.SelectedIndex = 3;
        Pump();
        var tasks = (TasksView)((TabItem)tabs.SelectedItem).Tag;
        Field<TextBox>(tasks, "_quick").Text = "Order cable drums";
        Call(tasks, "QuickAdd");
        Pump();
        var added = t.Tasks.List(project.Id).FirstOrDefault(x => x.Title == "Order cable drums");
        if (added is null) { Problems.Add("The quick box did not add a task."); return; }
        // Done tasks gather in a closed group at the end, as in a to-do app.
        if (Field<Dictionary<long, Border>>(tasks, "_rows").Count != t.Tasks.List(project.Id).Count(x => x.IsOpen))
            Problems.Add("The task list does not show every open task.");
        Save(window, "25 tasks grouped");

        Call(tasks, "StartTimer", added.Id);
        Pump(1200);
        var running = t.Time.Running();
        if (running?.TaskId != added.Id) Problems.Add("The play button did not start the timer.");
        if (t.Tasks.Get(added.Id).Status != WorkStatus.InProgress) Problems.Add("Starting the timer did not set the task in progress.");
        if (Field<FrameworkElement>(window, "_timer").Visibility != Visibility.Visible) Problems.Add("The top bar does not show the running timer.");
        Save(window, "26 timer running");
        t.Time.Stop(running!.StartUtc!.Value.AddMinutes(25));
        t.Time.Log(added.Id, null, "", DateOnly.FromDateTime(DateTime.Today), 50, "Checked stock with the vendor");
        Call(tasks, "SetStatus", added.Id, WorkStatus.Waiting);
        Pump();
        if (t.Tasks.Get(added.Id).Status != WorkStatus.Waiting) Problems.Add("Choosing a status did not change it.");
        if (Field<FrameworkElement>(window, "_timer").Visibility == Visibility.Visible) Problems.Add("The top bar still shows a stopped timer.");
        Call(tasks, "SetStatus", added.Id, WorkStatus.Done);
        Pump();
        if (t.Tasks.Get(added.Id).Status != WorkStatus.Done) Problems.Add("Ticking a task off did not mark it done.");
        Console.WriteLine($"TIME     {TimeService.Hours(t.Time.OfTask(added.Id).Sum(e => e.Minutes ?? 0))} logged on {added.Title}");
        Ui.AskHook = _ => true;
        Call(tasks, "Delete", added.Id);
        Ui.AskHook = null;
        Pump();
        if (t.Tasks.Exists(added.Id)) Problems.Add("Delete task did not delete the task.");
        if (t.Timeline.List(project.Id, kind: EventKind.TaskDeleted).Count == 0) Problems.Add("The deletion is not on the timeline.");
        if (t.Time.Entries(project.Id, DateOnly.MinValue, DateOnly.MaxValue).Count(e => e.TaskTitle == "Order cable drums") != 2)
            Problems.Add("The time logged on a deleted task was not kept.");
        Save(window, "26a tasks after a delete");

        // The timer started too late, and a timer started by mistake.
        var again = t.Tasks.Create(project.Id, "Write test report", "", null, WorkStatus.NotStarted, null);
        Call(tasks, "StartTimer", again.Id);
        Pump();
        Dialog(app, window, "26b change start window", () => TimeActions.ChangeStart(Field<Session>(window, "_session")));
        Ui.AskHook = _ => true;
        TimeActions.Discard(Field<Session>(window, "_session"));
        Ui.AskHook = null;
        Pump();
        if (t.Time.Running() is not null || t.Time.OfTask(again.Id).Count != 0) Problems.Add("Discarding the timer logged time.");
        if (Field<FrameworkElement>(window, "_timer").Visibility == Visibility.Visible) Problems.Add("The top bar still shows a discarded timer.");
        t.Time.Log(again.Id, null, "", DateOnly.FromDateTime(DateTime.Today), 90, "", new TimeOnly(8, 0));

        // The timesheet: the week by task and day, the month as a calendar, the year with its utilization.
        tabs.SelectedIndex = 5;
        Pump();
        var sheet = (TimesheetView)((TabItem)tabs.SelectedItem).Tag;
        var week = TimeService.Periods(DateOnly.FromDateTime(DateTime.Today)).Single(x => x.Name == "This week");
        var expected = t.Time.Entries(project.Id, week.From, week.To).Count;
        if (Field<List<TimeEntry>>(sheet, "_list").Count != expected) Problems.Add($"The timesheet week does not show the {expected} entries of the week.");
        if (Field<StackPanel>(sheet, "_entries").Children.Count != Math.Max(1, expected)) Problems.Add("The timesheet does not list every entry of the week.");
        Save(window, "27d timesheet week");
        var ranges = Field<System.Collections.IDictionary>(sheet, "_ranges").Values.Cast<RadioButton>().ToList();
        ranges[1].IsChecked = true;
        Pump();
        Call(sheet, "Choose", DateOnly.FromDateTime(DateTime.Today));
        Pump();
        if (Field<DateOnly?>(sheet, "_day") != DateOnly.FromDateTime(DateTime.Today)) Problems.Add("Clicking a day in the month did not choose it.");
        Save(window, "27e timesheet month");
        ranges[2].IsChecked = true;
        Pump();
        Save(window, "27f timesheet year");
        Console.WriteLine($"SHEET    {TimeService.Hours(Field<List<TimeEntry>>(sheet, "_list").Sum(e => e.MinutesAt(DateTime.UtcNow)))} this year in {project.Name}");
        ranges[0].IsChecked = true;
        Pump();
        TryExport(t, project, sheet, week.From, week.To);

        tabs.SelectedIndex = 4;
        Pump();
        var progress = (ProgressView)((TabItem)tabs.SelectedItem).Tag;
        var milestone = t.Milestones.List(project.Id).First();
        progress.Select(milestone.Id);
        Pump();
        Save(window, "27 progress with milestone cards");
        Call(progress, "SetReached", milestone.Id, true);
        Pump();
        if (t.Milestones.Get(milestone.Id).ReachedDate is null) Problems.Add("Mark reached did not mark the milestone reached.");
        Console.WriteLine($"PROGRESS {t.Milestones.Progress(project.Id).Percent:0.#}% after marking {milestone.Name} reached");
        Call(progress, "SetReached", milestone.Id, false);
        Pump();

        // All projects: the tasks of every project and the general tasks, which belong to none.
        var box = Field<ProjectBar>(window, "_projectBar");
        box.Choose(0);
        tabs.SelectedIndex = 3;
        Pump();
        if (!Field<bool>(tasks, "_everything")) Problems.Add("With All projects the task list does not show every project.");
        Field<TextBox>(tasks, "_quick").Text = "Fill in the timesheet";
        Call(tasks, "QuickAdd");
        Pump();
        if (t.Tasks.General().All(x => x.Title != "Fill in the timesheet")) Problems.Add("The quick box did not add a general task.");
        Save(window, "27a all tasks");
        tabs.SelectedIndex = 1;
        Pump();
        if (Field<UIElement>(overview, "_allPart").Visibility != Visibility.Visible) Problems.Add("With All projects the overview does not show every project.");
        WholeWeek(overview, "all projects");
        Save(window, "27b all projects overview");
        tabs.SelectedIndex = 5;
        Pump();
        if (!Field<bool>(sheet, "_everything")) Problems.Add("With All projects the timesheet does not show every project.");
        Save(window, "27g all projects timesheet");
        tabs.SelectedIndex = 6;
        Pump();
        Save(window, "27c all projects timeline");
        box.Choose(project.Id);
        tabs.SelectedIndex = 0;
        Pump();
    }

    /// <summary>"Time this week" compares with the working time of the whole week, which is never 0, even on a Sunday.</summary>
    private static void WholeWeek(OverviewView overview, string what)
    {
        var texts = Find<TextBlock>(overview).Select(b => b.Text ?? "").ToList();
        if (texts.Any(x => x.Contains("of 0 h working time"))) Problems.Add($"The overview of {what} compares this week with 0 h of working time.");
    }

    /// <summary>The timesheet as an Excel workbook: saved where the user says, and never over a file that is there.</summary>
    private static void TryExport(Tracker t, Project project, TimesheetView sheet, DateOnly from, DateOnly to)
    {
        var path = Path.Combine(Path.GetTempPath(), "pft-export-" + Guid.NewGuid().ToString("N") + ".xlsx");
        var infos = new List<string>();
        string? suggested = null;
        Ui.SaveAsHook = name => { suggested = name; return path; };
        Ui.AskHook = _ => false; // do not open Excel
        Ui.InfoHook = infos.Add;
        try
        {
            Call(sheet, "Export", from, to);
            if (suggested is null || !suggested.EndsWith(".xlsx") || !suggested.Contains(project.Name)) Problems.Add($"The workbook was offered a poor name: {suggested}");
            if (!File.Exists(path)) { Problems.Add("The timesheet was not saved as a workbook."); return; }
            using (var zip = System.IO.Compression.ZipFile.OpenRead(path))
            {
                var parts = zip.Entries.Select(e => e.FullName).ToList();
                if (!parts.Contains("xl/workbook.xml") || !parts.Contains("xl/worksheets/sheet2.xml")) Problems.Add("The workbook is missing its sheets.");
            }
            var size = new FileInfo(path).Length;
            // Saving again to the same name: the app says no, and the user cancels.
            var offered = 0;
            Ui.SaveAsHook = _ => offered++ == 0 ? path : null;
            Call(sheet, "Export", from, to);
            if (new FileInfo(path).Length != size || !infos.Any(i => i.Contains("never overwrites"))) Problems.Add("Export went over a file that was there.");
            Console.WriteLine($"EXPORT   {Path.GetFileName(suggested)}: {size / 1024.0:0.#} KB, {t.Time.Entries(project.Id, from, to).Count} entries");
        }
        finally
        {
            Ui.SaveAsHook = null;
            Ui.AskHook = null;
            Ui.InfoHook = null;
            if (File.Exists(path)) File.Delete(path);
        }
    }

    /// <summary>
    /// The dark theme, switched while the window is open: every colour must follow at once, with nothing left light.
    /// </summary>
    /// <summary>The fonts that come with the app are found, in the weights the screens use, and not stood in for.</summary>
    private static void TryFonts(Application app)
    {
        foreach (var (key, weight, file) in new[]
                 {
                     ("UiFont", FontWeights.Normal, "Geist-Regular"), ("UiFont", FontWeights.Medium, "Geist-Medium"),
                     ("DisplayFont", FontWeights.SemiBold, "Geist-SemiBold"), ("DisplayFont", FontWeights.Bold, "Geist-Bold"),
                     ("FigureFont", FontWeights.SemiBold, "Geist-SemiBold"), ("MonoFont", FontWeights.Normal, "GeistMono-Regular"),
                     ("MonoFont", FontWeights.Medium, "GeistMono-Medium")
                 })
        {
            var typeface = new Typeface((FontFamily)app.Resources[key], FontStyles.Normal, weight, FontStretches.Normal);
            if (!typeface.TryGetGlyphTypeface(out var glyphs) || !glyphs.FontUri.ToString().Contains(file, StringComparison.OrdinalIgnoreCase))
                Problems.Add($"Font {key} {weight}: not the app's own {file}" + (glyphs is null ? "" : $" ({glyphs.FontUri})"));
            else Console.WriteLine($"FONT     {key} {weight}: {Path.GetFileName(glyphs.FontUri.LocalPath)}");
        }
    }

    private static void TryDark(Application app, MainWindow window, Tracker t, Project project, MapView map)
    {
        var tabs = Field<TabControl>(window, "_tabs");
        var canvasBefore = ((SolidColorBrush)window.Background).Color;
        Themes.Choose(ThemeChoice.Dark);
        Pump();
        var dark = (Color)app.Resources["Canvas.Dark"];
        if (!Themes.Dark || ((SolidColorBrush)window.Background).Color != dark || canvasBefore == dark)
            Problems.Add("The window did not turn dark.");
        // Anything still drawn in the light surface colour was missed by the theme.
        var light = (Color)app.Resources["Surface.Light"];
        var names = new[] { "40 dark map", "41 dark overview", "42 dark emails", "43 dark tasks", "44 dark progress", "45 dark timesheet", "46 dark timeline" };
        for (var i = 0; i < names.Length; i++)
        {
            tabs.SelectedIndex = i;
            Pump();
            if (i == 3 && ((TabItem)tabs.SelectedItem).Tag is TasksView tasks) tasks.Select(t.Tasks.List(project.Id).First().Id);
            Pump();
            // Buttons lighten on hover with a see-through layer that is white in dark mode: it does not count.
            var left = Find<Border>(window).Where(b => b.IsVisible && b.Opacity >= 0.5 && b.Background is SolidColorBrush s && s.Color == light)
                .Select(b => Describe(b, b.Background))
                .Concat(Find<SquircleBorder>(window).Where(b => b.IsVisible && b.Opacity >= 0.5 && b.Background is SolidColorBrush s && s.Color == light)
                    .Select(b => Describe(b, b.Background)))
                .Distinct().Take(6).ToList();
            foreach (var where in left) Problems.Add($"{names[i]}: a panel stayed light ({where}).");
            // Text in the light ink, or in black, cannot be read on the dark panels.
            var inks = new[] { (Color)app.Resources["Ink.Light"], Colors.Black };
            var dim = Find<TextBlock>(window).Where(b => b.IsVisible && b.Text.Length > 0 && b.Foreground is SolidColorBrush f && inks.Contains(f.Color))
                .Select(b => b.Text).Distinct().Take(6).ToList();
            foreach (var text in dim) Problems.Add($"{names[i]}: text stayed dark (\"{text}\").");
            Save(window, names[i]);
            if (i == 3) SaveCalendar(app, window, "43b dark calendar");
        }
        Dialog(app, window, "47 dark log time window", () => TimeActions.Log(Field<Session>(window, "_session"), t.Tasks.List(project.Id).First().Id, project.Id));
        Themes.Choose(ThemeChoice.Light);
        Pump();
        if (Themes.Dark || ((SolidColorBrush)window.Background).Color != canvasBefore) Problems.Add("The window did not turn light again.");
        tabs.SelectedIndex = 0;
        Pump();
        Console.WriteLine("THEME    light and dark switched while open");
        ShootGallery();
    }

    /// <summary>Every chart with sample numbers, light and dark: the whole page, not only what fits in the window.</summary>
    private static void ShootGallery()
    {
        foreach (var (choice, name) in new[] { (ThemeChoice.Light, "50 chart gallery"), (ThemeChoice.Dark, "51 dark chart gallery") })
        {
            Themes.Choose(choice);
            var gallery = ChartGallery.Open();
            Pump();
            var page = Find<ScrollViewer>(gallery).FirstOrDefault()?.Content as FrameworkElement ?? (FrameworkElement)gallery.Content;
            Pump();
            SaveElement(page, name, gallery.Background ?? Brushes.White);
            gallery.Close();
            Pump();
        }
        Themes.Choose(ThemeChoice.Light);
        Pump();
    }

    /// <summary>A project whose Emails folder was deleted and whose mails are in "Email": the mails are still found.</summary>
    private static void TryMailFolder(MainWindow window, Tracker t, MapView map, string work)
    {
        var root = Path.Combine(work, "Mail check");
        var p = t.Projects.Create("Mail check", root);
        Directory.CreateDirectory(Path.Combine(root, "Email"));
        Directory.Delete(Path.Combine(root, "Emails"));
        File.WriteAllText(Path.Combine(root, "Email", "Hello.eml"), "Subject: Hello\r\nDate: Mon, 7 Dec 2026 09:30:00 +0000\r\n\r\nbody");
        t.Scans.Scan(p.Id);
        map.Select(new MapKey(p.Id, TargetType.Project, p.Id), true);
        var tabs = Field<TabControl>(window, "_tabs");
        tabs.SelectedIndex = 2;
        Pump();
        var view = (EmailsView)((TabItem)tabs.SelectedItem).Tag;
        if (t.Emails.EmailsFolder(p.Id)?.Name != "Email" || Field<Dictionary<long, Border>>(view, "_bubbles").Count != 1)
            Problems.Add("Mails in an \"Email\" folder are not shown after \"Emails\" was deleted.");
        Save(window, "06c mails after the mail folder was deleted");
        tabs.SelectedIndex = 0;
        Pump();
    }

    /// <summary>Remove from app takes the project off the app and leaves its folder on disk.</summary>
    private static void TryRemove(MainWindow window, Tracker t, MapView map, string work)
    {
        var p = t.Projects.List().First(x => x.Name == "Mail check");
        map.Select(new MapKey(p.Id, TargetType.Project, p.Id), true);
        var canvas = Find<MapCanvas>(window).First();
        Call(map, "FillMenu");
        var entry = canvas.ContextMenu!.Items.OfType<MenuItem>().FirstOrDefault(m => (m.Header as string)?.StartsWith("Remove project from app") == true);
        if (entry is null) { Problems.Add("The project menu has no Remove project from app."); return; }
        var asked = "";
        Ui.AskHook = text => { asked = text; return true; };
        entry.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Ui.AskHook = null;
        Pump();
        if (t.Projects.List().Any(x => x.Id == p.Id)) Problems.Add("Remove project from app did not remove the project.");
        if (!File.Exists(Path.Combine(p.RootPath, "Email", "Hello.eml")))
            Problems.Add("Remove project from app touched the files on disk.");
        if (!asked.Contains("stay on disk")) Problems.Add("Remove project from app should say that the files stay on disk.");
        if (canvas.Map.Nodes.Any(n => n.Branch.ProjectId == p.Id)) Problems.Add("A removed project is still on the map.");
        Console.WriteLine("REMOVE   ok");
    }

    /// <summary>Shows the install window, then installs into a test place and uninstalls again.</summary>
    private static void TrySetup(Application app, string work)
    {
        var installer = new Installer
        {
            Folder = Path.Combine(work, "install", "Project File Tracker"),
            StartMenu = Path.Combine(work, "start", Ui.AppName + ".lnk"),
            Desktop = Path.Combine(work, "desktop", Ui.AppName + ".lnk"),
            KeyName = "ProjectFileTracker.ScreenCheck",
            DatabaseFile = Path.Combine(work, "installed data", "tracker.db")
        };
        var dialog = ProjectFileTracker.Desktop.Program.SetupDialog(installer, out var projects, out _);
        dialog.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
        {
            Pump();
            Save(dialog, "32 install window");
            dialog.Close();
        }));
        dialog.Run(() => { }, "Install", "Run without installing");
        if (!projects.Text.EndsWith("Projects", StringComparison.OrdinalIgnoreCase)) Problems.Add("The install window should offer Documents\\Projects.");

        // A pretend program to install: the real one would start the app.
        var source = Path.Combine(work, "download");
        Directory.CreateDirectory(source);
        foreach (var name in new[] { Installer.ExeName, "ProjectFileTracker.dll", "Readme.txt" }) File.WriteAllText(Path.Combine(source, name), name);
        var place = Path.Combine(work, "My projects");
        try
        {
            installer.Install(source, place, true);
            void Expect(bool ok, string what) { if (ok) Console.WriteLine("SETUP    ok: " + what); else Problems.Add("Install failed: " + what); }
            Expect(File.Exists(installer.Exe) && File.Exists(Path.Combine(installer.Folder, "ProjectFileTracker.dll"))
                   && !File.Exists(Path.Combine(installer.Folder, "Readme.txt")), "the program files are copied, nothing else");
            Expect(File.Exists(installer.StartMenu) && File.Exists(installer.Desktop), "Start menu and desktop shortcuts");
            Expect(installer.InstalledVersion == Ui.Version, "the entry in Settings, Apps has the version");
            Expect(Directory.Exists(place) && File.ReadAllText(Tracker.ProjectsFolderFile(installer.DatabaseFile)) == place, "the projects folder is saved");
            using (var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\" + installer.KeyName))
                Expect(key?.GetValue("UninstallString") as string == $"\"{installer.Exe}\" --uninstall", "uninstall runs the program with --uninstall");
            File.WriteAllText(Path.Combine(place, "keep.txt"), "mine");
            installer.Install(source, place, false); // an update over the installed one
            Expect(installer.InstalledVersion == Ui.Version, "installing again works");
            installer.Uninstall();
            installer.RemoveFiles();
            Expect(installer.InstalledVersion is null && !File.Exists(installer.StartMenu) && !File.Exists(installer.Desktop), "uninstall removes the entry and shortcuts");
            Expect(!Directory.Exists(installer.Folder), "uninstall removes the program folder");
            Expect(File.Exists(Path.Combine(place, "keep.txt")) && File.Exists(Tracker.ProjectsFolderFile(installer.DatabaseFile)),
                "uninstall keeps the projects and the app's data");
        }
        finally
        {
            Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\" + installer.KeyName, false);
        }
    }

    /// <summary>Uses the toolbar on real Windows: new, rename, copy, cut, paste and delete to the Recycle Bin.</summary>
    private static void TryTools(Application app, Window window, Tracker t, Project project, MapView map)
    {
        var infos = new List<string>();
        Ui.InfoHook = infos.Add;
        Ui.AskHook = text => { Console.WriteLine("ASK      " + text.Replace("\n", " ")); return true; };
        var tabs = Field<TabControl>(window, "_tabs");
        var tools = Field<ToolStrip>(window, "_tools");
        Field<TextBox>(window, "_query").Text = "";
        Call(window, "RunSearch");
        tabs.SelectedIndex = 0;
        Pump();

        string P(string relative) => Path.Combine(project.RootPath, relative.Replace('/', Path.DirectorySeparatorChar));
        Folder FolderAt(string r) => t.Files.Folders(project.Id).First(f => f.Status == ItemStatus.Present && PathUtil.Same(f.CurrentPath, P(r)));
        TrackedFile FileAt(string r) => t.Files.Files(project.Id).First(f => f.Status == ItemStatus.Present && PathUtil.Same(f.CurrentPath, P(r)));
        void SelectFolder(string r) => map.Select(new MapKey(project.Id, TargetType.Folder, FolderAt(r).Id));
        void SelectFile(string r) => map.Select(new MapKey(project.Id, TargetType.File, FileAt(r).Id));
        void Expect(bool ok, string what)
        {
            if (ok) Console.WriteLine("ACTION   ok: " + what);
            else Problems.Add("File action failed: " + what);
        }
        void Idle(string what)
        {
            for (var i = 0; i < 300 && map.Busy; i++) Pump(100);
            if (map.Busy) { Console.WriteLine("PROBLEM  still busy: " + what); Environment.Exit(4); }
            Pump(700);
        }
        string Buttons() => string.Concat(new Control[] { tools.Cut, tools.Copy, tools.Rename, tools.Delete }.Select(b => b.IsEnabled ? "1" : "0"));

        map.Select(new MapKey(project.Id, TargetType.Project, project.Id), true);
        Pump(200);
        Expect(Buttons() == "0100", "on a project only Copy of the four is offered");
        Expect(tools.IsVisible && Ui.Within<ProjectBar>(tools) is not null, "the file tools sit in the project bar on the map");
        tabs.SelectedIndex = 2;
        Pump(200);
        Expect(Buttons() == "0000", "the file tools rest on the other tabs");
        Expect(!tools.IsVisible, "the file tools leave the project bar on the other tabs");
        tabs.SelectedIndex = 0;

        SelectFolder("Inputs");
        Pump(200);
        Expect(Buttons() == "1111", "on a folder all are offered");
        Call(window, "OpenNewMenu");
        Pump();
        SaveElement(tools.New.ContextMenu!, "24 new menu", Brushes.White);
        tools.New.ContextMenu!.IsOpen = false;

        Answer(app, window, "25 new Word document window", "Minutes", "Create", () => map.NewItem(NewFileKind.Word));
        Expect(File.Exists(P("Inputs/Minutes.docx")), "new Word document");
        var id = FileAt("Inputs/Minutes.docx").Id;
        t.Notes.Add(project.Id, TargetType.File, id, "keep me");

        Answer(app, window, "26 rename window", "Meeting.docx", "Rename", map.RenameSelected);
        Idle("rename");
        Expect(File.Exists(P("Inputs/Meeting.docx")) && !File.Exists(P("Inputs/Minutes.docx")) && FileAt("Inputs/Meeting.docx").Id == id, "rename");

        map.CopySelected();
        SelectFolder("Outputs");
        map.PasteHere();
        Idle("first paste");
        map.PasteHere();
        Idle("second paste");
        Expect(File.Exists(P("Inputs/Meeting.docx")) && File.Exists(P("Outputs/Meeting.docx")) && File.Exists(P("Outputs/Meeting - Copy.docx")),
            "copy and paste twice");

        SelectFile("Inputs/Meeting.docx");
        map.CutSelected();
        SelectFolder("Notes");
        map.PasteHere();
        Idle("cut and paste");
        Expect(!File.Exists(P("Inputs/Meeting.docx")) && FileAt("Notes/Meeting.docx").Id == id
               && t.Notes.For(TargetType.File, id).Count == 1 && !Clipboard.ContainsFileDropList(), "cut and paste keeps the note");

        SelectFolder("Emails");
        map.CopySelected();
        SelectFolder("Notes");
        map.PasteHere();
        Idle("folder paste");
        Expect(Directory.Exists(P("Notes/Emails")) && Directory.Exists(P("Emails")), "copy a folder");
        SelectFolder("Notes/Emails");
        var copy = FolderAt("Notes/Emails").Id;
        Answer(app, window, "27 rename folder window", "Mail copy", "Rename", map.RenameSelected);
        Idle("folder rename");
        Expect(Directory.Exists(P("Notes/Mail copy")) && FolderAt("Notes/Mail copy").Id == copy, "rename a folder");

        SelectFile("Notes/Meeting.docx");
        map.DeleteSelected();
        Idle("delete a file");
        Expect(!File.Exists(P("Notes/Meeting.docx")) && t.Files.File(id).Status == ItemStatus.Missing, "delete a file to the Recycle Bin");
        SelectFolder("Notes/Mail copy");
        map.DeleteSelected();
        Idle("delete a folder");
        Expect(!Directory.Exists(P("Notes/Mail copy")) && t.Files.Folder(copy).Status == ItemStatus.Missing, "delete a folder to the Recycle Bin");
        Expect(InRecycleBin(P("Notes/Meeting.docx")) && InRecycleBin(P("Notes/Mail copy")), "both are really in the Recycle Bin");
        Save(window, "28 after using the tools");

        // Deleted items are hidden from the map until the project shows them; their records stay.
        var onMap = Find<MapCanvas>(map).First();
        bool Shown(long fileId) => onMap.Map.IndexOf(new MapKey(project.Id, TargetType.File, fileId)) >= 0;
        Expect(!Shown(id) && t.Files.File(id).Status == ItemStatus.Missing, "a deleted file is hidden from the map");
        map.ShowMissing(project.Id, true);
        Pump();
        Expect(Shown(id), "Show missing items brings it back");
        map.Select(new MapKey(project.Id, TargetType.File, id));
        Save(window, "28a missing items shown");
        map.ShowMissing(project.Id, false);
        Pump();
        Expect(!Shown(id), "Hide missing items hides it again");

        // Several items: Ctrl+click picks a second file, Shift+click a range; copy, paste and delete act on all of them.
        // Files of their own content, so that no deleted file is taken for them.
        File.WriteAllText(P("Outputs/Pick one.txt"), "first of two");
        File.WriteAllText(P("Outputs/Pick two.txt"), "second of two");
        t.Scans.Scan(project.Id);
        map.Load();
        var mapCanvas = Find<MapCanvas>(map).First();
        int Node(string r) => mapCanvas.Map.IndexOf(new MapKey(project.Id, TargetType.File, FileAt(r).Id));
        SelectFile("Outputs/Pick one.txt");
        Call(map, "Extend", Node("Outputs/Pick two.txt"), ModifierKeys.Control);
        Pump();
        Expect(map.Picked.Count == 2 && map.Tools() is { Cut: true, Copy: true, Delete: true, Rename: false }, "Ctrl+click picks two files");
        Save(window, "28b two files selected");
        map.CopySelected();
        Expect(Clipboard.GetFileDropList().Count == 2, "copy puts both files on the clipboard");
        SelectFolder("Inputs");
        map.PasteHere();
        Idle("paste two");
        Expect(File.Exists(P("Inputs/Pick one.txt")) && File.Exists(P("Inputs/Pick two.txt")), "paste two files");
        SelectFile("Inputs/Pick one.txt");
        Call(map, "Extend", Node("Inputs/Pick two.txt"), ModifierKeys.Shift);
        Pump();
        Expect(map.Picked.Count >= 2, "Shift+click picks a range");
        map.DeleteSelected();
        Idle("delete two");
        Expect(!File.Exists(P("Inputs/Pick one.txt")) && !File.Exists(P("Inputs/Pick two.txt")), "delete two files");

        // Drag and drop on the map: onto a folder moves, with Ctrl copies; some drops are refused with a reason.
        File.WriteAllText(P("Inputs/Drag me.txt"), "dragged around");
        t.Scans.Scan(project.Id);
        map.Load();
        var dragged = FileAt("Inputs/Drag me.txt").Id;
        t.Notes.Add(project.Id, TargetType.File, dragged, "travels with the file");
        var draggedKey = new MapKey(project.Id, TargetType.File, dragged);
        MapKey FolderKey(string r) => new(project.Id, TargetType.Folder, FolderAt(r).Id);
        string Over(MapKey k, bool copy) => (string)typeof(MapView).GetMethod("CarryOver", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(map, new object[] { mapCanvas.Map.IndexOf(k), copy })!;
        map.Select(draggedKey);
        Call(map, "BeginCarry", draggedKey);
        Expect(Over(FolderKey("Inputs"), false) == "Already in this folder.", "a drop where it already is, is refused");
        Expect(Over(new MapKey(project.Id, TargetType.Project, project.Id), false).StartsWith("Move Drag me.txt to "), "the project folder takes a drop");
        Expect(Over(FolderKey("Outputs"), false) == "Move Drag me.txt to Outputs" && mapCanvas.DropTarget == mapCanvas.Map.IndexOf(FolderKey("Outputs")),
            "dragging over a folder lights it up and offers to move there");
        Expect(Field<TextBlock>(map, "_hint").Text.StartsWith("Move Drag me.txt to Outputs"), "the line under the map says where the drop goes");
        Save(window, "28c dragging a file onto a folder");
        Call(map, "FinishCarry", false);
        Idle("drag to move");
        Expect(File.Exists(P("Outputs/Drag me.txt")) && !File.Exists(P("Inputs/Drag me.txt")) && FileAt("Outputs/Drag me.txt").Id == dragged
               && t.Notes.For(TargetType.File, dragged).Count == 1 && mapCanvas.DropTarget < 0, "a drop moves the file and keeps its note");
        map.Select(draggedKey);
        Call(map, "BeginCarry", draggedKey);
        Expect(Over(FolderKey("Inputs"), true) == "Copy Drag me.txt to Inputs", "with Ctrl the drop copies");
        Call(map, "FinishCarry", true);
        Idle("drag to copy");
        Expect(File.Exists(P("Inputs/Drag me.txt")) && File.Exists(P("Outputs/Drag me.txt")) && FileAt("Outputs/Drag me.txt").Id == dragged,
            "Ctrl+drop copies and leaves the original");
        SelectFolder("Inputs");
        Call(map, "BeginCarry", FolderKey("Inputs"));
        Expect(Over(FolderKey("Inputs"), false) == "A folder cannot go inside itself.", "a folder cannot be dropped into itself");
        Call(map, "StopCarry");

        var wide = Find<ScrollViewer>(map).First().ViewportWidth;
        Expect(System.Text.RegularExpressions.Regex.IsMatch(Ui.Version, @"^\d+\.\d+$") && window.Title == Ui.AppName + " " + Ui.Version, "the window title shows the version");
        var side = Field<UIElement>(window, "_side");
        Expect(side.TranslatePoint(new Point(), window).X > map.TranslatePoint(new Point(), window).X, "the details panel is on the right");
        Call(window, "ShowDetails", false);
        Save(window, "29 details hidden");
        Expect(Find<ScrollViewer>(map).First().ViewportWidth > wide + 200, "Details hides the details panel");
        Call(window, "ShowDetails", true);
        Pump();
        Expect(Math.Abs(Find<ScrollViewer>(map).First().ViewportWidth - wide) < 2, "Details brings it back");

        foreach (var info in infos) Problems.Add("Unexpected message: " + info);
        Ui.InfoHook = null;
        Ui.AskHook = null;
    }

    /// <summary>Looks in the Windows Recycle Bin itself: each "$I" file there remembers where its item came from.</summary>
    private static bool InRecycleBin(string path)
    {
        var tail = path[path.IndexOf("pft-screens-", StringComparison.Ordinal)..];
        foreach (var user in Directory.GetDirectories(Path.Combine(Path.GetPathRoot(path)!, "$Recycle.Bin")))
        {
            try
            {
                foreach (var info in Directory.GetFiles(user, "$I*"))
                {
                    var bytes = File.ReadAllBytes(info);
                    if (bytes.Length > 28 && System.Text.Encoding.Unicode.GetString(bytes, 28, bytes.Length - 28)
                            .TrimEnd('\0').EndsWith(tail, StringComparison.OrdinalIgnoreCase))
                        return true;
                }
            }
            catch (UnauthorizedAccessException) { } // another account's bin
        }
        return false;
    }

    /// <summary>Opens a window that asks for a name, types one and presses the button.</summary>
    private static void Answer(Application app, Window main, string name, string text, string button, Action open)
    {
        var seen = false;
        main.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
        {
            Pump();
            var dialog = app.Windows.OfType<Window>().LastOrDefault(w => w != main && w.IsVisible);
            if (dialog is null) return;
            seen = true;
            Find<TextBox>(dialog).First().Text = text;
            Save(dialog, name);
            Click(Find<Button>(dialog).First(b => b.Content as string == button));
            if (!dialog.IsVisible) return;
            Problems.Add(name + ": the answer was not accepted");
            dialog.Close();
        }));
        open();
        if (!seen) Problems.Add(name + ": the window did not open");
        Pump();
    }

    /// <summary>Every folder and file of an open project is on the map, once, and no two overlap.</summary>
    private static void CheckMap(Tracker t, MapCanvas canvas, string when)
    {
        var map = canvas.Map;
        foreach (var node in map.Nodes.Where(n => n.Branch.IsProject && n.Branch.Open))
        {
            var id = node.Branch.ProjectId;
            var missingShown = node.Branch.HiddenMissing == 0;
            foreach (var f in t.Files.Folders(id).Where(f => missingShown || f.Status == ItemStatus.Present))
                if (map.IndexOf(new MapKey(id, TargetType.Folder, f.Id)) < 0) Problems.Add($"Folder not on the map {when}: {f.CurrentPath}");
            foreach (var f in t.Files.Files(id).Where(f => missingShown || f.Status == ItemStatus.Present))
                if (map.IndexOf(new MapKey(id, TargetType.File, f.Id)) < 0) Problems.Add($"File not on the map {when}: {f.CurrentPath}");
        }
        for (var i = 0; i < map.Nodes.Count; i++)
        {
            var here = canvas.Place(i);
            if (canvas.NodeAt(new Point(here.X + here.Width / 2, here.Y + here.Height / 2)) != i)
                Problems.Add($"Clicking the middle of {map.Nodes[i].Branch.Entry.Name} would not pick it {when}.");
            for (var j = i + 1; j < map.Nodes.Count; j++)
                if (here.IntersectsWith(canvas.Place(j)))
                    Problems.Add($"Overlap {when}: {map.Nodes[i].Branch.Entry.Name} and {map.Nodes[j].Branch.Entry.Name}");
        }
        Console.WriteLine($"MAP      {when}: {map.Nodes.Count} items in {map.Rows} rows and {map.Columns} columns, size {canvas.ActualWidth:0}x{canvas.ActualHeight:0}");
    }

    /// <summary>The selected item can be seen.</summary>
    private static void InSight(MapCanvas canvas, string what)
    {
        Pump(200);
        if (canvas.Selected < 0) { Problems.Add("Nothing is selected: " + what); return; }
        var place = canvas.Place(canvas.Selected);
        var seen = canvas.InSight;
        if (place.Left < seen.Left - 1 || place.Top < seen.Top - 1 || place.Bottom > seen.Bottom + 1 || place.Left > seen.Right - 40)
            Problems.Add($"Not in sight ({what}): at {place.Left:0},{place.Top:0}, seeing {seen.Left:0},{seen.Top:0} to {seen.Right:0},{seen.Bottom:0}");
    }

    private static (Project, string) Sample(Tracker t, string work)
    {
        var template = Path.Combine(work, "template");
        foreach (var f in new[] { "01 Correspondence/Customer to Us", "01 Correspondence/Us to Customer", "02 Design Input/Drawings", "03 Design Output" })
            Directory.CreateDirectory(Path.Combine(template, f));

        var root = Path.Combine(work, "Sample Substation Upgrade");
        var p = t.Projects.Create("Sample Substation Upgrade", root, "Made-up data for the screen check");
        t.Projects.Create("Valve Control Retrofit", Path.Combine(work, "Valve Control Retrofit"));
        string P(string relative) => Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar));
        var mails = t.Emails.AddSection(p.Id, "Customer to Us");
        t.Emails.AddSection(p.Id, "Us to Customer");
        File.WriteAllText(P("Emails/Customer to Us/RE Cable schedule comments.msg"), "made-up mail one");
        File.WriteAllText(P("Emails/Us to Customer/Cable schedule revision B.msg"), "made-up mail two");
        File.WriteAllText(P("Emails/Correspondence register.xlsx"), new string('x', 48000));
        File.WriteAllText(P("Emails/Kickoff meeting minutes.pdf"), new string('p', 312000));
        File.WriteAllText(P("Emails/Transmittal cover letter.docx"), "letter");
        File.WriteAllText(P("Emails/Panel layout markup.dwg"), "drawing");
        File.WriteAllText(P("Inputs/Single line diagram.pdf"), "same content in two places");
        t.Scans.Scan(p.Id);

        TrackedFile Named(string name) => t.Files.Files(p.Id).First(f => f.FileName == name);
        var folder = t.Files.Folders(p.Id).First(f => f.Name == "Emails");
        t.Notes.Add(p.Id, TargetType.Folder, folder.Id, "All project mails, sorted by who sent them. Save from Outlook into the matching sub-folder.");
        var register = Named("Correspondence register.xlsx");
        t.Notes.Add(p.Id, TargetType.File, register.Id, "Reply due Tuesday.");
        t.Notes.Add(p.Id, TargetType.File, register.Id, "Customer wants the cable route lengths added before approval.");
        t.Notes.Add(p.Id, TargetType.Project, p.Id, "Engineering VM: ask the team lead for access.");

        var list = t.Emails.List(p.Id);
        var first = list.First(e => e.Title.StartsWith("RE Cable"));
        var second = list.First(e => e.Id != first.Id);
        t.Emails.SetDetails(first.Id, EmailDirection.Received, new DateOnly(2026, 12, 1), null, null,
            "RE: Cable schedule comments", "Customer engineer <engineer@example.com>", "Project team <team@example.com>");
        t.Emails.SetDetails(second.Id, EmailDirection.Sent, new DateOnly(2026, 12, 3), mails.Id, first.Id,
            "Cable schedule revision B", "Project team <team@example.com>", "Customer engineer <engineer@example.com>");
        t.Notes.Add(p.Id, TargetType.Email, first.Id, "Customer wants route lengths on every cable before they approve.");
        t.Notes.Add(p.Id, TargetType.Email, second.Id, "Sent revision B with the route lengths. Waiting for approval.");

        var milestone = t.Milestones.Add(p.Id, "Design approval", 40, new DateOnly(2026, 12, 20));
        t.Tasks.Create(p.Id, "Update cable schedule", "Add route lengths", new DateOnly(2026, 12, 2), WorkStatus.InProgress, milestone.Id,
            new[] { register.Id });
        t.Tasks.Create(p.Id, "Check gland sizes", "", new DateOnly(2027, 1, 12), WorkStatus.Done, milestone.Id);
        t.Dates.Add(p.Id, "Inputs received", new DateOnly(2026, 11, 28), "First issue");

        File.Delete(P("Emails/Panel layout markup.dwg"));
        File.Copy(P("Inputs/Single line diagram.pdf"), P("Outputs/Single line diagram copy.pdf"));
        File.Delete(P("Inputs/Single line diagram.pdf"));
        t.Scans.Scan(p.Id);
        t.Scans.Scan(p.Id);
        return (p, template);
    }

    internal static void Pump(int milliseconds = 450)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(milliseconds) };
        timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
        System.Threading.Interlocked.Exchange(ref _pumped, Environment.TickCount64);
    }

    private static long _pumped = Environment.TickCount64;

    /// <summary>
    /// If the window's thread does not come back for 90 seconds, say what went wrong so far and stop, rather than
    /// let the run time out with nothing to show. An error that comes back on every layout pass can keep the
    /// thread busy so that Pump's timer never fires.
    /// </summary>
    private static void Watchdog()
    {
        System.Threading.Interlocked.Exchange(ref _pumped, Environment.TickCount64);
        // The work the window's thread is doing, innermost last, so that a hang can say where it is.
        var running = new List<DispatcherOperation>();
        var hooks = Dispatcher.CurrentDispatcher.Hooks;
        hooks.OperationStarted += (_, e) => { lock (running) running.Add(e.Operation); };
        hooks.OperationCompleted += (_, e) => { lock (running) running.Remove(e.Operation); };
        hooks.OperationAborted += (_, e) => { lock (running) running.Remove(e.Operation); };
        var method = typeof(DispatcherOperation).GetField("_method", BindingFlags.NonPublic | BindingFlags.Instance);
        string Describe(DispatcherOperation op)
        {
            if (method?.GetValue(op) is not Delegate d) return op.Priority + " (unknown)";
            var target = d.Target is null ? "" : $" on {d.Target.GetType().FullName}";
            return $"{op.Priority}: {d.Method.DeclaringType?.FullName}.{d.Method.Name}{target}";
        }
        new System.Threading.Thread(() =>
        {
            while (true)
            {
                System.Threading.Thread.Sleep(5000);
                if (Environment.TickCount64 - System.Threading.Interlocked.Read(ref _pumped) < 90_000) continue;
                Console.WriteLine("HANG     the window's thread has not come back for 90 s.");
                lock (running) foreach (var op in running) Console.WriteLine("HANG     in " + Describe(op));
                string[] seen;
                try { seen = Problems.ToArray(); } catch (Exception e) { seen = new[] { "(could not read the problems: " + e.Message + ")" }; }
                foreach (var problem in seen.Distinct().Take(10)) Console.WriteLine("PROBLEM  " + problem);
                Console.WriteLine($"{seen.Length} problem(s) before the hang.");
                Console.Out.Flush();
                Environment.Exit(2);
            }
        }) { IsBackground = true, Name = "Watchdog" }.Start();
    }

    private static void Save(Window window, string name)
    {
        Pump();
        SaveElement((FrameworkElement)window.Content, name, window.Background);
    }

    private static void SaveElement(FrameworkElement element, string name, Brush background)
    {
        var width = element.ActualWidth + element.Margin.Left + element.Margin.Right;
        var height = element.ActualHeight + element.Margin.Top + element.Margin.Bottom;
        if (width < 1 || height < 1) { Problems.Add(name + ": nothing to draw"); return; }
        var back = new DrawingVisual();
        using (var context = back.RenderOpen()) context.DrawRectangle(background, null, new Rect(0, 0, width, height));
        var picture = new RenderTargetBitmap((int)width, (int)height, 96, 96, PixelFormats.Pbgra32);
        picture.Render(back);
        picture.Render(element);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(picture));
        using var file = File.Create(Path.Combine(_output, name + ".png"));
        png.Save(file);
        Console.WriteLine($"saved  {name}  {(int)width}x{(int)height}");
        foreach (var line in Layout(element).Distinct().Take(25)) Console.WriteLine("       " + line);
    }

    /// <summary>Reports controls and text that do not fit: cut off, shortened with dots, or outside the window.</summary>
    private static IEnumerable<string> Layout(FrameworkElement root)
    {
        foreach (var scroll in Find<ScrollViewer>(root))
            if (scroll.IsVisible && scroll.ComputedHorizontalScrollBarVisibility == Visibility.Visible)
                yield return $"SIDEWAYS {scroll.TemplatedParent?.GetType().Name ?? "area"} needs {scroll.ExtentWidth:0}, shows {scroll.ViewportWidth:0}";
        foreach (var element in Find<FrameworkElement>(root))
        {
            if (element is not (TextBlock or ButtonBase or ComboBox or DatePicker or TextBox or DataGrid or ProgressBar)) continue;
            if (!element.IsVisible) continue;
            var what = element.GetType().Name + " " + element switch
            {
                TextBlock t => Quote(t.Text),
                ContentControl c when c.Content is string s => Quote(s),
                TextBox b => Quote(b.Text),
                _ => element.Name
            };
            var scrolls = false;
            for (var up = VisualTreeHelper.GetParent(element); up is not null && up != root; up = VisualTreeHelper.GetParent(up))
                if (up is ScrollViewer) scrolls = true;
            var size = $"{element.ActualWidth:0}x{element.ActualHeight:0}";

            if (element is TextBlock { Text.Length: > 0 } text)
            {
                if (text.ActualWidth < 1 || text.ActualHeight < 1) { yield return $"EMPTY    {what} {size}"; continue; }
                if (text.TextWrapping == TextWrapping.NoWrap)
                {
                    var full = new FormattedText(text.Text, System.Globalization.CultureInfo.CurrentCulture, text.FlowDirection,
                        new Typeface(text.FontFamily, text.FontStyle, text.FontWeight, text.FontStretch), text.FontSize, Brushes.Black, 1.0).Width;
                    if (full > text.ActualWidth + 2) yield return $"SHORT    {what} needs {full:0}, has {text.ActualWidth:0}";
                }
            }
            if (LayoutInformation.GetLayoutClip(element) is { } clip &&
                (clip.Bounds.Width < element.ActualWidth - 2 || clip.Bounds.Height < element.ActualHeight - 2))
                yield return $"CUT      {what} {size}, shows {clip.Bounds.Width:0}x{clip.Bounds.Height:0}";
            if (!scrolls)
            {
                var box = element.TransformToAncestor(root).TransformBounds(new Rect(element.RenderSize));
                if (box.Right > root.ActualWidth + 2 || box.Bottom > root.ActualHeight + 2)
                    yield return $"OUTSIDE  {what} ends at {box.Right:0},{box.Bottom:0} of {root.ActualWidth:0}x{root.ActualHeight:0}";
            }
        }
    }

    private static string Quote(string text) => "'" + (text.Length > 40 ? text[..40] + "..." : text).Replace("\r", " ").Replace("\n", " ") + "'";

    /// <summary>Opens a window that waits for an answer, takes its picture and closes it.</summary>
    /// <summary>The mail timeline: every mail is a bubble, sent ones above the line and received ones below.</summary>
    private static void CheckMails(Application app, Window window, Tracker t, Project project, EmailsView view)
    {
        var mails = t.Emails.List(project.Id);
        var bubbles = Field<Dictionary<long, Border>>(view, "_bubbles");
        if (bubbles.Count != mails.Count) Problems.Add($"Mail timeline: {bubbles.Count} bubbles for {mails.Count} mails.");
        foreach (var mail in mails.Where(m => bubbles.ContainsKey(m.Id)))
        {
            var row = Grid.GetRow((UIElement)bubbles[mail.Id].Parent);
            if ((mail.Direction == EmailDirection.Sent) != (row == 0))
                Problems.Add($"Mail timeline: {mail.Title} ({mail.Direction}) is on the wrong side of the line.");
        }
        // Where the two scroll bars meet, Windows paints a square that cuts the round corner of the card.
        var scroll = Field<ScrollViewer>(view, "_scroll");
        if (scroll.Template.FindName("Corner", scroll) is not System.Windows.Shapes.Shape corner) Console.WriteLine("MAILS    no corner between the scroll bars");
        else if (corner.Fill != Brushes.Transparent) Problems.Add("Mail timeline: the square between the scroll bars is painted over the corner of the card.");
        var sent = mails.First(m => m.Direction == EmailDirection.Sent);
        view.Select(sent.Id);
        Pump();
        if (Field<Grid>(view, "_timeline").Children.Count == 0) Problems.Add("Mail timeline is empty.");
        // The list of notes gets the room that is left, so when it has some, the box to write in fits above the button.
        var notes = Field<StackPanel>(Field<NotesPanel>(view, "_notes"), "_list");
        var room = ((FrameworkElement)notes.Parent).ActualHeight;
        if (room < 30) Problems.Add($"There is no room for notes beside the mail timeline ({room:0} left for the list).");
        else Console.WriteLine($"MAILS    {room:0} left for the notes of a mail");
        Dialog(app, window, "06b mail details window", () => Call(view, "EditDetails", t.Emails.List(project.Id).First(m => m.Id == sent.Id)));
        view.Select(sent.Id);
        Console.WriteLine($"MAILS    {bubbles.Count} on the timeline");

        // A mail saved into the mail folder from outside the app appears by itself, without a click.
        var before = bubbles.Count;
        File.WriteAllText(Path.Combine(t.Emails.EmailsFolder(project.Id)!.CurrentPath, "Saved from Outlook.eml"),
            "Subject: Saved from Outlook\r\nDate: Tue, 15 Dec 2026 10:00:00 +0000\r\n\r\nbody");
        var waited = 0;
        for (; waited < 150 && Field<Dictionary<long, Border>>(view, "_bubbles").Count == before; waited++) Pump(100);
        if (Field<Dictionary<long, Border>>(view, "_bubbles").Count != before + 1)
            Problems.Add("A mail saved into the mail folder did not appear on the timeline by itself.");
        else Console.WriteLine($"MAILS    a saved mail appeared by itself after {waited * 100} ms");
        // A mail that another program keeps open, and so cannot be read, still appears, with a note saying why.
        var kept = Path.Combine(t.Emails.EmailsFolder(project.Id)!.CurrentPath, "Kept open by Outlook.eml");
        File.WriteAllText(kept, "Subject: Kept open\r\nDate: Tue, 15 Dec 2026 11:00:00 +0000\r\n\r\nbody");
        File.SetLastWriteTimeUtc(kept, DateTime.UtcNow.AddMinutes(-5)); // test data only: saved a while ago
        using (new FileStream(kept, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Console.WriteLine("MAILS    a mail is kept open; waiting for it to appear");
            for (waited = 0; waited < 150 && Field<Dictionary<long, Border>>(view, "_bubbles").Count == before + 1; waited++) Pump(100);
            if (Field<Dictionary<long, Border>>(view, "_bubbles").Count != before + 2)
                Problems.Add("A mail kept open by another program did not appear on the timeline.");
            else Console.WriteLine($"MAILS    a mail kept open appeared after {waited * 100} ms");
            if (Field<TextBlock>(view, "_problems") is not { Visibility: Visibility.Visible } note || !note.Text.Contains("Kept open by Outlook.eml"))
                Problems.Add("The Emails tab does not say which mail could not be read.");
            Save(window, "06e mail kept open by another program");
        }
        var more = Find<Button>(view).First(b => (b.Content as string)?.StartsWith("More") == true);
        Click(more);
        Pump();
        SaveElement(more.ContextMenu!, "06d mail more menu", Brushes.White);
        more.ContextMenu!.IsOpen = false;
    }

    private static void Dialog(Application app, Window main, string name, Action open)
    {
        var seen = false;
        main.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
        {
            Pump();
            var dialog = app.Windows.OfType<Window>().LastOrDefault(w => w != main && w.IsVisible);
            if (dialog is null) return;
            seen = true;
            Save(dialog, name);
            dialog.Close();
        }));
        open();
        if (!seen) Problems.Add(name + ": the window did not open");
        Pump();
    }

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

    internal static T Field<T>(object owner, string name) =>
        (T)owner.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(owner)!;

    internal static void Call(object owner, string name, params object?[] arguments) =>
        owner.GetType().GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(owner, arguments);

    /// <summary>
    /// Drops down the calendar of the first date box on screen and saves it. Every day must show, in the ink of the theme.
    /// </summary>
    private static void SaveCalendar(Application app, Window window, string name)
    {
        var picker = Find<DatePicker>(window).FirstOrDefault(p => p.IsVisible);
        if (picker is null) { Problems.Add(name + ": no date box on screen"); return; }
        picker.IsDropDownOpen = true;
        Pump();
        try
        {
            if (picker.Template.FindName("PART_Popup", picker) is not Popup { Child: Calendar calendar })
            {
                Problems.Add(name + ": the calendar did not drop down");
                return;
            }
            var days = Find<CalendarDayButton>(calendar).Where(d => d.IsVisible).ToList();
            if (days.Count != 42) Problems.Add($"{name}: {days.Count} days show, not 42");
            var ink = (Color)app.Resources[Themes.Dark ? "Ink.Dark" : "Ink.Light"];
            var plain = days.FirstOrDefault(d => !d.IsInactive && !d.IsToday && !d.IsSelected);
            if (plain?.Foreground is not SolidColorBrush { Color: var c } || c != ink) Problems.Add(name + ": the days are not in the ink of the theme");
            if (calendar.Background is not SolidColorBrush { Color: var back } || back != (Color)app.Resources[Themes.Dark ? "Raised.Dark" : "Raised.Light"])
                Problems.Add(name + ": the calendar is not on the raised colour of the theme");
            SaveElement(calendar, name, window.Background);
        }
        finally
        {
            picker.IsDropDownOpen = false;
            Pump();
        }
    }

    /// <summary>Where a border sits, for a problem report: its own content, the parents above it, and whether its brush can change.</summary>
    private static string Describe(Decorator b, Brush? background)
    {
        var path = new List<string> { b.Child?.GetType().Name ?? "empty" };
        DependencyObject? at = b;
        for (var up = 0; up < 6 && (at = VisualTreeHelper.GetParent(at!)) is not null; up++)
            path.Add(at is FrameworkElement { Name.Length: > 0 } named ? $"{at.GetType().Name} {named.Name}" : at.GetType().Name);
        var templated = b.TemplatedParent is null ? "" : $", in the template of {b.TemplatedParent.GetType().Name}";
        var brush = background is { IsFrozen: true } ? "fixed brush" : "brush that can change";
        return $"{string.Join(" < ", path)}{templated}, {b.ActualWidth:0}x{b.ActualHeight:0}, {brush}";
    }

    internal static IEnumerable<T> Find<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T found) yield return found;
            foreach (var deeper in Find<T>(child)) yield return deeper;
        }
    }

    private sealed class Collector : TraceListener
    {
        public override void Write(string? message) { }
        public override void WriteLine(string? message) { if (message is not null) BindingWarnings.Add(message); }
    }
}
