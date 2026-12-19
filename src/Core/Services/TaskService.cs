namespace ProjectFileTracker.Core.Services;

public sealed class TaskService(SqliteConnection db, TimelineService timeline)
{
    private static ProjectTask Map(SqliteConnection.DbRow r) => new(
        r.Long("Id"), r.Long("ProjectId"), r.Text("Title"), r.Text("Description"), r.DateOrNull("DueDate"),
        r.Enum<WorkStatus>("Status"), r.LongOrNull("MilestoneId"), r.Utc("RecordedAtUtc"));

    /// <summary>The task schedule: by due date, tasks without a date last.</summary>
    public List<ProjectTask> List(long projectId, WorkStatus? status = null) =>
        db.Query("SELECT * FROM Task WHERE ProjectId=?", Map, projectId)
          .Where(t => status is null || t.Status == status)
          .OrderBy(t => t.DueDate ?? DateOnly.MaxValue).ThenBy(t => t.Id).ToList();

    public ProjectTask Get(long id) => db.Query("SELECT * FROM Task WHERE Id=?", Map, id).Single();

    public List<long> LinkedFiles(long taskId) =>
        db.Query("SELECT TrackedFileId FROM TaskFileLink WHERE TaskId=?", r => r.Long("TrackedFileId"), taskId);

    public ProjectTask Create(long projectId, string title, string description, DateOnly? due, WorkStatus status, long? milestoneId,
        IReadOnlyCollection<long>? fileIds = null)
    {
        title = Validate(projectId, title, milestoneId);
        long id = 0;
        db.Transaction(() =>
        {
            id = db.Insert("INSERT INTO Task(ProjectId,Title,Description,DueDate,Status,MilestoneId,RecordedAtUtc) VALUES(?,?,?,?,?,?,?)",
                projectId, title, description.Trim(), due, status, milestoneId, DateTime.UtcNow);
            SetFiles(projectId, id, fileIds ?? Array.Empty<long>());
            timeline.Recorded(projectId, TargetType.Task, id, EventKind.TaskCreated, title, "Task created",
                due is null ? "No due date" : "Due " + Time.Show(due));
            if (status == WorkStatus.Done) timeline.Recorded(projectId, TargetType.Task, id, EventKind.TaskCompleted, title, "Task completed");
        });
        return Get(id);
    }

    public void Update(long taskId, string title, string description, DateOnly? due, WorkStatus status, long? milestoneId,
        IReadOnlyCollection<long> fileIds)
    {
        var old = Get(taskId);
        title = Validate(old.ProjectId, title, milestoneId);
        description = description.Trim();
        var oldFiles = LinkedFiles(taskId).OrderBy(x => x).ToList();
        var changes = new List<string>();
        void Compare(string field, string a, string b) { if (a != b) changes.Add($"{field}: {a} -> {b}"); }
        Compare("Title", old.Title, title);
        Compare("Description", old.Description, description);
        Compare("Due date", old.DueDate is null ? "none" : Time.Show(old.DueDate), due is null ? "none" : Time.Show(due));
        Compare("Status", Words(old.Status), Words(status));
        Compare("Milestone", MilestoneName(old.MilestoneId), MilestoneName(milestoneId));
        Compare("Linked files", FileNames(oldFiles), FileNames(fileIds.OrderBy(x => x).ToList()));
        if (changes.Count == 0) return;
        db.Transaction(() =>
        {
            db.Execute("UPDATE Task SET Title=?,Description=?,DueDate=?,Status=?,MilestoneId=? WHERE Id=?",
                title, description, due, status, milestoneId, taskId);
            SetFiles(old.ProjectId, taskId, fileIds);
            timeline.Recorded(old.ProjectId, TargetType.Task, taskId, EventKind.TaskEdited, title, "Task edited", string.Join("\n", changes));
            if (status == WorkStatus.Done && old.Status != WorkStatus.Done)
                timeline.Recorded(old.ProjectId, TargetType.Task, taskId, EventKind.TaskCompleted, title, "Task completed");
        });
    }

    public static string Words(WorkStatus s) => s switch
    {
        WorkStatus.NotStarted => "Not started", WorkStatus.InProgress => "In progress", WorkStatus.Cancelled => "Cancelled", _ => "Done"
    };

    /// <summary>Changes only the status, as the quick buttons do. The change is on the timeline like any edit.</summary>
    public void SetStatus(long taskId, WorkStatus status)
    {
        var t = Get(taskId);
        Update(taskId, t.Title, t.Description, t.DueDate, status, t.MilestoneId, LinkedFiles(taskId));
    }

    /// <summary>When a task is due, in words: "3 days late", "Due today", "In 4 days" or the date.</summary>
    public static string When(ProjectTask t, DateOnly today)
    {
        if (t.DueDate is not { } d) return "No due date";
        if (!t.IsOpen) return Time.Show(d);
        var days = d.DayNumber - today.DayNumber;
        return days switch
        {
            < -1 => $"{-days} days late",
            -1 => "1 day late",
            0 => "Due today",
            1 => "Due tomorrow",
            <= 7 => $"In {days} days",
            _ => Time.Show(d)
        };
    }

    /// <summary>The groups of the task list, in the order they are shown.</summary>
    public static readonly string[] Groups = { "Overdue", "Today", "Next 7 days", "Later", "No due date", "Done", "Cancelled" };

    /// <summary>Which group of the task list a task is in: what needs doing first comes first.</summary>
    public static string GroupOf(ProjectTask t, DateOnly today)
    {
        if (t.Status == WorkStatus.Done) return "Done";
        if (t.Status == WorkStatus.Cancelled) return "Cancelled";
        if (t.DueDate is not { } d) return "No due date";
        var days = d.DayNumber - today.DayNumber;
        return days < 0 ? "Overdue" : days == 0 ? "Today" : days <= 7 ? "Next 7 days" : "Later";
    }

    private string Validate(long projectId, string title, long? milestoneId)
    {
        title = title.Trim();
        if (title.Length == 0) throw new ArgumentException("Enter a task title.");
        if (milestoneId is { } m && db.Query("SELECT Id FROM Milestone WHERE Id=? AND ProjectId=?", r => r.Long("Id"), m, projectId).Count == 0)
            throw new ArgumentException("Unknown milestone.");
        return title;
    }

    private void SetFiles(long projectId, long taskId, IReadOnlyCollection<long> fileIds)
    {
        db.Execute("DELETE FROM TaskFileLink WHERE TaskId=?", taskId);
        foreach (var f in fileIds.Distinct())
        {
            if (db.Query("SELECT Id FROM TrackedFile WHERE Id=? AND ProjectId=?", r => r.Long("Id"), f, projectId).Count == 0)
                throw new ArgumentException("A linked file belongs to another project.");
            db.Execute("INSERT INTO TaskFileLink(TaskId,TrackedFileId) VALUES(?,?)", taskId, f);
        }
    }

    private string MilestoneName(long? id) => id is null ? "none"
        : db.Query("SELECT Name FROM Milestone WHERE Id=?", r => r.Text("Name"), id).Single();

    private string FileNames(IReadOnlyCollection<long> ids) => ids.Count == 0 ? "none"
        : string.Join(", ", ids.Select(i => db.Query("SELECT FileName FROM TrackedFile WHERE Id=?", r => r.Text("FileName"), i).Single()));
}
