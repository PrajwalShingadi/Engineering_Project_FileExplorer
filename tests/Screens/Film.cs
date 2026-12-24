using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ProjectFileTracker.Core;
using ProjectFileTracker.Core.Services;
using ProjectFileTracker.Desktop;

/// <summary>
/// The shots for the short videos: the real app in dark mode, used step by step on the made-up projects of
/// <see cref="Showcase"/>. Every shot is a picture at four times the usual sharpness, holding only what changed since the shot
/// before it, and the place of what is clicked. tools/film.py joins them into videos.
/// Run with the "films" switch of the Windows build check.
/// </summary>
internal static class Film
{
    private const int Sharp = 4;
    private static string _output = "", _film = "";
    private static int _shot, _width, _height;
    private static byte[]? _before;
    private static MainWindow _window = null!;
    private static MapView _map = null!;
    private static TabControl _tabs = null!;
    private static Tracker _tracker = null!;
    private static Project _project = null!;

    public static void Run(string work, string output)
    {
        _output = output;
        Themes.Choose(ThemeChoice.Dark);
        Scene(work, "tour", false, Tour);
        Scene(work, "rename", false, Rename);
        Scene(work, "progress", false, OnPlan);
        Scene(work, "mails", false, Mails);
        Scene(work, "time", false, Hours);
    }

    /// <summary>One film: its own database and folders, so that no film sees what another one changed.</summary>
    private static void Scene(string work, string film, bool timer, Action play)
    {
        Showcase.Clear();
        _film = film;
        _shot = 0;
        _before = null;
        using var tracker = _tracker = new Tracker(Path.Combine(work, film, "tracker.db"));
        _project = Showcase.Projects(tracker, timer);
        using var watch = new WatchService(tracker);
        _window = new MainWindow(tracker, watch, null) { WindowStartupLocation = WindowStartupLocation.Manual, Left = 0, Top = 0, Width = 1456, Height = 960 };
        // The app fits its letters to the points of a normal screen. Filmed larger, they would only be blown up.
        TextOptions.SetTextFormattingMode(_window, TextFormattingMode.Ideal);
        _window.Show();
        Program.Pump(2500);
        _map = Program.Find<MapView>(_window).First();
        _tabs = Program.Field<TabControl>(_window, "_tabs");
        Program.Field<ProjectBar>(_window, "_projectBar").Choose(_project.Id);
        Program.Pump();
        Program.Call(_window, "ShowPlaces", false);
        Program.Pump();
        play();
        _window.Close();
        Program.Pump(300);
    }

    // ---- the films ----

    private static void Tour()
    {
        _map.FoldAll(_project.Id, false);
        Press(_project.Name);
        Shoot("closed", Nodes);
        Press(_project.Name);
        Shoot("folders", Nodes);
        foreach (var folder in new[] { "Outputs", "Notes", "Inputs", "Emails", "Q&A" })
        {
            Press(folder);
            Shoot("open " + folder, Nodes);
        }
        Choose("Cable schedule rev C.xlsx");
        var notes = Program.Find<NotesPanel>(_window).First(n => n.IsVisible);
        var draft = Program.Field<TextBox>(notes, "_draft");
        var add = Program.Field<Button>(notes, "_add");
        Shoot("file", () => { Nodes(); Mark("draft", draft); Mark("add", add); Mark("notes", notes); });
        const string words = "Trench drawing is in. Rows 40 to 52 can go.";
        for (var i = 1; i <= words.Length; i++)
        {
            draft.Text = words[..i];
            Shoot("type", null, 60);
        }
        add.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Shoot("noted", () => Mark("notes", notes));

        Tab(2);
        var mails = (EmailsView)((TabItem)_tabs.SelectedItem).Tag;
        mails.Select(_tracker.Emails.List(_project.Id).First(m => m.Title.Contains("rev B - approved")).Id);
        Program.Pump(300);
        Program.Field<ScrollViewer>(mails, "_scroll").ScrollToHorizontalOffset(4.5 * 250);
        Shoot("mails", Bar);
        Tab(3);
        Shoot("tasks", Bar);
        Tab(4);
        Shoot("progress", Bar);
        Tab(5);
        Shoot("time", Bar);
        var box = Program.Field<ProjectBar>(_window, "_projectBar");
        box.Choose(box.Projects.First(c => c.Text == "All projects").Value);
        Program.Pump();
        Tab(1);
        Shoot("all", Bar);
    }

    private static void Rename()
    {
        foreach (var name in new[] { "Customer to us", "Us to customer", "Vendors", "Site photos" }) Close(name);
        var file = _tracker.Files.Files(_project.Id).First(f => f.FileName == "Panel layout rev B.dwg");
        var details = Program.Find<DetailsPanel>(_window).First();
        var history = Program.Field<RadioButton>(details, "_historyChoice");
        var notes = Program.Field<RadioButton>(details, "_notesChoice");
        void Look(string name)
        {
            notes.IsChecked = true;
            Shoot(name + " notes", () => { Nodes(); Mark("notes", Program.Find<NotesPanel>(details).First()); Mark("history", history); });
            history.IsChecked = true;
            Shoot(name + " history", () => { Nodes(); Mark("notes", Program.Field<ScrollViewer>(details, "_historyScroll")); });
        }
        void Check()
        {
            Program.Call(_window, "CheckNow", _project.Id);
            Program.Pump(2500);
            _map.Select(new MapKey(_project.Id, TargetType.File, file.Id));
            Program.Pump();
        }
        _map.Select(new MapKey(_project.Id, TargetType.File, file.Id));
        Look("before");
        // What File Explorer does: the app is not told, it finds out.
        var outputs = Path.Combine(_project.RootPath, "Outputs");
        File.Move(Path.Combine(outputs, "Panel layout rev B.dwg"), Path.Combine(outputs, "Panel layout - approved.dwg"));
        Check();
        Look("renamed");
        Directory.CreateDirectory(Path.Combine(outputs, "Issued"));
        File.Move(Path.Combine(outputs, "Panel layout - approved.dwg"), Path.Combine(outputs, "Issued", "Panel layout - approved.dwg"));
        Check();
        Look("moved");
    }

    private static void OnPlan()
    {
        Tab(4);
        var progress = (ProgressView)((TabItem)_tabs.SelectedItem).Tag;
        progress.Select(_tracker.Milestones.List(_project.Id).First(m => m.Name == "Factory test").Id);
        Program.Pump(300);
        CheckBox Box(string task) => Program.Find<CheckBox>(progress).First(c => c.Parent is DockPanel line && line.Children.OfType<TextBlock>().Any(t => t.Text == task));
        Button Reached() => Program.Find<Button>(progress).First(b => b.Content as string == "✓  Mark reached today");
        var tasks = new[] { "Relay settings file", "Answer the query on spare cores", "Control wiring diagram" };
        void Places()
        {
            Bar();
            foreach (var t in tasks) Mark(t, Box(t));
        }
        Program.Find<ScrollViewer>(progress).First().ScrollToTop();
        Shoot("start", () => { Places(); Mark("reached", Reached()); });
        foreach (var task in tasks)
        {
            Box(task).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Program.Pump();
            Program.Find<ScrollViewer>(progress).First().ScrollToTop();
            Shoot("done " + task, () => { Places(); Mark("reached", Reached()); });
        }
        Reached().RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Program.Pump();
        Program.Find<ScrollViewer>(progress).First().ScrollToTop();
        Shoot("reached", Bar);
        Tab(1);
        Shoot("overview", Bar);
    }

    private static void Mails()
    {
        Tab(2);
        var mails = (EmailsView)((TabItem)_tabs.SelectedItem).Tag;
        var scroll = Program.Field<ScrollViewer>(mails, "_scroll");
        var line = Program.Field<Grid>(mails, "_timeline");
        scroll.HorizontalScrollBarVisibility = scroll.VerticalScrollBarVisibility = ScrollBarVisibility.Hidden;
        var all = _tracker.Emails.List(_project.Id);
        foreach (var mail in all)
        {
            mails.Select(mail.Id);
            Program.Pump(300);
            scroll.ScrollToHorizontalOffset(0);
            scroll.ScrollToVerticalOffset(0);
            Program.Pump();
            // The whole timeline as one long picture, and the screen without it: the video glides along it.
            line.Opacity = 1;
            Save(Picture(line, (int)(line.ActualWidth + line.Margin.Left + line.Margin.Right), (int)(line.ActualHeight + line.Margin.Top + line.Margin.Bottom)),
                $"{_film}.line-{_shot:000}.png");
            line.Opacity = 0;
            Shoot("mail", () =>
            {
                Bar();
                Mark("scroll", scroll);
                foreach (var (id, bubble) in Program.Field<System.Collections.Generic.Dictionary<long, Border>>(mails, "_bubbles"))
                    Mark("bubble " + all.First(m => m.Id == id).Title, bubble);
            });
            line.Opacity = 1;
        }
    }

    private static void Hours()
    {
        Tab(3);
        var tasks = (TasksView)((TabItem)_tabs.SelectedItem).Tag;
        var task = _tracker.Tasks.List(_project.Id).First(t => t.Title == "Control wiring diagram");
        tasks.Select(task.Id);
        Program.Pump();
        var start = Program.Find<Button>(tasks).First(b => b.Content as string == "▶  Start timer");
        Shoot("tasks", () => { Bar(); Mark("start", start); });
        start.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        for (var second = 0; second < 6; second++) Shoot("running", second == 0 ? Bar : null, 600);
        Tab(5);
        var sheet = (TimesheetView)((TabItem)_tabs.SelectedItem).Tag;
        var ranges = Program.Find<RadioButton>(sheet).Where(r => r.GroupName == "TimesheetRange").ToList();
        void Places()
        {
            Bar();
            foreach (var r in ranges) Mark((string)r.Content, r);
            Mark("export", Program.Find<Button>(sheet).First(b => b.IsVisible && Program.Find<TextBlock>(b).Any(t => t.Text.Contains("Export"))));
        }
        Shoot("week", Places);
        ranges[1].IsChecked = true;
        Shoot("month", Places);
        var box = Program.Field<ProjectBar>(_window, "_projectBar");
        box.Choose(box.Projects.First(c => c.Text == "All projects").Value);
        Program.Pump();
        ranges[0].IsChecked = true;
        Shoot("all week", Places);
    }

    // ---- using the app ----

    private static void Tab(int index)
    {
        _tabs.SelectedIndex = index;
        Program.Pump(900);
    }

    private static MapCanvas Canvas => Program.Find<MapCanvas>(_window).First();

    private static int Node(string name) => Canvas.Map.Nodes.FindIndex(n => n.Branch.Entry.Name == name);

    /// <summary>Clicks the arrow of a project or folder on the map.</summary>
    private static void Press(string name)
    {
        Program.Call(_map, "Click", Node(name), 1, true);
        Program.Pump(250);
    }

    private static void Choose(string name)
    {
        Program.Call(_map, "Click", Node(name), 1, false);
        Program.Pump(250);
    }

    private static void Close(string folder) => Press(folder);

    // ---- the camera ----

    /// <summary>Saves what changed on the window since the shot before, and where the things are that <paramref name="marks"/> names.</summary>
    private static void Shoot(string name, Action? marks, int settle = 700)
    {
        Program.Pump(settle);
        var element = (FrameworkElement)_window.Content;
        var picture = Picture(element, (int)(element.ActualWidth + element.Margin.Left + element.Margin.Right),
            (int)(element.ActualHeight + element.Margin.Top + element.Margin.Bottom), _window.Background);
        (_width, _height) = (picture.PixelWidth, picture.PixelHeight);
        var pixels = new byte[_width * _height * 4];
        picture.CopyPixels(pixels, _width * 4, 0);
        var part = _before is null ? new Int32Rect(0, 0, _width, _height) : Changed(_before, pixels);
        _before = pixels;
        Console.WriteLine($"SHOT {_film}|{_shot:000}|{name}|{part.X}|{part.Y}|{part.Width}|{part.Height}|{_width}|{_height}");
        if (part.Width > 0) Save(new CroppedBitmap(picture, part), $"{_film}.{_shot:000}.png");
        marks?.Invoke();
        _shot++;
    }

    private static Int32Rect Changed(byte[] before, byte[] now)
    {
        int left = _width, right = -1, top = _height, bottom = -1;
        var stride = _width * 4;
        for (var y = 0; y < _height; y++)
        {
            var a = before.AsSpan(y * stride, stride);
            var b = now.AsSpan(y * stride, stride);
            var first = a.CommonPrefixLength(b);
            if (first == stride) continue;
            var last = stride - 1;
            while (a[last] == b[last]) last--;
            left = Math.Min(left, first / 4);
            right = Math.Max(right, last / 4);
            top = Math.Min(top, y);
            bottom = y;
        }
        return right < 0 ? Int32Rect.Empty : new Int32Rect(left, top, right - left + 1, bottom - top + 1);
    }

    private static RenderTargetBitmap Picture(FrameworkElement element, int width, int height, Brush? back = null)
    {
        var picture = new RenderTargetBitmap(width * Sharp, height * Sharp, 96 * Sharp, 96 * Sharp, PixelFormats.Pbgra32);
        if (back is not null)
        {
            var under = new DrawingVisual();
            using (var context = under.RenderOpen()) context.DrawRectangle(back, null, new Rect(0, 0, width, height));
            picture.Render(under);
        }
        picture.Render(element);
        return picture;
    }

    private static void Save(BitmapSource picture, string file)
    {
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(picture));
        using var stream = File.Create(Path.Combine(_output, file));
        png.Save(stream);
    }

    private static void Mark(string name, FrameworkElement element)
    {
        var at = element.TransformToAncestor((Visual)_window.Content).TransformBounds(new Rect(0, 0, element.ActualWidth, element.ActualHeight));
        var margin = ((FrameworkElement)_window.Content).Margin;
        at.Offset(margin.Left, margin.Top);
        Mark(name, at);
    }

    private static void Mark(string name, Rect at) =>
        Console.WriteLine(FormattableString.Invariant($"MARK {_film}|{_shot:000}|{name}|{at.X:0.#}|{at.Y:0.#}|{at.Width:0.#}|{at.Height:0.#}"));

    private static void Bar()
    {
        foreach (var tab in Program.Find<TabBar>(_window).First().Tabs()) Mark("tab " + System.Windows.Automation.AutomationProperties.GetName(tab), tab);
    }

    private static System.Collections.Generic.IEnumerable<RadioButton> Tabs(this TabBar bar) => Program.Find<RadioButton>(bar);

    private static void Nodes()
    {
        Bar();
        var canvas = Canvas;
        var to = canvas.TransformToAncestor((Visual)_window.Content);
        var margin = ((FrameworkElement)_window.Content).Margin;
        for (var i = 0; i < canvas.Map.Nodes.Count; i++)
        {
            var at = to.TransformBounds(canvas.Place(i));
            at.Offset(margin.Left, margin.Top);
            Mark("node " + canvas.Map.Nodes[i].Branch.Entry.Name, at);
        }
    }
}
