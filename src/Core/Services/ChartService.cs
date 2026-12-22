namespace ProjectFileTracker.Core.Services;

// The numbers behind the charts. Weeks run from Monday to Sunday, as on the Timesheet (TimeService.Monday).
// A weekly method widens the period it is given to whole weeks: from the week that holds the first day to the week
// that holds the last one.

/// <summary>
/// A project's done percent at the end of a week, worked out as <see cref="Progress.Percent"/> is today.
/// </summary>
/// <param name="Monday">The first day of the week.</param>
/// <param name="At">The day the value is for: the Sunday, or today for the week that holds today.</param>
/// <param name="Planned">What was planned by <paramref name="At"/>, as <see cref="Progress.Planned"/> is today; null when no
/// milestone has a target date.</param>
public sealed record ProgressPoint(DateOnly Monday, DateOnly At, double Percent, double? Planned);

/// <summary>A corner of the planned line: the share of the project due by a day. The line is straight between corners.</summary>
public sealed record PlanPoint(DateOnly Date, double Percent);

/// <summary>The time logged on one day.</summary>
public sealed record DayMinutes(DateOnly Day, int Minutes);

/// <summary>The time logged on one project in a period. <paramref name="ProjectId"/> is null for general work.</summary>
public sealed record ProjectMinutes(long? ProjectId, int Minutes);

/// <summary>
/// One week of the workload: the time on each project that has some, in the order of the project list, general work last.
/// </summary>
public sealed record WeekMinutes(DateOnly Monday, List<ProjectMinutes> Projects)
{
    public int Total => Projects.Sum(p => p.Minutes);
}

/// <summary>The mails of one week, by their message date. A mail without a direction counts only in <paramref name="Mails"/>.</summary>
public sealed record MailWeek(DateOnly Monday, int Mails, int Sent, int Received);

/// <summary>Mails per week, and how many mails have no message date, so are in no week.</summary>
public sealed record MailWeeks(List<MailWeek> Weeks, int WithoutDate);

/// <summary>
/// Where a milestone stands on the schedule, in the same words as the milestone list (MilestoneService.State). Late: its
/// target date has passed. DueSoon: its target date is today or in the next 14 days. Coming: later, or no target date.
/// </summary>
public enum MilestoneState { Reached, Late, DueSoon, Coming }

/// <param name="Share">Its share of the project, in percent.</param>
public sealed record ScheduleMilestone(long Id, string Name, int Share, DateOnly? TargetDate, DateOnly? ReachedDate, MilestoneState State);

/// <summary>
/// One project on the schedule. It starts on the day it was added to the app and ends on its last milestone target
/// date. <paramref name="End"/> is null when no milestone has a target date: the project is open-ended.
/// </summary>
/// <param name="Percent">Done today, as <see cref="Progress.Percent"/>.</param>
/// <param name="Planned">Planned by today, as <see cref="Progress.Planned"/>.</param>
public sealed record ScheduleRow(long ProjectId, string Name, DateOnly Start, DateOnly? End, double Percent, double? Planned,
    List<ScheduleMilestone> Milestones)
{
    /// <summary>How far it is behind plan, in percent; 0 when on track or not planned. The same as <see cref="Progress.Behind"/>.</summary>
    public double Behind => Planned is { } planned && planned - Percent > 0.5 ? planned - Percent : 0;
}

/// <summary>Overdue: open, with a due date before today.</summary>
public enum TaskState { Done, Open, Overdue, Cancelled }

/// <summary>One task, as a block in the task chart. <paramref name="ProjectId"/> is null for a general task.</summary>
public sealed record TaskBlock(long Id, string Title, long? ProjectId, TaskState State, DateOnly? DueDate);

/// <summary>
/// A folder directly inside the project folder, with the tracked files at any depth inside it. <paramref name="Files"/>
/// counts every file record, Missing ones too; <paramref name="Missing"/> is how many of those are Missing.
/// <paramref name="Subfolders"/> counts the folders at any depth inside it that are on disk.
/// </summary>
public sealed record TopFolder(long Id, string Name, string FullPath, int Files, int Missing, int Subfolders)
{
    public int Present => Files - Missing;
}

/// <summary>
/// The numbers the charts draw. It only reads the app's records: nothing on disk is read or written.
/// The latest timeline entries for the Overview are <see cref="TimelineService.List"/>, which is newest first.
/// </summary>
public sealed class ChartService(ProjectService projects, TaskService tasks, MilestoneService milestones, TimeService time,
    EmailService emails, FileService files, TimelineService timeline)
{
    /// <summary>
    /// The project's done percent at the end of each week, from the week that holds <paramref name="from"/> to the week
    /// that holds <paramref name="to"/>, but no week after the one that holds today. The value for the week that holds today
    /// is today's <see cref="Progress.Percent"/>.
    /// </summary>
    /// <remarks>
    /// It is today's tasks and milestones, each counted done from the day it was marked done in the app (CompletedUtc).
    /// That is when the app recorded it, not when the work was done, so the chart says "marked done". Tasks added later
    /// count as not done in the weeks before; a task that was reopened counts as not done in every week. A milestone
    /// counts as reached from its reached date. A date after today (a reached date typed ahead) counts as today.
    /// </remarks>
    public List<ProgressPoint> ProgressHistory(long projectId, DateOnly from, DateOnly to, DateOnly? today = null)
    {
        var day = today ?? DateOnly.FromDateTime(DateTime.Today);
        if (from > to) return new();
        var counted = tasks.List(projectId).Where(t => t.Status != WorkStatus.Cancelled).ToList(); // cancelled tasks do not count
        var list = milestones.List(projectId);
        var doneOn = DoneDates(projectId, counted, day);
        var points = new List<ProgressPoint>();
        foreach (var monday in Mondays(from, to < day ? to : day))
        {
            var at = monday.AddDays(6) < day ? monday.AddDays(6) : day;
            bool Done(ProjectTask t) => doneOn.TryGetValue(t.Id, out var d) && d <= at;
            bool Reached(Milestone m) => m.ReachedDate is { } r && (r < day ? r : day) <= at;
            var percent = list.Count == 0 ? MilestoneService.TaskShare(counted, Done)
                : MilestoneService.Earned(counted, list, Done, Reached).Sum(r => r.Earned);
            points.Add(new ProgressPoint(monday, at, percent, MilestoneService.Planned(list, at)));
        }
        return points;
    }

    /// <summary>
    /// The day each done task was marked done, never later than today. Tasks finished before 3.0 have no CompletedUtc:
    /// for them it is the last "Task completed" entry on the timeline, or else the day the task was recorded.
    /// </summary>
    private Dictionary<long, DateOnly> DoneDates(long projectId, List<ProjectTask> counted, DateOnly today)
    {
        var done = counted.Where(t => t.Status == WorkStatus.Done).ToList();
        Dictionary<long, DateOnly>? completed = null;
        if (done.Any(t => t.CompletedUtc is null))
            completed = timeline.List(projectId, TargetType.Task, kind: EventKind.TaskCompleted)
                .GroupBy(e => e.TargetId).ToDictionary(g => g.Key, g => DateOnly.FromDateTime(g.Max(e => e.SortKey)));
        var dates = new Dictionary<long, DateOnly>();
        foreach (var t in done)
        {
            var date = t.CompletedUtc is { } c ? Local(c)
                : completed!.TryGetValue(t.Id, out var logged) ? logged : Local(t.RecordedAtUtc);
            dates[t.Id] = date < today ? date : today;
        }
        return dates;
    }

    /// <summary>
    /// The planned percent over time: a first corner on the day the project was added, then one on each milestone target
    /// date after it, with the shares due by then. Milestones due on or before the day it was added are already due at the
    /// first corner. Empty when no milestone has a target date (there is no plan).
    /// </summary>
    public List<PlanPoint> PlannedCurve(long projectId)
    {
        var start = Added(projects.Get(projectId));
        var list = milestones.List(projectId);
        if (MilestoneService.Planned(list, start) is not { } first) return new();
        var points = new List<PlanPoint> { new(start, first) };
        foreach (var date in list.Where(m => m.TargetDate > start).Select(m => m.TargetDate!.Value).Distinct().Order())
            points.Add(new PlanPoint(date, MilestoneService.Planned(list, date)!.Value));
        return points;
    }

    /// <summary>
    /// The planned percent on a day of a <see cref="PlannedCurve"/>: it rises on each target date, not between them,
    /// so it is the same figure that "ahead" and "behind" are worked out from.
    /// </summary>
    public static double PlannedOn(IReadOnlyList<PlanPoint> curve, DateOnly day) => curve.LastOrDefault(c => c.Date <= day)?.Percent ?? 0;

    /// <summary>A planned curve as points to join with straight lines: flat until each target date, then up.</summary>
    public static List<PlanPoint> Steps(IReadOnlyList<PlanPoint> curve, DateOnly end)
    {
        var points = new List<PlanPoint>();
        for (var i = 0; i < curve.Count; i++)
        {
            if (i > 0) points.Add(new PlanPoint(curve[i].Date.AddDays(-1), curve[i - 1].Percent));
            points.Add(curve[i]);
        }
        if (curve.Count > 0 && curve[^1].Date < end) points.Add(new PlanPoint(end, curve[^1].Percent));
        return points;
    }

    /// <summary>
    /// The time logged on each day from <paramref name="from"/> to <paramref name="to"/>, days without time included as 0.
    /// The same entries as <see cref="TimeService.Entries"/>: one project's, general work's (<paramref name="projectId"/>
    /// null), or with <paramref name="everything"/> every project's and general work's. A running timer counts up to now.
    /// </summary>
    public List<DayMinutes> HoursByDay(long? projectId, DateOnly from, DateOnly to, bool everything = false, DateTime? nowUtc = null)
    {
        if (from > to) return new();
        var daily = TimeService.Daily(time.Entries(projectId, from, to, everything), nowUtc ?? DateTime.UtcNow);
        var days = new List<DayMinutes>();
        for (var d = from; d <= to; d = d.AddDays(1)) days.Add(new DayMinutes(d, daily.GetValueOrDefault(d)));
        return days;
    }

    /// <summary>
    /// The time logged in each week, per project, for every project and general work, weeks without time included.
    /// Projects removed from the app are left out, as on the Timesheet. A running timer counts up to now.
    /// </summary>
    public List<WeekMinutes> HoursByWeekAndProject(DateOnly from, DateOnly to, DateTime? nowUtc = null)
    {
        if (from > to) return new();
        var now = nowUtc ?? DateTime.UtcNow;
        var first = TimeService.Monday(from);
        var last = TimeService.Monday(to).AddDays(6);
        var order = projects.List().Select((p, i) => (p.Id, i)).ToDictionary(x => x.Id, x => x.i);
        var byWeek = time.Entries(null, first, last, everything: true).ToLookup(e => TimeService.Monday(e.WorkDate));
        return Mondays(from, to).Select(monday => new WeekMinutes(monday, byWeek[monday]
                .GroupBy(e => e.ProjectId)
                .Select(g => new ProjectMinutes(g.Key, g.Sum(e => e.MinutesAt(now))))
                .Where(p => p.Minutes > 0)
                .OrderBy(p => p.ProjectId is { } id ? order.GetValueOrDefault(id, int.MaxValue - 1) : int.MaxValue)
                .ToList()))
            .ToList();
    }

    /// <summary>
    /// The mails of each week by their message date, weeks without mails included: of one project, or of every project
    /// when <paramref name="projectId"/> is null. As on the Overview, only mails whose file is on disk count.
    /// Mails without a message date are in no week: <see cref="MailWeeks.WithoutDate"/> says how many there are, in any period.
    /// </summary>
    public MailWeeks MailsByWeek(long? projectId, DateOnly from, DateOnly to)
    {
        var ids = projectId is { } id ? new List<long> { id } : projects.List().Select(p => p.Id).ToList();
        var mails = ids.SelectMany(emails.List).Where(e => e.FileStatus == ItemStatus.Present).ToList();
        var withoutDate = mails.Count(e => e.MessageDate is null);
        if (from > to) return new MailWeeks(new(), withoutDate);
        var byWeek = mails.Where(e => e.MessageDate is not null).ToLookup(e => TimeService.Monday(e.MessageDate!.Value));
        var weeks = Mondays(from, to).Select(monday =>
        {
            var week = byWeek[monday].ToList();
            return new MailWeek(monday, week.Count, week.Count(e => e.Direction == EmailDirection.Sent),
                week.Count(e => e.Direction == EmailDirection.Received));
        }).ToList();
        return new MailWeeks(weeks, withoutDate);
    }

    /// <summary>
    /// One row per project in the app, in the order of the project list: from the day it was added to its last milestone
    /// target date, with done and planned percent and its milestones.
    /// </summary>
    public List<ScheduleRow> Schedule(DateOnly today) =>
        projects.List().Select(p =>
        {
            var progress = milestones.Progress(p.Id, today);
            var list = progress.Milestones.Select(m => m.Milestone).ToList(); // in the order of the milestone list
            return new ScheduleRow(p.Id, p.Name, Added(p), list.Max(m => m.TargetDate), progress.Percent, progress.Planned,
                list.Select(m => new ScheduleMilestone(m.Id, m.Name, m.Percent, m.TargetDate, m.ReachedDate, State(m, today))).ToList());
        }).ToList();

    /// <summary>Where a milestone stands on a day: reached, missed, due in the next 7 days, or coming.</summary>
    public static MilestoneState State(Milestone m, DateOnly today) =>
        m.ReachedDate is not null ? MilestoneState.Reached
        : m.TargetDate is not { } target ? MilestoneState.Coming
        : target < today ? MilestoneState.Late
        : target.DayNumber - today.DayNumber <= 14 ? MilestoneState.DueSoon
        : MilestoneState.Coming;

    /// <summary>
    /// Every task of a project, or with <paramref name="projectId"/> null every task in the app: general tasks and those of
    /// the projects still in the app. In the order of the task list: by due date, tasks without a date last.
    /// </summary>
    public List<TaskBlock> TaskStates(long? projectId, DateOnly today) =>
        (projectId is { } id ? tasks.List(id) : tasks.All())
        .Select(t => new TaskBlock(t.Id, t.Title, t.ProjectId, State(t, today), t.DueDate)).ToList();

    /// <summary>Where a task stands on a day.</summary>
    public static TaskState State(ProjectTask t, DateOnly today) => t.Status switch
    {
        WorkStatus.Done => TaskState.Done,
        WorkStatus.Cancelled => TaskState.Cancelled,
        _ => t.IsOverdueOn(today) ? TaskState.Overdue : TaskState.Open
    };

    /// <summary>
    /// The folders directly inside the project folder that are on disk, as the app last recorded them, with the files and
    /// folders inside each. Names in natural order. Files directly in the project folder are in no folder.
    /// </summary>
    public List<TopFolder> TopFolders(long projectId)
    {
        var root = projects.Get(projectId).RootPath;
        var prefix = Path.TrimEndingDirectorySeparator(root) + Path.DirectorySeparatorChar;
        var folders = files.Folders(projectId).Where(f => f.Status == ItemStatus.Present).ToList();
        var top = folders.Where(f => PathUtil.Same(PathUtil.Parent(f.CurrentPath), root))
            .GroupBy(f => f.CurrentPath, PathUtil.Comparer).Select(g => g.MaxBy(f => f.Id)!)
            .ToDictionary(f => f.CurrentPath, f => (Folder: f, Files: 0, Missing: 0, Subfolders: 0), PathUtil.Comparer);
        // The top folder that holds a path deeper down, or null for the top folders themselves and the project folder.
        string? TopOf(string path)
        {
            if (!PathUtil.IsUnder(path, root)) return null;
            var cut = path.IndexOf(Path.DirectorySeparatorChar, prefix.Length);
            return cut < 0 ? null : path[..cut];
        }
        foreach (var f in files.Files(projectId))
            if (TopOf(f.CurrentPath) is { } holder && top.TryGetValue(holder, out var c))
                top[holder] = c with { Files = c.Files + 1, Missing = c.Missing + (f.Status == ItemStatus.Missing ? 1 : 0) };
        foreach (var f in folders)
            if (TopOf(f.CurrentPath) is { } holder && top.TryGetValue(holder, out var c))
                top[holder] = c with { Subfolders = c.Subfolders + 1 };
        return top.Values
            .Select(c => new TopFolder(c.Folder.Id, c.Folder.Name, c.Folder.CurrentPath, c.Files, c.Missing, c.Subfolders))
            .OrderBy(f => f.Name, NaturalComparer.Instance).ToList();
    }

    /// <summary>The Mondays of the weeks that hold the days from <paramref name="from"/> to <paramref name="to"/>.</summary>
    private static IEnumerable<DateOnly> Mondays(DateOnly from, DateOnly to)
    {
        for (var monday = TimeService.Monday(from); monday <= to; monday = monday.AddDays(7)) yield return monday;
    }

    /// <summary>The day a project was added to the app, on this computer's calendar.</summary>
    private static DateOnly Added(Project p) => Local(p.CreatedRecordedAt);

    private static DateOnly Local(DateTime utc) => DateOnly.FromDateTime(utc.ToLocalTime());
}
