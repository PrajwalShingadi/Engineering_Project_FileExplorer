// Creates folders through the real window on Windows, with file watching on, and measures how long
// the window stops answering. Run with:  dotnet run --project tests/Screens -- out freeze
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using ProjectFileTracker.Core;
using ProjectFileTracker.Core.Services;
using ProjectFileTracker.Desktop;

internal static class Freeze
{
    private const int LimitMilliseconds = 1500;
    private static long _worst;
    private static readonly Stopwatch Since = Stopwatch.StartNew();

    public static void Run(Application app, string work, List<string> problems)
    {
        using var tracker = new Tracker(Path.Combine(work, "db", "tracker.db"));
        var small = tracker.Projects.Create("Small project", Path.Combine(work, "Small project"));
        using var watch = new WatchService(tracker);
        var since = Since;
        tracker.Scans.BeforeApply = id => Console.WriteLine($"         {Since.Elapsed.TotalSeconds,6:0.0}s saving results of project {id}");
        watch.Scanned += (id, r) => Console.WriteLine($"         {since.Elapsed.TotalSeconds,6:0.0}s checked project {id}: changed {r.Changed}, retry {r.Retry}");
        watch.Failed += (id, e) => Console.WriteLine($"PROBLEM  check of project {id} failed: {e.Message}");
        Ui.ErrorHook = e => { Console.WriteLine("PROBLEM  " + e); problems.Add(e.Message); };
        var window = new MainWindow(tracker, watch, null) { WindowStartupLocation = WindowStartupLocation.Manual, Left = 0, Top = 0 };
        window.Show();
        Program.Pump(3000);
        using var heartbeat = new Heartbeat(window.Dispatcher);

        Measure("three folders one after another", problems, () =>
        {
            for (var i = 1; i <= 3; i++) NewFolder(app, window, small, "In app " + i);
            Program.Pump(5000);
        });

        Measure("folder made and renamed outside the app", problems, () =>
        {
            var made = Path.Combine(small.RootPath, "New folder");
            Directory.CreateDirectory(made);
            Program.Pump(2500);
            Directory.Move(made, Path.Combine(small.RootPath, "Renamed outside"));
            Program.Pump(5000);
        });

        // A project like a real one: many files and a few very large ones.
        var root = Path.Combine(work, "Large project");
        for (var d = 0; d < 40; d++)
        {
            var folder = Directory.CreateDirectory(Path.Combine(root, "Area " + d, "Drawings")).FullName;
            for (var f = 0; f < 100; f++) File.WriteAllText(Path.Combine(folder, $"Document {f}.pdf"), $"{d} {f}");
        }
        for (var i = 0; i < 3; i++)
        {
            using var big = File.Create(Path.Combine(root, $"Backup {i}.zip"));
            big.SetLength(1_500_000_000);
        }
        var large = tracker.Projects.Create("Large project", root);

        Measure("new folder while a large project is being checked", problems, () =>
        {
            Program.Call(window, "RefreshAll"); // starts watching the large project and checks it
            Program.Pump(1500);
            var clock = Stopwatch.StartNew();
            NewFolder(app, window, small, "While checking another");
            Console.WriteLine($"         in another project: {clock.ElapsedMilliseconds} ms");
            Program.Find<MapView>(window).First().Select(new MapKey(large.Id, TargetType.Project, large.Id), true);
            Program.Pump(200);
            clock.Restart();
            NewFolder(app, window, large, "While checking this one");
            Console.WriteLine($"         in the large project: {clock.ElapsedMilliseconds} ms");
            Program.Pump(25000); // let the check finish while the window is being watched
            clock.Restart();
            Program.Call(window, "RefreshView");
            Console.WriteLine($"         redrawing the large project: {clock.ElapsedMilliseconds} ms");
        });

        Measure("moving around a large map", problems, () =>
        {
            var map = Program.Find<MapView>(window).First();
            var canvas = Program.Find<MapCanvas>(window).First();
            Console.WriteLine($"         {canvas.Map.Nodes.Count} items on the map while its big folders are closed");
            if (canvas.Map.Nodes.Count > 400) problems.Add("Big folders did not start closed.");
            Program.Pump(300);
            var watch = Stopwatch.StartNew();
            map.FoldAll(large.Id, true);
            Console.WriteLine($"         opening every folder: {watch.ElapsedMilliseconds} ms");
            Console.WriteLine($"         {canvas.Map.Nodes.Count} items on the map, {canvas.ActualWidth:0}x{canvas.ActualHeight:0}");
            if (canvas.Map.Nodes.Count < 4000) problems.Add("The large project is not fully on the map.");
            var scroll = Program.Find<ScrollViewer>(map).First();
            for (var step = 1; step <= 40; step++)
            {
                scroll.ScrollToVerticalOffset(scroll.ScrollableHeight * step / 40);
                Program.Pump(30);
            }
            Program.Call(map, "Zoom", 0.5, new Point(200, 200));
            Program.Pump(500);
            Program.Call(map, "Zoom", 1.0, new Point());
            var closing = Stopwatch.StartNew();
            Program.Call(map, "Toggle", large.Id);
            Program.Pump(200);
            Program.Call(map, "Toggle", large.Id);
            Console.WriteLine($"         closing and opening it: {closing.ElapsedMilliseconds - 200} ms");
        });

        Measure("copying 4,000 files with the toolbar", problems, () =>
        {
            var map = Program.Find<MapView>(window).First();
            var list = new System.Collections.Specialized.StringCollection();
            list.AddRange(Directory.GetDirectories(root, "Area *"));
            Clipboard.SetFileDropList(list);
            var target = tracker.Files.Folders(small.Id).First(f => f.Name == "Outputs");
            map.Select(new MapKey(small.Id, TargetType.Folder, target.Id));
            Program.Pump(300);
            var clock = Stopwatch.StartNew();
            map.PasteHere();
            if (!map.Busy) problems.Add("Pasting did not start.");
            while (map.Busy && clock.Elapsed.TotalSeconds < 150) Program.Pump(200);
            if (map.Busy) { Console.WriteLine("PROBLEM  pasting did not finish"); Environment.Exit(5); }
            Program.Pump(1000);
            var arrived = Directory.GetFiles(target.CurrentPath, "*", SearchOption.AllDirectories).Length;
            Console.WriteLine($"         {arrived} files pasted in {clock.Elapsed.TotalSeconds:0.0} s");
            if (arrived != 4000) problems.Add("Not every file arrived: " + arrived);
        });

        // A slow disk can make the save of a check take many seconds. The window must go on showing and moving.
        Measure("looking around while a check is slow to save", problems, () =>
        {
            var db = tracker.Db;
            using var saving = new ManualResetEventSlim();
            using var looked = new ManualResetEventSlim();
            var gaveUp = false;
            // Holds what the save of a check holds, until the window has been tried.
            var save = new Thread(() =>
            {
                lock (db.FileGate)
                    db.Transaction(() =>
                    {
                        db.Execute("UPDATE Project SET Name=Name");
                        saving.Set();
                        gaveUp = !looked.Wait(TimeSpan.FromSeconds(30));
                    });
            });
            save.Start();
            saving.Wait();
            var tabs = Program.Field<TabControl>(window, "_tabs");
            foreach (TabItem tab in tabs.Items)
            {
                tabs.SelectedItem = tab;
                Program.Pump(200);
            }
            tabs.SelectedIndex = 0;
            Program.Pump(200);
            var map = Program.Find<MapView>(window).First();
            map.Select(new MapKey(small.Id, TargetType.Project, small.Id), true);
            Program.Pump(200);
            map.Select(new MapKey(large.Id, TargetType.Project, large.Id), true);
            Program.Pump(200);
            Program.Call(window, "RefreshView");
            Program.Pump(200);
            looked.Set();
            save.Join();
            if (gaveUp) problems.Add("The window waited for a save before it could be used.");
        });

        Speed(tracker, large, root, problems);

        // Everything made above must end up recorded once, and nothing marked Missing.
        var done = Stopwatch.StartNew();
        tracker.Scans.Scan(large.Id, false);
        tracker.Scans.Scan(small.Id, false);
        Console.WriteLine($"         full check afterwards: {done.ElapsedMilliseconds} ms");
        // Fingerprints are read in the background, with the window in use meanwhile.
        bool Unread() => new[] { small, large }.Any(p => tracker.Files.Files(p.Id).Any(f => f.Status == ItemStatus.Present && f.SizeBytes > 0 && f.Sha256 is null));
        while (Unread() && done.Elapsed.TotalSeconds < 120) Program.Pump(500);
        Console.WriteLine($"         every fingerprint read {done.Elapsed.TotalSeconds:0.0} s after that check started");
        if (Unread()) problems.Add("Some files still have no fingerprint two minutes after a full check.");
        foreach (var project in new[] { small, large })
        {
            var folders = tracker.Files.Folders(project.Id);
            foreach (var twice in folders.GroupBy(f => f.CurrentPath, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
                problems.Add("Folder recorded more than once: " + twice.Key);
            foreach (var lost in folders.Where(f => f.Status == ItemStatus.Missing))
                problems.Add("Folder wrongly Missing: " + lost.CurrentPath);
        }
        if (tracker.Files.Folders(small.Id).All(f => f.Name != "While checking another")) problems.Add("The new folder was not recorded.");
        if (tracker.Files.Folders(large.Id).All(f => f.Name != "While checking this one")) problems.Add("The new folder was not recorded.");

        if (PrepareMatch(tracker, small, problems))
            Measure("answering a match question", problems, () => AnswerMatch(app, window, tracker, small, problems));

        foreach (var file in Directory.GetFiles(root, "*.zip"))
            File.SetLastWriteTimeUtc(file, DateTime.UtcNow); // so that the next check has to read them again
        Program.Call(window, "CheckNow", large.Id);
        Program.Pump(1500);
        var closing = Stopwatch.StartNew();
        window.Close();
        var closed = closing.ElapsedMilliseconds;
        watch.Dispose();
        Console.WriteLine($"         closing during a check: {closing.ElapsedMilliseconds} ms (window {closed} ms)");
        if (closing.ElapsedMilliseconds > 3000) problems.Add("Closing waited for the check to finish.");
    }

    /// <summary>
    /// The app against the work File Explorer has to do for the same job: read the folders from the disk.
    /// This is not File Explorer itself (its window cannot be timed here), but it is the part it cannot skip.
    /// </summary>
    private static void Speed(Tracker t, Project large, string root, List<string> problems)
    {
        static double Best(Action action)
        {
            action(); // the first run only warms things up
            var times = new List<double>();
            for (var i = 0; i < 5; i++)
            {
                var clock = Stopwatch.StartNew();
                action();
                times.Add(clock.Elapsed.TotalMilliseconds);
            }
            times.Sort();
            return times[2]; // the middle one
        }
        void Report(string what, double app, double disk)
        {
            var faster = (1 - app / disk) * 100;
            Console.WriteLine($"SPEED    {what}: app {app:0.0} ms, disk {disk:0.0} ms, {faster:0}% faster");
        }
        var small = new FoldState();
        var layoutSize = 0;
        Report("showing a whole project (4,100 items)",
            Best(() => layoutSize = MapLayout.Arrange(new[] { t.Browse.Map(large, true, small) }).Nodes.Count),
            Best(() => layoutSize = Directory.EnumerateFileSystemEntries(root, "*", SearchOption.AllDirectories)
                .Select(p => new FileInfo(p)).Count(i => i.Exists || (i.Attributes & FileAttributes.Directory) != 0)));
        Report("finding a file by part of its name",
            Best(() => layoutSize = t.Search.Search("Document 77", large.Id).Hits.Count),
            Best(() => layoutSize = Directory.EnumerateFiles(root, "*Document 77*", SearchOption.AllDirectories).Count()));
        var deep = Path.Combine(root, "Area 39", "Drawings", "Document 99.pdf");
        var record = t.Files.Files(large.Id).First(f => PathUtil.Same(f.CurrentPath, deep));
        Report("reaching a file three folders down",
            Best(() => layoutSize = t.Browse.Map(large, true, new FoldState()) is { } m
                ? MapLayout.Arrange(new[] { m }).IndexOf(new MapKey(large.Id, TargetType.File, record.Id)) : 0),
            Best(() => layoutSize = Directory.EnumerateFileSystemEntries(root).Count()
                + Directory.EnumerateFileSystemEntries(Path.Combine(root, "Area 39")).Count()
                + Directory.EnumerateFileSystemEntries(Path.GetDirectoryName(deep)!).Count()));
        var reading = Best(() => layoutSize = DiskReader.Scan(root).Items.Count);
        var oneGo = typeof(DiskReader).GetMethod("TryReadFolder", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!
            .Invoke(null, new object[] { root, new List<DiskItem>(), new List<(string, string)>() });
        Console.WriteLine($"         reading the folders: {reading:0.0} ms, one call per folder: {oneGo}");
        var before = t.Scans.BeforeApply;
        for (var i = 0; i < 3; i++)
        {
            var lap = Stopwatch.StartNew();
            double toApply = 0;
            t.Scans.BeforeApply = _ => toApply = lap.Elapsed.TotalMilliseconds;
            t.Scans.Scan(large.Id, false);
            Console.WriteLine($"         check: {toApply:0} ms to read and match, {lap.Elapsed.TotalMilliseconds - toApply:0} ms to save");
        }
        t.Scans.BeforeApply = before;
        Report("checking a project where nothing changed",
            Best(() => t.Scans.Scan(large.Id, false)),
            Best(() => layoutSize = Directory.EnumerateFileSystemEntries(root, "*", SearchOption.AllDirectories)
                .Select(p => new FileInfo(p)).Count(i => i.Exists || (i.Attributes & FileAttributes.Directory) != 0)));
        if (layoutSize < 0) Console.WriteLine();
    }

    private static bool PrepareMatch(Tracker tracker, Project project, List<string> problems)
    {
        var first = Path.Combine(project.RootPath, "Inputs", "original.txt");
        File.WriteAllText(first, "the same content");
        tracker.Scans.Scan(project.Id);
        File.Copy(first, Path.Combine(project.RootPath, "Inputs", "copy.txt"));
        File.Delete(first);
        tracker.Scans.Scan(project.Id);
        if (tracker.Matches.Pending(project.Id).Count == 1) return true;
        problems.Add("No match question to answer.");
        return false;
    }

    private static void AnswerMatch(Application app, Window main, Tracker tracker, Project project, List<string> problems)
    {
        main.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
        {
            Program.Pump(700);
            var dialog = app.Windows.OfType<Window>().Last(w => w != main && w.IsVisible);
            Program.Find<Button>(dialog).First(b => b.Content as string == "Same file, link it")
                .RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Program.Pump(5000);
            if (!dialog.IsVisible) return;
            problems.Add("The match window did not close after the answer.");
            dialog.Close();
        }));
        new MatchDialog(Program.Field<Session>(main, "_session"), project.Id).ShowDialog();
        if (tracker.Matches.Pending(project.Id).Count != 0) problems.Add("The match answer was not saved.");
    }

    private static void Measure(string name, List<string> problems, Action action)
    {
        Program.Pump(500); // so that the test's own preparation is not counted
        Interlocked.Exchange(ref _worst, 0);
        action();
        Program.Pump(500);
        var worst = Interlocked.Read(ref _worst);
        Console.WriteLine($"STALL    {name}: longest pause {worst} ms");
        if (worst > LimitMilliseconds) problems.Add($"The window stopped answering for {worst} ms: {name}");
    }

    /// <summary>Does what the user does: opens "New folder", types a name and presses Create.</summary>
    private static void NewFolder(Application app, Window main, Project project, string name)
    {
        var pressed = false;
        main.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
        {
            Console.WriteLine($"         window open for \"{name}\"");
            Program.Pump(200);
            var dialog = app.Windows.OfType<Window>().Last(w => w != main && w.IsVisible);
            Program.Find<TextBox>(dialog).First().Text = name;
            pressed = true;
            Program.Find<Button>(dialog).First(b => b.Content as string == "Create").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Console.WriteLine($"         Create pressed for \"{name}\", window still open: {dialog.IsVisible}");
        }));
        var stuck = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromSeconds(60) };
        stuck.Tick += (_, _) =>
        {
            stuck.Stop();
            Console.WriteLine($"PROBLEM  \"{name}\" did not finish in 60 s. Create pressed: {pressed}. Open windows: " +
                              string.Join(", ", app.Windows.OfType<Window>().Where(w => w.IsVisible).Select(w => w.Title)));
            Environment.Exit(3);
        };
        stuck.Start();
        var map = Program.Find<MapView>(main).First();
        Program.Call(map, "NewFolder", project.Id, project.RootPath);
        stuck.Stop();
        Console.WriteLine($"         \"{name}\" returned");
        if (!pressed) throw new InvalidOperationException("The New folder window did not open.");
        Program.Pump(300);
    }

    /// <summary>Asks the window to answer ten times a second, from another thread, and keeps the longest wait.</summary>
    private sealed class Heartbeat : IDisposable
    {
        private volatile bool _stop;

        public Heartbeat(Dispatcher window)
        {
            new Thread(() =>
            {
                while (!_stop)
                {
                    var clock = Stopwatch.StartNew();
                    var answered = window.BeginInvoke(DispatcherPriority.Input, new Action(() => { }));
                    while (answered.Wait(TimeSpan.FromMilliseconds(100)) != DispatcherOperationStatus.Completed && !_stop)
                    {
                        Longest(clock.ElapsedMilliseconds);
                        if (clock.ElapsedMilliseconds < 90_000) continue;
                        Console.WriteLine("PROBLEM  The window has not answered for 90 seconds.");
                        Environment.Exit(2);
                    }
                    Longest(clock.ElapsedMilliseconds);
                    if (clock.ElapsedMilliseconds > 300)
                        Console.WriteLine($"         {Since.Elapsed.TotalSeconds,6:0.0}s the window answered after {clock.ElapsedMilliseconds} ms (full memory clean-ups so far: {GC.CollectionCount(2)})");
                    Thread.Sleep(100);
                }
            }) { IsBackground = true }.Start();
        }

        private static void Longest(long value)
        {
            if (value > Interlocked.Read(ref _worst)) Interlocked.Exchange(ref _worst, value);
        }

        public void Dispose() => _stop = true;
    }
}
