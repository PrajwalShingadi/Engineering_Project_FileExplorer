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
            var at = dialog.AddText("Time, for example 17:30", DateTime.Now.ToString("HH:mm", CultureInfo.InvariantCulture));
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

    /// <summary>
    /// Time entered by hand: for a task, or without one for a project (<paramref name="projectId"/>) or general work.
    /// </summary>
    public static bool Log(Session session, long? taskId, long? projectId, string? projectName = null)
    {
        var t = session.Tracker;
        var task = taskId is { } id ? t.Tasks.Get(id) : null;
        var dialog = new FormDialog("Log time", 470);
        dialog.AddHint(task is not null ? $"Time spent on \"{task.Title}\"."
            : projectId is not null ? $"Time spent on {projectName ?? "this project"}, not on one of its tasks."
            : "Time spent on general work, not on a project.");
        var what = task is null ? dialog.AddText("What was it spent on", "") : null;
        var date = dialog.AddDate("Date", DateOnly.FromDateTime(DateTime.Today));
        var spent = dialog.AddText("Time spent, for example 1:30, 1.5 h or 45 min", "");
        var note = dialog.AddText("Note (optional)", "");
        if (!dialog.Run(() => t.Time.Log(taskId, projectId, what?.Text ?? "", Ui.Date(date) ?? throw new ArgumentException("Choose the date."),
                TimeService.ParseMinutes(spent.Text), note.Text), "Log time"))
            return false;
        session.Refresh();
        return true;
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
        var hours = dialog.AddText("Hours a week", session.Tracker.HoursPerWeek.ToString("0.##", CultureInfo.InvariantCulture));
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
