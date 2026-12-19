namespace ProjectFileTracker.Core.Services;

/// <summary>Something in a project that needs a look, for the Overview. <paramref name="Urgency"/> sorts the list: lower first.</summary>
public sealed record AttentionItem(TargetType Type, long Id, string What, string Why, int Urgency);

/// <summary>A project at a glance: what the Overview shows at the top.</summary>
public sealed record ProjectSummary(
    Progress Progress,
    int OpenTasks, int OverdueTasks, int DueThisWeek, int DoneTasks,
    MilestoneProgress? NextMilestone,
    int Mails, int MailsWithoutDetails, DateOnly? LatestMail,
    int Files, int MissingFiles,
    List<AttentionItem> Attention);

/// <summary>Puts together the numbers and the "needs attention" list of a project. It only reads.</summary>
public sealed class SummaryService(TaskService tasks, MilestoneService milestones, EmailService emails, FileService files)
{
    public ProjectSummary Summary(long projectId, DateOnly today)
    {
        var all = tasks.List(projectId);
        var open = all.Where(t => t.IsOpen).ToList();
        var progress = milestones.Progress(projectId, today);
        var mails = emails.List(projectId).Where(e => e.FileStatus == ItemStatus.Present).ToList();
        var tracked = files.Files(projectId);
        var attention = new List<AttentionItem>();

        foreach (var t in open)
        {
            if (t.DueDate is not { } d) continue;
            var days = d.DayNumber - today.DayNumber;
            if (days <= 7) attention.Add(new AttentionItem(TargetType.Task, t.Id, t.Title, TaskService.When(t, today), days));
        }
        foreach (var m in progress.Milestones)
        {
            var state = MilestoneService.State(m, today);
            var name = m.Milestone.Name;
            if (state == "Late")
                attention.Add(new AttentionItem(TargetType.Milestone, m.Milestone.Id, name,
                    $"Milestone late: target was {Time.Show(m.Milestone.TargetDate)}", m.Milestone.TargetDate!.Value.DayNumber - today.DayNumber));
            else if (state == "Ready to mark reached")
                attention.Add(new AttentionItem(TargetType.Milestone, m.Milestone.Id, name, "All its tasks are done. Mark it reached?", 20));
        }
        var noDetails = mails.Where(e => e.Direction is null || e.MessageDate is null).ToList();
        if (noDetails.Count > 0)
            attention.Add(new AttentionItem(TargetType.Email, noDetails[0].Id,
                noDetails.Count == 1 ? noDetails[0].Title : $"{noDetails.Count} mails",
                noDetails.Count == 1 ? "Mail details not filled in" : "Mail details not filled in (date, sent or received)", 30));

        var next = progress.Milestones.Where(m => m.Milestone.ReachedDate is null)
            .OrderBy(m => m.Milestone.TargetDate ?? DateOnly.MaxValue).ThenBy(m => m.Milestone.Id).FirstOrDefault();
        return new ProjectSummary(progress,
            open.Count, open.Count(t => t.IsOverdueOn(today)),
            open.Count(t => t.DueDate is { } d && d >= today && d.DayNumber - today.DayNumber <= 7),
            all.Count(t => t.Status == WorkStatus.Done),
            next,
            mails.Count, noDetails.Count, mails.Max(e => e.MessageDate),
            tracked.Count(f => f.Status == ItemStatus.Present), tracked.Count(f => f.Status == ItemStatus.Missing),
            attention.OrderBy(a => a.Urgency).ThenBy(a => a.What, StringComparer.CurrentCultureIgnoreCase).ToList());
    }
}
