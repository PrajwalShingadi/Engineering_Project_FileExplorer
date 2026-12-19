namespace ProjectFileTracker.Core.Services;

/// <summary>Milestones carry a share of the project (in percent). Progress grows as their tasks are finished.</summary>
public sealed class MilestoneService(SqliteConnection db, TimelineService timeline, TaskService tasks)
{
    private static Milestone Map(SqliteConnection.DbRow r) => new(
        r.Long("Id"), r.Long("ProjectId"), r.Text("Name"), (int)r.Long("Percent"), r.DateOrNull("TargetDate"), r.DateOrNull("ReachedDate"));

    public List<Milestone> List(long projectId) =>
        db.Query("SELECT * FROM Milestone WHERE ProjectId=?", Map, projectId)
          .OrderBy(m => m.TargetDate ?? DateOnly.MaxValue).ThenBy(m => m.Id).ToList();

    public Milestone Get(long id) => db.Query("SELECT * FROM Milestone WHERE Id=?", Map, id).Single();

    public Milestone Add(long projectId, string name, int percent, DateOnly? target)
    {
        name = Validate(projectId, null, name, percent);
        long id = 0;
        db.Transaction(() =>
        {
            id = db.Insert("INSERT INTO Milestone(ProjectId,Name,Percent,TargetDate) VALUES(?,?,?,?)", projectId, name, percent, target);
            timeline.Recorded(projectId, TargetType.Milestone, id, EventKind.MilestoneAdded, name, $"Milestone added ({percent}%)",
                target is null ? "" : "Target date " + Time.Show(target));
        });
        return Get(id);
    }

    /// <summary>Changes a milestone. Setting a reached date marks it reached; clearing it undoes that.</summary>
    public void Update(long id, string name, int percent, DateOnly? target, DateOnly? reached)
    {
        var old = Get(id);
        name = Validate(old.ProjectId, id, name, percent);
        var changes = new List<string>();
        void Compare(string field, string a, string b) { if (a != b) changes.Add($"{field}: {a} -> {b}"); }
        string D(DateOnly? d) => d is null ? "none" : Time.Show(d);
        Compare("Name", old.Name, name);
        Compare("Share", old.Percent + "%", percent + "%");
        Compare("Target date", D(old.TargetDate), D(target));
        Compare("Reached", D(old.ReachedDate), D(reached));
        if (changes.Count == 0) return;
        db.Transaction(() =>
        {
            db.Execute("UPDATE Milestone SET Name=?,Percent=?,TargetDate=?,ReachedDate=? WHERE Id=?", name, percent, target, reached, id);
            timeline.Recorded(old.ProjectId, TargetType.Milestone, id, EventKind.MilestoneEdited, name, "Milestone edited", string.Join("\n", changes));
            if (reached is { } date && reached != old.ReachedDate)
                timeline.Entered(old.ProjectId, TargetType.Milestone, id, EventKind.MilestoneReached, date, name, "Milestone reached");
        });
    }

    /// <summary>
    /// Each milestone earns its share in proportion to its finished tasks, or all of it once marked reached.
    /// With no milestones, progress is simply the share of tasks that are done.
    /// </summary>
    public Progress Progress(long projectId, DateOnly? today = null)
    {
        var day = today ?? DateOnly.FromDateTime(DateTime.Today);
        var all = tasks.List(projectId).Where(t => t.Status != WorkStatus.Cancelled).ToList(); // cancelled tasks do not count
        var milestones = List(projectId);
        if (milestones.Count == 0)
        {
            var percent = all.Count == 0 ? 0 : 100.0 * all.Count(t => t.Status == WorkStatus.Done) / all.Count;
            return new Progress(percent, 0, all.Count, new(), $"{all.Count(t => t.Status == WorkStatus.Done)} of {all.Count} tasks done");
        }
        // TODO Q8: confirm partial credit from finished tasks (current) or credit only when a milestone is reached.
        var rows = milestones.Select(m =>
        {
            var mine = all.Where(t => t.MilestoneId == m.Id).ToList();
            var done = mine.Count(t => t.Status == WorkStatus.Done);
            var fraction = m.ReachedDate is not null ? 1.0 : mine.Count == 0 ? 0.0 : (double)done / mine.Count;
            return new MilestoneProgress(m, done, mine.Count, m.Percent * fraction);
        }).ToList();
        // What was planned by today: the shares of the milestones whose target date has come.
        double? planned = milestones.Any(m => m.TargetDate is not null)
            ? milestones.Where(m => m.TargetDate is { } d && d <= day).Sum(m => m.Percent) : null;
        return new Progress(rows.Sum(r => r.Earned), milestones.Sum(m => m.Percent), all.Count(t => t.MilestoneId is null), rows,
            "From milestones and their tasks", planned);
    }

    /// <summary>Where a milestone stands today, in a word or two.</summary>
    public static string State(MilestoneProgress m, DateOnly today)
    {
        if (m.Milestone.ReachedDate is not null) return "Reached";
        if (m.Milestone.TargetDate is { } d && d < today) return "Late";
        if (m.TotalTasks > 0 && m.DoneTasks == m.TotalTasks) return "Ready to mark reached";
        if (m.Milestone.TargetDate is { } soon && soon.DayNumber - today.DayNumber <= 14) return "Due soon";
        return m.DoneTasks > 0 ? "Under way" : "Not started";
    }

    private string Validate(long projectId, long? self, string name, int percent)
    {
        name = name.Trim();
        if (name.Length == 0) throw new ArgumentException("Enter a milestone name.");
        if (percent < 0 || percent > 100) throw new ArgumentException("The share must be between 0 and 100.");
        var others = List(projectId).Where(m => m.Id != self).Sum(m => m.Percent);
        if (others + percent > 100) throw new ArgumentException($"Milestones would add up to {others + percent}%. Only {100 - others}% is left.");
        return name;
    }
}
