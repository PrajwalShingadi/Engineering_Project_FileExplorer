using System.Globalization;
using System.Windows.Threading;

namespace ProjectFileTracker.Desktop;

/// <summary>Starting and stopping the timer and logging time by hand, shared by the task list, the Overview and the top bar.</summary>
public static class TimeActions
{
    private static DispatcherTimer? _clock;

    /// <summary>Once a second while the app runs, so that a running timer can show its time.</summary>
    public static event Action? Tick
    {
        add
        {
            _clock ??= StartClock();
            Ticked += value;
        }
        remove => Ticked -= value;
    }

    private static event Action? Ticked;

    private static DispatcherTimer StartClock()
    {
        var clock = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        clock.Tick += (_, _) => Ticked?.Invoke();
        clock.Start();
        return clock;
    }

    /// <summary>How long a timer has run, as a clock: "0:42:10".</summary>
    public static string Elapsed(TimeEntry running)
    {
        var e = DateTime.UtcNow - running.StartUtc!.Value;
        if (e < TimeSpan.Zero) e = TimeSpan.Zero;
        return $"{(int)e.TotalHours}:{e.Minutes:00}:{e.Seconds:00}";
    }

    /// <summary>A box for a time or a number of hours: in mono, so that the figures line up as they are typed.</summary>
    private static TextBox Clock(TextBox box)
    {
        box.FontFamily = Ui.Font("MonoFont");
        box.FontSize = 12.5;
        return box;
    }

    public static void Start(Session session, long taskId)
    {
        session.Tracker.Time.Start(taskId);
        session.Refresh();
    }

    /// <summary>Stops the running timer. A timer that ran very long was probably forgotten: it asks when work really stopped.</summary>
    public static void Stop(Session session)
    {
        var t = session.Tracker;
        if (t.Time.Running() is not { } running) return;
        var start = running.StartUtc!.Value;
        DateTime? end = null;
        if (DateTime.UtcNow - start > TimeService.LongRun)
        {
            var dialog = new FormDialog("Stop the timer", 470);
            dialog.AddHint($"The timer on \"{running.TaskTitle}\" has run since {Time.Show(start)}, for {TimeService.Hours((int)(DateTime.UtcNow - start).TotalMinutes)}. " +
                           "When did you stop working?");
            var date = dialog.AddDate("Date", DateOnly.FromDateTime(DateTime.Today));
            var at = Clock(dialog.AddText("Time, for example 17:30", DateTime.Now.ToString("HH:mm", CultureInfo.InvariantCulture)));
            if (!dialog.Run(() =>
                {
                    var day = Ui.Date(date) ?? throw new ArgumentException("Choose the date.");
                    if (!TimeOnly.TryParse(at.Text.Trim(), CultureInfo.InvariantCulture, out var clock))
                        throw new ArgumentException("Enter the time as hours and minutes, for example 17:30.");
                    var local = day.ToDateTime(clock, DateTimeKind.Local).ToUniversalTime();
                    if (local <= start) throw new ArgumentException("That is before the timer was started.");
                    if (local > DateTime.UtcNow) throw new ArgumentException("That time has not come yet.");
                    end = local;
                }, "Stop timer"))
                return;
        }
        var entry = t.Time.Stop(end);
        if (entry is null) Ui.Info("The timer ran for less than a minute, so no time was logged.");
        session.Refresh();
    }

    /// <summary>Throws the running timer away after a question. No time is logged; the timeline says it was discarded.</summary>
    public static void Discard(Session session)
    {
        if (session.Tracker.Time.Running() is not { } running) return;
        if (!Ui.Ask($"Discard the timer on \"{running.TaskTitle}\"? It has run for {Elapsed(running)}.\n\nNo time is logged. The timeline keeps a note that it was discarded."))
            return;
        session.Tracker.Time.Discard();
        session.Refresh();
    }

    /// <summary>For work that began before the timer was started: moves the start of the running timer.</summary>
    public static void ChangeStart(Session session)
    {
        var t = session.Tracker;
        if (t.Time.Running() is not { } running) return;
        var start = running.StartUtc!.Value.ToLocalTime();
        var dialog = new FormDialog("When did you start", 440);
        dialog.AddHint($"The timer on \"{running.TaskTitle}\" started at {start:HH:mm}. If you began earlier, enter when.");
        var date = dialog.AddDate("Date", DateOnly.FromDateTime(start));
        var at = Clock(dialog.AddText("Time, for example 08:30", start.ToString("HH:mm", CultureInfo.InvariantCulture)));
        if (!dialog.Run(() =>
            {
                var day = Ui.Date(date) ?? throw new ArgumentException("Choose the date.");
                if (!TimeOnly.TryParse(at.Text.Trim(), CultureInfo.InvariantCulture, out var clock))
                    throw new ArgumentException("Enter the time as hours and minutes, for example 08:30.");
                t.Time.SetStart(day.ToDateTime(clock, DateTimeKind.Local).ToUniversalTime());
            }, "Change start"))
            return;
        session.Refresh();
    }

    /// <summary>
    /// Time entered by hand. For a task, or without one: then the user chooses a task of the project (or of every project,
    /// with <paramref name="everything"/>), or types what else the time was spent on, for the project or general work.
    /// </summary>
    public static bool Log(Session session, long? taskId, long? projectId, string? projectName = null, DateOnly? date = null, bool everything = false)
    {
        var t = session.Tracker;
        var task = taskId is { } id ? t.Tasks.Get(id) : null;
        if (everything) projectId = null;
        var dialog = new FormDialog("Log time", 480);
        dialog.AddHint(task is not null ? $"Time spent on \"{task.Title}\"."
            : everything ? "Choose a task, or type what else the time was spent on. Time without a task is general work."
            : projectId is not null ? $"Choose a task of {projectName ?? "this project"}, or type what else the time was spent on, such as a meeting."
            : "Choose a general task, or type what else the time was spent on.");

        // The tasks to choose from, by the text shown for each.
        var tasks = new Dictionary<string, long>(StringComparer.CurrentCultureIgnoreCase);
        if (task is null)
        {
            var names = t.Projects.List().ToDictionary(p => p.Id, p => p.Name);
            var open = (everything ? t.Tasks.All() : projectId is { } pid ? t.Tasks.List(pid) : t.Tasks.General())
                .Where(x => x.IsOpen).OrderBy(x => x.Title, StringComparer.CurrentCultureIgnoreCase);
            foreach (var x in open)
            {
                var shown = everything ? $"{x.Title}  ·  {(x.ProjectId is { } p ? names.GetValueOrDefault(p, "Removed project") : "General")}" : x.Title;
                tasks.TryAdd(shown, x.Id);
            }
        }
        var what = task is null ? dialog.AddEditableChoice("Task, or what the time was spent on", tasks.Keys, "") : null;
        var day = dialog.AddDate("Date", date ?? DateOnly.FromDateTime(DateTime.Today));
        var spent = Clock(dialog.AddText("Time spent: 1:30, 1.5 h, 45 min, or from-to such as 9:00-10:30", ""));
        var note = dialog.AddText("Note (optional)", "");
        if (!dialog.Run(() =>
            {
                var on = Ui.Date(day) ?? throw new ArgumentException("Choose the date.");
                var (minutes, from) = TimeService.ParseSpan(spent.Text);
                var typed = what?.Text.Trim() ?? "";
                if (task is null && tasks.TryGetValue(typed, out var chosen)) t.Time.Log(chosen, null, "", on, minutes, note.Text, from);
                else t.Time.Log(taskId, projectId, typed, on, minutes, note.Text, from);
            }, "Log time"))
            return false;
        session.Refresh();
        return true;
    }

    /// <summary>One row per entry, tab-separated, so that it pastes into Excel or a timesheet as columns.</summary>
    public static void Copy(Session session, IReadOnlyCollection<TimeEntry> entries, string what)
    {
        if (entries.Count == 0) { Ui.Info("No time logged in this period."); return; }
        var names = session.Tracker.Projects.List().ToDictionary(p => p.Id, p => p.Name);
        var now = DateTime.UtcNow;
        static string Clean(string text) => text.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');
        var lines = new List<string> { "Date\tStart\tEnd\tProject\tTask\tHours\tNote" };
        foreach (var e in entries.OrderBy(e => e.WorkDate).ThenBy(e => e.StartUtc ?? DateTime.MaxValue).ThenBy(e => e.Id))
            lines.Add(string.Join("\t", e.WorkDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                e.StartUtc?.ToLocalTime().ToString("HH:mm", CultureInfo.InvariantCulture) ?? "",
                e.EndUtc?.ToLocalTime().ToString("HH:mm", CultureInfo.InvariantCulture) ?? "",
                e.ProjectId is { } p ? names.GetValueOrDefault(p, "Removed project") : "General",
                Clean(e.TaskTitle), TimeService.Decimal(e.MinutesAt(now)), Clean(e.Note)));
        Ui.Copy(string.Join("\r\n", lines));
        Ui.Info($"Copied {Glance.Count(entries.Count, "entry", "entries")} of {what}. Paste them into Excel or a timesheet.");
    }

    /// <summary>
    /// The time of a period as an Excel workbook: a summary, every entry, the tasks by day, and the time per task,
    /// day and month. Asks where to save it, and never overwrites a file.
    /// </summary>
    public static void Export(Session session, long? projectId, string? projectName, bool everything, DateOnly from, DateOnly to)
    {
        var t = session.Tracker;
        var entries = t.Time.Entries(projectId, from, to, everything);
        if (entries.Count == 0 && !Ui.Ask("No time is logged in this period. Make the workbook anyway?")) return;
        var scope = everything ? "All projects" : projectName ?? "General";
        var path = Ui.SaveAs(TimesheetExport.FileName(scope, from, to), "Excel workbook", ".xlsx");
        if (path is null) return;
        var names = t.Projects.List().ToDictionary(p => p.Id, p => p.Name);
        TimesheetExport.Build(entries, names, scope, from, to, t.HoursPerWeek, DateTime.UtcNow).Save(path);
        if (Ui.Ask($"Saved {Glance.Count(entries.Count, "entry", "entries")} to {Path.GetFileName(path)}, in\n{Path.GetDirectoryName(path)}\n\nOpen it now?"))
            Ui.Open(path);
    }

    /// <summary>The Excel export of dates the user chooses.</summary>
    public static void ExportDates(Session session, long? projectId, string? projectName, bool everything, DateOnly from, DateOnly to)
    {
        var dialog = new FormDialog("Export to Excel", 440);
        dialog.AddHint(everything ? "The time logged on every project, and general time." : $"The time logged on {projectName}.");
        var start = dialog.AddDate("From", from);
        var end = dialog.AddDate("To", to);
        var all = everything || projectId is null ? null : dialog.AddCheck("Every project, and general time", false);
        DateOnly first = from, last = to;
        if (!dialog.Run(() =>
            {
                first = Ui.Date(start) ?? throw new ArgumentException("Choose the first day.");
                last = Ui.Date(end) ?? throw new ArgumentException("Choose the last day.");
                if (last < first) throw new ArgumentException("The last day is before the first.");
            }, "Next"))
            return;
        var every = everything || all?.IsChecked == true;
        Export(session, every ? null : projectId, projectName, every, first, last);
    }

    public static void DeleteEntry(Session session, TimeEntry entry)
    {
        var minutes = entry.MinutesAt(DateTime.UtcNow);
        if (!Ui.Ask($"Delete the time entry of {TimeService.Hours(minutes)} on {Time.Show(entry.WorkDate)} for \"{entry.TaskTitle}\"?\n\n" +
                    "The deletion stays on the timeline."))
            return;
        session.Tracker.Time.Delete(entry.Id);
        session.Refresh();
    }

    /// <summary>The hours of a working week, used to show how much of the time available was logged.</summary>
    public static void WorkingWeek(Session session)
    {
        var dialog = new FormDialog("Working week", 420);
        dialog.AddHint("How many hours you work in a week. The time summary compares the time logged with this, Monday to Friday.");
        var hours = Clock(dialog.AddText("Hours a week", session.Tracker.HoursPerWeek.ToString("0.##", CultureInfo.InvariantCulture)));
        if (!dialog.Run(() =>
            {
                if (!double.TryParse(hours.Text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var h))
                    throw new ArgumentException("Enter a number of hours, for example 40.");
                session.Tracker.HoursPerWeek = h;
            }))
            return;
        session.Refresh();
    }
}
