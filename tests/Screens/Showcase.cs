using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ProjectFileTracker.Core;
using ProjectFileTracker.Core.Services;
using ProjectFileTracker.Desktop;

/// <summary>
/// The pictures for the front page (docs/images): the real app at twice the usual sharpness, with three made-up projects
/// in the middle of their work. Every project, person and address in it is invented.
/// Run with the "pictures" switch of the Windows build check.
/// </summary>
internal static class Showcase
{
    // Shown in the app, so not a temporary folder. It is made on the build server's own disk.
    private const string Home = @"C:\Projects";
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.Today);

    public static void Run(string work, string output)
    {
        Clear();
        using var tracker = new Tracker(Path.Combine(work, "db", "tracker.db"));
        var project = Projects(tracker, true);

        using var watch = new WatchService(tracker);
        var window = new MainWindow(tracker, watch, null)
        {
            WindowStartupLocation = WindowStartupLocation.Manual, Left = 0, Top = 0, Width = 1456, Height = 860
        };
        window.Show();
        Program.Pump(2500);
        var map = Program.Find<MapView>(window).First();
        var tabs = Program.Field<TabControl>(window, "_tabs");
        var box = Program.Field<ProjectBar>(window, "_projectBar");
        box.Choose(project.Id);
        Program.Pump();
        Program.Call(window, "ShowPlaces", false);
        // The mails have their own tab: with their folders closed, the whole project fits on the map.
        var canvas = Program.Find<MapCanvas>(window).First();
        foreach (var name in new[] { "Customer to us", "Us to customer", "Vendors", "Site photos" })
        {
            Program.Call(map, "Click", canvas.Map.Nodes.FindIndex(n => n.Branch.Entry.IsFolder && n.Branch.Entry.Name == name), 1, true);
            Program.Pump(200);
        }
        var schedule = tracker.Files.Files(project.Id).First(f => f.FileName == "Cable schedule rev C.xlsx");
        map.Select(new MapKey(project.Id, TargetType.File, schedule.Id));
        Program.Pump(1200);

        void Take(string name, int tab)
        {
            tabs.SelectedIndex = tab;
            Program.Pump(900);
            if (tab == 3 && ((TabItem)tabs.SelectedItem).Tag is TasksView tasks) tasks.Select(tracker.Time.Running()!.TaskId!.Value);
            if (tab == 2 && ((TabItem)tabs.SelectedItem).Tag is EmailsView mails)
            {
                mails.Select(tracker.Emails.List(project.Id).First(m => m.Title.Contains("rev B - approved")).Id);
                Program.Pump(300);
                // The timeline from the mail before it, not from the first one.
                Program.Field<ScrollViewer>(mails, "_scroll").ScrollToHorizontalOffset(4.5 * 250);
            }
            if (tab == 4 && name.StartsWith("progress") && ((TabItem)tabs.SelectedItem).Tag is ProgressView progress)
            {
                progress.Select(tracker.Milestones.List(project.Id).First(m => m.Name == "Factory test").Id);
                Program.Pump(300);
                Program.Find<ScrollViewer>(progress).First().ScrollToTop();
            }
            Program.Pump(600);
            Save(window, Path.Combine(output, name + ".png"));
        }
        foreach (var (theme, end) in new[] { (ThemeChoice.Dark, ""), (ThemeChoice.Light, "-light") })
        {
            Themes.Choose(theme);
            box.Choose(project.Id);
            Program.Pump();
            map.Select(new MapKey(project.Id, TargetType.File, schedule.Id));
            Take("map" + end, 0);
            Take("overview" + end, 1);
            Take("emails" + end, 2);
            Take("tasks" + end, 3);
            Take("progress" + end, 4);
            Take("timesheet" + end, 5);
            box.Choose(box.Projects.First(c => c.Text == "All projects").Value);
            Program.Pump();
            Take("all-projects" + end, 1);
            Take("all-tasks" + end, 3);
            Take("all-progress" + end, 4);
            Take("all-map" + end, 0);
            // Search: the drawing's name does not say that it is approved, the note on it does. A smaller window, for few results.
            window.Width = 1180;
            window.Height = 680;
            Program.Field<TextBox>(window, "_query").Text = "approved";
            Program.Call(window, "RunSearch");
            Program.Pump(900);
            Save(window, Path.Combine(output, "search" + end + ".png"));
            window.Width = 1456;
            window.Height = 860;
            Program.Call(window, "ClearSearch");
            Program.Pump();
        }
        window.Close();
    }

    /// <summary>An empty folder for the made-up projects, on the build server only.</summary>
    internal static void Clear()
    {
        if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true") throw new InvalidOperationException("The pictures are taken only on the build server.");
        if (Directory.Exists(Home)) Directory.Delete(Home, true);
        Directory.CreateDirectory(Home);
    }

    /// <summary>The three made-up projects. Returns the one that the pictures show most.</summary>
    internal static Project Projects(Tracker t, bool timer)
    {
        var project = Substation(t, timer);
        PumpStation(t);
        SolarPark(t);
        return project;
    }

    private static void Save(Window window, string file)
    {
        var element = (FrameworkElement)window.Content;
        double width = element.ActualWidth + element.Margin.Left + element.Margin.Right, height = element.ActualHeight + element.Margin.Top + element.Margin.Bottom;
        var back = new DrawingVisual();
        using (var context = back.RenderOpen()) context.DrawRectangle(window.Background, null, new Rect(0, 0, width, height));
        var picture = new RenderTargetBitmap((int)(width * 2), (int)(height * 2), 192, 192, PixelFormats.Pbgra32);
        picture.Render(back);
        picture.Render(element);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(picture));
        using var stream = File.Create(file);
        png.Save(stream);
        Console.WriteLine($"saved  {Path.GetFileName(file)}  {picture.PixelWidth}x{picture.PixelHeight}");
    }

    private static Project Substation(Tracker t, bool timer)
    {
        const string us = "Project team <team@example.com>", customer = "Maya Lind <maya.lind@example.com>", vendor = "Relay vendor <support@example.org>";
        var (p, put) = Start(t, "Riverside Substation Upgrade", 84);
        var from = t.Emails.AddSection(p.Id, "Customer to us");
        var to = t.Emails.AddSection(p.Id, "Us to customer");
        var makers = t.Emails.AddSection(p.Id, "Vendors");
        put("Inputs/Technical specification rev C.pdf", 2_410, 80);
        put("Inputs/Single line diagram.pdf", 840, 78);
        put("Inputs/Load list.xlsx", 58, 74);
        put("Inputs/Site photos/Bay 1.jpg", 1_310, 70);
        put("Inputs/Site photos/Bay 2.jpg", 1_270, 70);
        put("Inputs/Site photos/Cable trench.jpg", 1_420, 70);
        put("Outputs/Cable schedule rev C.xlsx", 96, 2);
        put("Outputs/Control wiring diagram.dwg", 1_150, 1);
        put("Outputs/Panel layout rev B.dwg", 1_730, 9);
        put("Outputs/Protection study.docx", 610, 16);
        put("Q&A/Query log.xlsx", 44, 5);
        put("Notes/Kick-off minutes.docx", 38, 76);

        var mails = new (string File, long Section, EmailDirection Direction, int Ago, int Reply, string Person, string Note)[]
        {
            ("Specification rev C for review", from.Id, EmailDirection.Received, 70, -1, customer, "Section 7 is new: earthing of the control room."),
            ("RE Specification rev C for review", to.Id, EmailDirection.Sent, 66, 0, us, "Accepted, with two questions on section 7."),
            ("Panel layout rev A", to.Id, EmailDirection.Sent, 45, -1, us, "First issue, for comments."),
            ("RE Panel layout rev A - comments", from.Id, EmailDirection.Received, 38, 2, customer, "Move the terminal strip to the left side."),
            ("Relay settings template", makers.Id, EmailDirection.Received, 30, -1, vendor, "Use this file for all three feeders."),
            ("Panel layout rev B", to.Id, EmailDirection.Sent, 9, 3, us, "Terminal strip moved. All comments are closed."),
            ("RE Panel layout rev B - approved", from.Id, EmailDirection.Received, 6, 5, customer, "Approved. The factory can start the panels."),
            ("Cable schedule rev C", to.Id, EmailDirection.Sent, 2, -1, us, "Route lengths added for every cable."),
            ("RE Cable schedule rev C - one question", from.Id, EmailDirection.Received, 1, 7, customer, "They ask about spare cores. Answer on Monday.")
        };
        foreach (var m in mails)
        {
            var folder = m.Section == from.Id ? from.Name : m.Section == to.Id ? to.Name : makers.Name;
            var sent = m.Direction == EmailDirection.Sent;
            put($"Emails/{folder}/{m.File}.eml", 0, m.Ago,
                $"From: {m.Person}\r\nTo: {(sent ? customer : us)}\r\nSubject: {Subject(m.File)}\r\nDate: {Day(m.Ago):ddd, dd MMM yyyy} 09:12:00 +0000\r\n\r\nMade-up mail.\r\n");
        }
        t.Scans.Scan(p.Id);
        t.Scans.Scan(p.Id);
        var ids = new List<long>();
        foreach (var m in mails)
        {
            var mail = t.Emails.List(p.Id).First(e => t.Files.Files(p.Id).First(f => f.Id == e.TrackedFileId).FileName == m.File + ".eml");
            t.Emails.SetDetails(mail.Id, m.Direction, Day(m.Ago), m.Section, m.Reply < 0 ? null : ids[m.Reply], Subject(m.File), m.Person,
                m.Direction == EmailDirection.Sent ? customer : us);
            t.Notes.Add(p.Id, TargetType.Email, mail.Id, m.Note);
            ids.Add(mail.Id);
        }

        TrackedFile Named(string name) => t.Files.Files(p.Id).First(f => f.FileName == name);
        var schedule = Named("Cable schedule rev C.xlsx");
        t.Notes.Add(p.Id, TargetType.File, schedule.Id, "Route lengths added for every cable, as asked on the call.");
        t.Notes.Add(p.Id, TargetType.File, schedule.Id, "Rows 40 to 52 wait for the new trench drawing.");
        t.Notes.Add(p.Id, TargetType.File, Named("Panel layout rev B.dwg").Id, "Approved. Ready for manufacture.");

        var inputs = Milestone(t, p, "Inputs frozen", 15, 63, 62);
        var design = Milestone(t, p, "Design approved", 35, 14, 6);
        var factory = Milestone(t, p, "Factory test", 30, -18, null);
        var site = Milestone(t, p, "Handover", 20, -60, null);
        Done(t, p, inputs, "Review the specification", 71, "Design");
        Done(t, p, inputs, "Check the single line diagram", 64, "Design");
        Done(t, p, design, "Panel layout", 36, "Design");
        Done(t, p, design, "Protection study", 17, "Design");
        Done(t, p, design, "Panel layout, revision B", 9, "Design");
        Done(t, p, factory, "Order the relays", 25, "Purchasing");
        Done(t, p, factory, "Cable schedule", 2, "Design");
        var wiring = Open(t, p, factory, "Control wiring diagram", 4, WorkStatus.InProgress, "Design", true);
        Open(t, p, factory, "Answer the query on spare cores", 1, WorkStatus.NotStarted, "Customer");
        Open(t, p, factory, "Write the factory test plan", 12, WorkStatus.NotStarted, "Testing");
        Open(t, p, factory, "Relay settings file", -2, WorkStatus.Waiting, "Testing");
        Open(t, p, site, "Book the outage window", 20, WorkStatus.OnHold, "Site");
        Open(t, p, site, "As-built drawings", 55, WorkStatus.NotStarted, "Site");
        t.Dates.Add(p.Id, "Contract signed", Day(83));

        Hours(t, p, new[] { "Control wiring diagram", "Write the factory test plan", "Cable schedule", "Protection study", "Panel layout, revision B" }, new[] { 210, 165, 240, 180, 150 });
        if (timer) t.Time.Start(wiring.Id, DateTime.UtcNow.AddMinutes(-47));
        return p;
    }

    private static void PumpStation(Tracker t)
    {
        var (p, put) = Start(t, "Harbour Pump Station", 60);
        put("Inputs/Pump data sheets.pdf", 1_240, 50);
        put("Outputs/Control philosophy rev A.docx", 320, 12);
        t.Scans.Scan(p.Id);
        var design = Milestone(t, p, "Control design", 40, 20, 19);
        var panel = Milestone(t, p, "Panel built", 40, -9, null);
        var test = Milestone(t, p, "Site test", 20, -40, null);
        Done(t, p, design, "Control philosophy", 24, "Design");
        Done(t, p, design, "Input and output list", 20, "Design");
        Done(t, p, panel, "Order the drives", 8, "Purchasing");
        Open(t, p, panel, "Check the panel drawings", 2, WorkStatus.InProgress, "Design");
        Open(t, p, test, "Site test procedure", 25, WorkStatus.NotStarted, "Testing");
        Hours(t, p, new[] { "Check the panel drawings", "Input and output list" }, new[] { 120, 180, 90, 150, 120 });
    }

    private static void SolarPark(Tracker t)
    {
        var (p, put) = Start(t, "Solar Park Grid Connection", 40);
        put("Inputs/Grid code requirements.pdf", 1_900, 35);
        put("Outputs/Load flow study.xlsx", 210, 7);
        t.Scans.Scan(p.Id);
        var study = Milestone(t, p, "Grid study", 30, 5, null);
        var design = Milestone(t, p, "Detailed design", 45, -35, null);
        Milestone(t, p, "Energised", 25, -90, null);
        Done(t, p, study, "Collect the grid data", 21, "Study");
        Done(t, p, study, "Load flow study", 7, "Study");
        Open(t, p, study, "Fault level report", -3, WorkStatus.InProgress, "Study", true);
        Open(t, p, design, "Transformer data sheet", 9, WorkStatus.NotStarted, "Design");
        Hours(t, p, new[] { "Fault level report", "Load flow study" }, new[] { 120, 90, 150, 120, 180 });
    }

    private static DateOnly Day(int ago) => Today.AddDays(-ago);
    private static DateTime Noon(int ago) => Day(ago).ToDateTime(new TimeOnly(12, 0), DateTimeKind.Local).ToUniversalTime();
    private static string Subject(string file) => file.StartsWith("RE ") ? "RE: " + file[3..] : file;

    private delegate void Put(string relative, int kb, int ago, string? text = null);

    /// <summary>A project added some days ago, and a way to put a file of so many KB into it.</summary>
    private static (Project, Put) Start(Tracker t, string name, int ago)
    {
        var root = Path.Combine(Home, name);
        var p = t.Projects.Create(name, root);
        t.Db.Execute("UPDATE Project SET CreatedRecordedAt=? WHERE Id=?", Noon(ago), p.Id);
        var random = new Random(name.Length);
        return (p, (relative, kb, days, text) =>
        {
            var path = Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            // Different contents in every file: two equal ones would be offered as a match.
            var bytes = new byte[kb * 1024];
            random.NextBytes(bytes);
            if (text is null) File.WriteAllBytes(path, bytes); else File.WriteAllText(path, text);
            File.SetCreationTimeUtc(path, Noon(days + 1));
            File.SetLastWriteTimeUtc(path, Noon(days));
        });
    }

    private static Milestone Milestone(Tracker t, Project p, string name, int share, int target, int? reached)
    {
        var m = t.Milestones.Add(p.Id, name, share, Day(target));
        if (reached is { } r) t.Milestones.Update(m.Id, name, share, Day(target), Day(r));
        return m;
    }

    private static ProjectTask Open(Tracker t, Project p, Milestone m, string title, int dueIn, WorkStatus status, string group, bool important = false) =>
        t.Tasks.Create(p.Id, title, "", Today.AddDays(dueIn), status, m.Id, null, group, important);

    private static void Done(Tracker t, Project p, Milestone m, string title, int ago, string group)
    {
        var task = t.Tasks.Create(p.Id, title, "", Day(ago - 1), WorkStatus.Done, m.Id, null, group);
        t.Db.Execute("UPDATE Task SET RecordedAtUtc=?, CompletedUtc=? WHERE Id=?", Noon(ago + 10), Noon(ago), task.Id);
    }

    /// <summary>Hours on every working day of the last five weeks, today included, varied a little by day.</summary>
    private static void Hours(Tracker t, Project p, string[] titles, int[] minutes)
    {
        var tasks = t.Tasks.List(p.Id);
        for (var ago = 34; ago >= 0; ago--)
        {
            var day = Day(ago);
            if (day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday) continue;
            // Two tasks a day: the one of these days, and the one of the days before.
            var all = minutes[ago % minutes.Length];
            var first = (int)Math.Round(all * 0.65 / 15) * 15;
            foreach (var (n, spent) in new[] { (ago / 3, first), (ago / 3 + 1, all - first) })
                t.Time.Log(tasks.First(x => x.Title == titles[n % titles.Length]).Id, null, "", day, spent);
        }
    }
}
