namespace ProjectFileTracker.Core.Services;

/// <summary>One task, or a project or general work, with the time spent on it in a period.</summary>
public sealed record TimeTotal(long? ProjectId, long? TaskId, string Title, int Minutes, DateOnly LastWorked);

/// <summary>One line of the week sheet: a task, or a title without a task, with its minutes on each day.</summary>
public sealed record SheetRow(long? ProjectId, long? TaskId, string Title, int[] Minutes)
{
    public int Total => Minutes.Sum();
}

/// <summary>
/// One month of a year: its working days, the hours they hold, the time logged, the share of those hours, and the same
/// share for the year from January to the end of this month.
/// </summary>
public sealed record MonthUse(int Month, int WorkingDays, double TargetHours, int Minutes, double Percent, double YearPercent);

/// <summary>The time log: a timer started and stopped on a task, or time entered by hand.</summary>
public sealed class TimeService(SqliteConnection db, TimelineService timeline, TaskService tasks)
{
    /// <summary>A timer that ran longer than this was probably left running; stopping it asks for the real end.</summary>
    public static readonly TimeSpan LongRun = TimeSpan.FromHours(10);

    private static TimeEntry Map(SqliteConnection.DbRow r) => new(
        r.Long("Id"), r.LongOrNull("ProjectId"), r.LongOrNull("TaskId"), r.Text("TaskTitle"), r.DateOrNull("WorkDate")!.Value,
        r.UtcOrNull("StartUtc"), r.UtcOrNull("EndUtc"), r.LongOrNull("Minutes") is { } m ? (int)m : null, r.Text("Note"), r.Utc("RecordedAtUtc"));

    /// <summary>The timer running now, if any. Only one runs at a time.</summary>
    public TimeEntry? Running() =>
        db.Query("SELECT * FROM TimeEntry WHERE StartUtc IS NOT NULL AND EndUtc IS NULL ORDER BY Id DESC LIMIT 1", Map).FirstOrDefault();

    /// <summary>
    /// Starts the timer on a task and sets it in progress. A timer running on another task is stopped first.
    /// </summary>
    public TimeEntry Start(long taskId, DateTime? nowUtc = null)
    {
        var now = nowUtc ?? DateTime.UtcNow;
        var task = tasks.Get(taskId);
        if (task.Status is WorkStatus.Done or WorkStatus.Cancelled) throw new InvalidOperationException("This task is done. Reopen it to start the timer.");
        long id = 0;
        db.Transaction(() =>
        {
            if (Running() is { } running)
            {
                if (running.TaskId == taskId) { id = running.Id; return; }
                Stop(now);
            }
            if (task.Status != WorkStatus.InProgress) tasks.SetStatus(taskId, WorkStatus.InProgress);
            id = db.Insert("INSERT INTO TimeEntry(ProjectId,TaskId,TaskTitle,WorkDate,StartUtc,Note,RecordedAtUtc) VALUES(?,?,?,?,?,?,?)",
                task.ProjectId, taskId, task.Title, DateOnly.FromDateTime(now.ToLocalTime()), now, "", DateTime.UtcNow);
        });
        return Get(id);
    }

    /// <summary>
    /// Stops the running timer and logs the time. Less than a minute is not logged. <paramref name="endUtc"/> is for a
    /// timer that was left running: the time it really ended.
    /// </summary>
    public TimeEntry? Stop(DateTime? endUtc = null)
    {
        if (Running() is not { } running) return null;
        var end = endUtc ?? DateTime.UtcNow;
        if (end < running.StartUtc) throw new ArgumentException("The end cannot be before the start.");
        var minutes = (int)Math.Round((end - running.StartUtc!.Value).TotalMinutes);
        if (minutes < 1)
        {
            db.Execute("DELETE FROM TimeEntry WHERE Id=?", running.Id);
            return null;
        }
        db.Transaction(() =>
        {
            db.Execute("UPDATE TimeEntry SET EndUtc=?, Minutes=? WHERE Id=?", end, minutes, running.Id);
            timeline.Recorded(running.ProjectId, TargetType.Task, running.TaskId ?? 0, EventKind.TimeLogged, running.TaskTitle,
                $"Time logged: {Hours(minutes)}",
                $"{Core.Time.Show(running.StartUtc.Value)} to {end.ToLocalTime():HH:mm}, from the timer"
                + (Math.Abs((running.StartUtc.Value - running.RecordedAtUtc).TotalMinutes) > 1 ? ", the start set by hand" : ""));
        });
        return Get(running.Id);
    }

    /// <summary>Throws the running timer away: no time is logged. The timeline says it was discarded.</summary>
    public void Discard(DateTime? nowUtc = null)
    {
        if (Running() is not { } running) return;
        var minutes = running.MinutesAt(nowUtc ?? DateTime.UtcNow);
        db.Transaction(() =>
        {
            db.Execute("DELETE FROM TimeEntry WHERE Id=?", running.Id);
            timeline.Recorded(running.ProjectId, TargetType.Task, running.TaskId ?? 0, EventKind.TimeDeleted, running.TaskTitle,
                "Timer discarded, no time logged", $"It had run since {Core.Time.Show(running.StartUtc!.Value)}, for {Hours(minutes)}");
        });
    }

    /// <summary>
    /// Moves the start of the running timer, for work that began before the timer was started. The new start cannot be
    /// in the future, more than a day ago, or inside time already logged with the timer or with a time of day.
    /// </summary>
    public TimeEntry SetStart(DateTime startUtc, DateTime? nowUtc = null)
    {
        var now = nowUtc ?? DateTime.UtcNow;
        if (Running() is not { } running) throw new InvalidOperationException("No timer is running.");
        if (startUtc > now) throw new ArgumentException("That time has not come yet.");
        if (now - startUtc > TimeSpan.FromHours(24)) throw new ArgumentException("A timer can start at most 24 hours ago. Log older time by hand.");
        var overlap = db.Query("SELECT * FROM TimeEntry WHERE Id<>? AND StartUtc IS NOT NULL AND EndUtc IS NOT NULL AND EndUtc>? AND StartUtc<?",
            Map, running.Id, startUtc, now).FirstOrDefault();
        if (overlap is not null)
            throw new ArgumentException($"That overlaps the time logged on \"{overlap.TaskTitle}\", " +
                                        $"{overlap.StartUtc!.Value.ToLocalTime():HH:mm} to {overlap.EndUtc!.Value.ToLocalTime():HH:mm}.");
        db.Execute("UPDATE TimeEntry SET StartUtc=?, WorkDate=? WHERE Id=?", startUtc, DateOnly.FromDateTime(startUtc.ToLocalTime()), running.Id);
        return Get(running.Id);
    }

    /// <summary>
    /// Time entered by hand, for a task or, without one, for a project or general work. <paramref name="from"/> is the time
    /// of day it began, when it was entered as a span such as 9:00-10:30.
    /// </summary>
    public TimeEntry Log(long? taskId, long? projectId, string title, DateOnly date, int minutes, string note = "", TimeOnly? from = null)
    {
        if (minutes < 1) throw new ArgumentException("Enter the time spent, at least one minute.");
        if (minutes > 24 * 60) throw new ArgumentException("One entry can hold at most 24 hours.");
        if (taskId is { } t)
        {
            var task = tasks.Get(t);
            projectId = task.ProjectId;
            title = task.Title;
        }
        title = title.Trim();
        if (title.Length == 0) throw new ArgumentException("Say what the time was spent on.");
        DateTime? startUtc = from is { } f ? date.ToDateTime(f, DateTimeKind.Local).ToUniversalTime() : null;
        DateTime? endUtc = startUtc?.AddMinutes(minutes);
        var span = startUtc is { } s ? $", {s.ToLocalTime():HH:mm} to {endUtc!.Value.ToLocalTime():HH:mm}" : "";
        long id = 0;
        db.Transaction(() =>
        {
            id = db.Insert("INSERT INTO TimeEntry(ProjectId,TaskId,TaskTitle,WorkDate,StartUtc,EndUtc,Minutes,Note,RecordedAtUtc) VALUES(?,?,?,?,?,?,?,?,?)",
                projectId, taskId, title, date, startUtc, endUtc, minutes, note.Trim(), DateTime.UtcNow);
            timeline.Recorded(projectId, TargetType.Task, taskId ?? 0, EventKind.TimeLogged, title, $"Time logged: {Hours(minutes)}",
                $"For {Core.Time.Show(date)}{span}, entered by hand" + (note.Trim().Length > 0 ? "\n" + note.Trim() : ""));
        });
        return Get(id);
    }

    /// <summary>Deletes a wrong entry. The deletion is on the timeline.</summary>
    public void Delete(long entryId)
    {
        var e = Get(entryId);
        var minutes = e.MinutesAt(DateTime.UtcNow);
        db.Transaction(() =>
        {
            db.Execute("DELETE FROM TimeEntry WHERE Id=?", entryId);
            timeline.Recorded(e.ProjectId, TargetType.Task, e.TaskId ?? 0, EventKind.TimeDeleted, e.TaskTitle, $"Time entry deleted: {Hours(minutes)}",
                $"It was for {Core.Time.Show(e.WorkDate)}" + (e.StartUtc is { } s ? $", {s.ToLocalTime():HH:mm} to {e.EndUtc?.ToLocalTime().ToString("HH:mm") ?? "running"}" : ""));
        });
    }

    public TimeEntry Get(long id) => db.Query("SELECT * FROM TimeEntry WHERE Id=?", Map, id).Single();

    /// <summary>The entries of a task, newest first.</summary>
    public List<TimeEntry> OfTask(long taskId) =>
        db.Query("SELECT * FROM TimeEntry WHERE TaskId=? ORDER BY WorkDate DESC, Id DESC", Map, taskId);

    /// <summary>
    /// The entries of a period: of one project, of general work (<paramref name="projectId"/> null), or of everything.
    /// </summary>
    public List<TimeEntry> Entries(long? projectId, DateOnly from, DateOnly to, bool everything = false) =>
        (everything
            ? db.Query("""
                SELECT e.* FROM TimeEntry e LEFT JOIN Project p ON p.Id=e.ProjectId
                WHERE e.WorkDate>=? AND e.WorkDate<=? AND (e.ProjectId IS NULL OR p.RemovedAt IS NULL)
                """, Map, from, to)
            : projectId is { } id
                ? db.Query("SELECT * FROM TimeEntry WHERE ProjectId=? AND WorkDate>=? AND WorkDate<=?", Map, id, from, to)
                : db.Query("SELECT * FROM TimeEntry WHERE ProjectId IS NULL AND WorkDate>=? AND WorkDate<=?", Map, from, to))
        .OrderByDescending(e => e.WorkDate).ThenByDescending(e => e.Id).ToList();

    /// <summary>Time per task (or per title, for time without a task) in a period, most time first.</summary>
    public List<TimeTotal> Totals(long? projectId, DateOnly from, DateOnly to, bool everything = false, DateTime? nowUtc = null)
    {
        var now = nowUtc ?? DateTime.UtcNow;
        return Entries(projectId, from, to, everything)
            .GroupBy(e => (e.ProjectId, e.TaskId, Title: e.TaskId is null ? e.TaskTitle : ""))
            .Select(g => new TimeTotal(g.Key.ProjectId, g.Key.TaskId, g.First().TaskTitle, g.Sum(e => e.MinutesAt(now)), g.Max(e => e.WorkDate)))
            .OrderByDescending(t => t.Minutes).ThenBy(t => t.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>All the time logged on each task of a project, by task id.</summary>
    public Dictionary<long, int> MinutesByTask(long? projectId, bool everything = false)
    {
        const string select = "SELECT TaskId, SUM(Minutes) AS M FROM TimeEntry WHERE TaskId IS NOT NULL";
        static (long Id, long M) Row(SqliteConnection.DbRow r) => (r.Long("TaskId"), r.LongOrNull("M") ?? 0);
        var rows = everything ? db.Query(select + " GROUP BY TaskId", Row)
            : projectId is { } id ? db.Query(select + " AND ProjectId=? GROUP BY TaskId", Row, id)
            : db.Query(select + " AND ProjectId IS NULL GROUP BY TaskId", Row);
        return rows.ToDictionary(x => x.Id, x => (int)x.M);
    }

    /// <summary>The hours that can be worked in a period: the working days (Monday to Friday) times a fifth of the week.</summary>
    public static double Capacity(DateOnly from, DateOnly to, double hoursPerWeek) => WorkingDays(from, to) * hoursPerWeek / 5;

    /// <summary>The days from Monday to Friday in a period, both ends included.</summary>
    public static int WorkingDays(DateOnly from, DateOnly to)
    {
        var days = 0;
        for (var d = from; d <= to; d = d.AddDays(1))
            if (d.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday)) days++;
        return days;
    }

    /// <summary>The Monday of the week a day is in.</summary>
    public static DateOnly Monday(DateOnly day) => day.AddDays(-(((int)day.DayOfWeek + 6) % 7));

    /// <summary>The time logged on each day.</summary>
    public static Dictionary<DateOnly, int> Daily(IEnumerable<TimeEntry> entries, DateTime nowUtc) =>
        entries.GroupBy(e => e.WorkDate).ToDictionary(g => g.Key, g => g.Sum(e => e.MinutesAt(nowUtc)));

    /// <summary>
    /// The timesheet of <paramref name="days"/> days from <paramref name="from"/>: one row per task (or per title, for time
    /// without a task) with the minutes of each day, most time first.
    /// </summary>
    public static List<SheetRow> Sheet(IEnumerable<TimeEntry> entries, DateOnly from, int days, DateTime nowUtc) =>
        entries.Where(e => e.WorkDate >= from && e.WorkDate < from.AddDays(days))
            .GroupBy(e => (e.ProjectId, e.TaskId, Title: e.TaskId is null ? e.TaskTitle : ""))
            .Select(g =>
            {
                var minutes = new int[days];
                foreach (var e in g) minutes[e.WorkDate.DayNumber - from.DayNumber] += e.MinutesAt(nowUtc);
                return new SheetRow(g.Key.ProjectId, g.Key.TaskId, g.MaxBy(e => e.Id)!.TaskTitle, minutes);
            })
            .OrderByDescending(r => r.Total).ThenBy(r => r.Title, StringComparer.CurrentCultureIgnoreCase).ToList();

    /// <summary>The utilization of each month of a year: time logged against the hours of its working days.</summary>
    public static List<MonthUse> Year(int year, IEnumerable<TimeEntry> entries, double hoursPerWeek, DateTime nowUtc)
    {
        var daily = Daily(entries.Where(e => e.WorkDate.Year == year), nowUtc);
        var months = new List<MonthUse>();
        double target = 0;
        var logged = 0;
        for (var m = 1; m <= 12; m++)
        {
            var first = new DateOnly(year, m, 1);
            var days = WorkingDays(first, first.AddMonths(1).AddDays(-1));
            var hours = days * hoursPerWeek / 5;
            var minutes = daily.Where(d => d.Key.Month == m).Sum(d => d.Value);
            target += hours;
            logged += minutes;
            months.Add(new MonthUse(m, days, hours, minutes, hours > 0 ? 100 * minutes / 60.0 / hours : 0, target > 0 ? 100 * logged / 60.0 / target : 0));
        }
        return months;
    }

    /// <summary>The periods offered for the time summary, as (name, first day, last day).</summary>
    public static List<(string Name, DateOnly From, DateOnly To)> Periods(DateOnly today)
    {
        var monday = Monday(today);
        var month = new DateOnly(today.Year, today.Month, 1);
        return new()
        {
            ("Today", today, today),
            ("This week", monday, monday.AddDays(6)),
            ("Last week", monday.AddDays(-7), monday.AddDays(-1)),
            ("This month", month, month.AddMonths(1).AddDays(-1)),
            ("Last month", month.AddMonths(-1), month.AddDays(-1)),
        };
    }

    /// <summary>
    /// Reads a time spent as people write it: "1:30", "1.5", "1.5 h", "45 min" or "2 h 15 min". A number alone is hours.
    /// </summary>
    public static int ParseMinutes(string text)
    {
        var s = text.Trim().ToLowerInvariant().Replace(',', '.');
        var clock = System.Text.RegularExpressions.Regex.Match(s, @"^(\d+):([0-5]\d)$");
        if (clock.Success) return int.Parse(clock.Groups[1].Value) * 60 + int.Parse(clock.Groups[2].Value);
        var words = System.Text.RegularExpressions.Regex.Match(s,
            @"^(?:(\d+(?:\.\d+)?)\s*(?:h|hr|hrs|hour|hours))?\s*(?:(\d+)\s*(?:m|min|mins|minute|minutes))?$");
        if (words.Success && (words.Groups[1].Success || words.Groups[2].Success))
            return (int)Math.Round((words.Groups[1].Success ? double.Parse(words.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) : 0) * 60)
                   + (words.Groups[2].Success ? int.Parse(words.Groups[2].Value) : 0);
        if (double.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var hours) && hours >= 0)
            return (int)Math.Round(hours * 60);
        throw new ArgumentException("Enter the time spent, for example 1:30, 1.5 h or 45 min.");
    }

    /// <summary>
    /// Reads a time spent like <see cref="ParseMinutes"/>, or as a span of the day: "9:00-10:30", "9-12" or "22:00 to 1:00"
    /// (past midnight). For a span it also gives the time of day it began.
    /// </summary>
    public static (int Minutes, TimeOnly? From) ParseSpan(string text)
    {
        var span = System.Text.RegularExpressions.Regex.Match(text.Trim().ToLowerInvariant(),
            @"^(\d{1,2})(?:[:.](\d{2}))?\s*(?:-|–|to)\s*(\d{1,2})(?:[:.](\d{2}))?$");
        if (!span.Success) return (ParseMinutes(text), null);
        static int Part(System.Text.RegularExpressions.Group g) => g.Success ? int.Parse(g.Value, System.Globalization.CultureInfo.InvariantCulture) : 0;
        int h1 = Part(span.Groups[1]), m1 = Part(span.Groups[2]), h2 = Part(span.Groups[3]), m2 = Part(span.Groups[4]);
        if (h1 > 23 || h2 > 23 || m1 > 59 || m2 > 59) throw new ArgumentException("Enter the times of day as hours and minutes, for example 9:00-10:30.");
        var minutes = (h2 * 60 + m2) - (h1 * 60 + m1);
        if (minutes == 0) throw new ArgumentException("The span ends when it starts. Enter the end of the work, for example 9:00-10:30.");
        if (minutes < 0) minutes += 24 * 60;
        return (minutes, new TimeOnly(h1, m1));
    }

    /// <summary>"45 min", "2 h" or "3 h 20 min".</summary>
    public static string Hours(int minutes) => minutes < 60 ? $"{minutes} min"
        : minutes % 60 == 0 ? $"{minutes / 60} h" : $"{minutes / 60} h {minutes % 60} min";

    /// <summary>Hours with one decimal, for tables and copying into a timesheet: "3.5".</summary>
    public static string Decimal(int minutes) => (minutes / 60.0).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
}
