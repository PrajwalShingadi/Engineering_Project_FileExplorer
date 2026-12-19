namespace ProjectFileTracker.Core.Services;

/// <summary>
/// Something that needs a look, for the Overview. <paramref name="Urgency"/> sorts the list: lower first.
/// <paramref name="ProjectId"/> is null for a general task.
/// </summary>
public sealed record AttentionItem(TargetType Type, long Id, string What, string Why, int Urgency, long? ProjectId = null, string ProjectName = "");

/// <summary>A project at a glance: what the Overview shows at the top.</summary>
public sealed record ProjectSummary(
    Progress Progress,
    int OpenTasks, int OverdueTasks, int DueThisWeek, int DoneTasks,
    MilestoneProgress? NextMilestone,
    int Mails, int MailsWithoutDetails, DateOnly? LatestMail,
    int Files, int MissingFiles,
    List<AttentionItem> Attention);

/// <summary>One project in the list of all projects.</summary>
public sealed record ProjectRow(Project Project, Progress Progress, int OpenTasks, int OverdueTasks);

/// <summary>Every project and the general tasks at a glance.</summary>
public sealed record AllSummary(List<ProjectRow> Projects, int OpenTasks, int OverdueTasks, int DueThisWeek, int DoneTasks,
    int OpenGeneralTasks, List<AttentionItem> Attention);

/// <summary>Puts together the numbers and the "needs attention" list. It only reads.</summary>
public sealed class SummaryService(ProjectService projects, TaskService tasks, MilestoneService milestones, EmailService emails, FileService files)
{
    public ProjectSummary Summary(long projectId, DateOnly today)
    {
        var all = tasks.List(projectId);
        var open = all.Where(t => t.IsOpen).ToList();
        var progress = milestones.Progress(projectId, today);
        var mails = emails.List(projectId).Where(e => e.FileStatus == ItemStatus.Present).ToList();
        var tracked = files.Files(projectId);
        var attention = TaskAttention(open, today, projectId);
        foreach (var m in progress.Milestones)
        {
            var state = MilestoneService.State(m, today);
            var name = m.Milestone.Name;
            if (state == "Late")
                attention.Add(new AttentionItem(TargetType.Milestone, m.Milestone.Id, name,
                    $"Milestone late: target was {Time.Show(m.Milestone.TargetDate)}",
                    m.Milestone.TargetDate!.Value.DayNumber - today.DayNumber, projectId));
            else if (state == "Ready to mark reached")
                attention.Add(new AttentionItem(TargetType.Milestone, m.Milestone.Id, name, "All its tasks are done. Mark it reached?", 20, projectId));
        }
        var noDetails = mails.Where(e => e.Direction is null || e.MessageDate is null).ToList();
        if (noDetails.Count > 0)
            attention.Add(new AttentionItem(TargetType.Email, noDetails[0].Id,
                noDetails.Count == 1 ? noDetails[0].Title : $"{noDetails.Count} mails", "Details not filled in", 30, projectId));

        var next = progress.Milestones.Where(m => m.Milestone.ReachedDate is null)
            .OrderBy(m => m.Milestone.TargetDate ?? DateOnly.MaxValue).ThenBy(m => m.Milestone.Id).FirstOrDefault();
        return new ProjectSummary(progress,
            open.Count, open.Count(t => t.IsOverdueOn(today)), DueSoon(open, today), all.Count(t => t.Status == WorkStatus.Done),
            next,
            mails.Count, noDetails.Count, mails.Max(e => e.MessageDate),
            tracked.Count(f => f.Status == ItemStatus.Present), tracked.Count(f => f.Status == ItemStatus.Missing),
            Sort(attention));
    }

    /// <summary>All projects and the general tasks: each project's progress, and what needs attention anywhere.</summary>
    public AllSummary All(DateOnly today)
    {
        var rows = new List<ProjectRow>();
        var attention = new List<AttentionItem>();
        foreach (var p in projects.List())
        {
            var s = Summary(p.Id, today);
            rows.Add(new ProjectRow(p, s.Progress, s.OpenTasks, s.OverdueTasks));
            attention.AddRange(s.Attention.Select(a => a with { ProjectName = p.Name }));
        }
        var general = tasks.General().Where(t => t.IsOpen).ToList();
        attention.AddRange(TaskAttention(general, today, null).Select(a => a with { ProjectName = "General" }));
        var every = tasks.All();
        var open = every.Where(t => t.IsOpen).ToList();
        return new AllSummary(rows, open.Count, open.Count(t => t.IsOverdueOn(today)), DueSoon(open, today),
            every.Count(t => t.Status == WorkStatus.Done), general.Count, Sort(attention));
    }

    private static List<AttentionItem> TaskAttention(List<ProjectTask> open, DateOnly today, long? projectId)
    {
        var list = new List<AttentionItem>();
        foreach (var t in open)
        {
            if (t.DueDate is not { } d) continue;
            var days = d.DayNumber - today.DayNumber;
            if (days <= 7) list.Add(new AttentionItem(TargetType.Task, t.Id, t.Title, TaskService.When(t, today), days, projectId));
        }
        return list;
    }

    private static int DueSoon(List<ProjectTask> open, DateOnly today) =>
        open.Count(t => t.DueDate is { } d && d >= today && d.DayNumber - today.DayNumber <= 7);

    private static List<AttentionItem> Sort(List<AttentionItem> items) =>
        items.OrderBy(a => a.Urgency).ThenBy(a => a.What, StringComparer.CurrentCultureIgnoreCase).ToList();
}
