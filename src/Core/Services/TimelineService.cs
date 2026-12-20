namespace ProjectFileTracker.Core.Services;

public sealed class TimelineService(SqliteConnection db)
{
    public void Detected(long? projectId, TargetType type, long id, EventKind kind, string item, string summary, string details = "") =>
        Add(projectId, type, id, kind, TimeLabel.DetectedAt, DateTime.UtcNow, null, item, summary, details);

    public void Recorded(long? projectId, TargetType type, long id, EventKind kind, string item, string summary, string details = "") =>
        Add(projectId, type, id, kind, TimeLabel.RecordedAt, DateTime.UtcNow, null, item, summary, details);

    public void Entered(long? projectId, TargetType type, long id, EventKind kind, DateOnly date, string item, string summary, string details = "") =>
        Add(projectId, type, id, kind, TimeLabel.EnteredDate, null, date, item, summary, details);

    private void Add(long? projectId, TargetType type, long id, EventKind kind, TimeLabel label, DateTime? time, DateOnly? date,
        string item, string summary, string details) =>
        db.Execute("""
            INSERT INTO Event(ProjectId,TargetType,TargetId,Kind,TimeLabel,EventTimeUtc,EnteredDate,RecordedAtUtc,ItemName,Summary,Details)
            VALUES(?,?,?,?,?,?,?,?,?,?,?)
            """, projectId, type, id, kind, label, time, date, DateTime.UtcNow, item, summary, details);

    /// <summary>
    /// Newest first. All filters are optional. A null <paramref name="projectId"/> means general work (tasks of no project);
    /// <paramref name="everything"/> lists every project's entries and the general ones together.
    /// </summary>
    public List<TimelineEntry> List(long? projectId, TargetType? type = null, long? targetId = null, EventKind? kind = null,
        DateOnly? from = null, DateOnly? to = null, string? search = null, bool everything = false)
    {
        TimelineEntry Map(SqliteConnection.DbRow r) => new(
            r.Long("Id"), r.LongOrNull("ProjectId"), r.Enum<TargetType>("TargetType"), r.Long("TargetId"), r.Enum<EventKind>("Kind"),
            r.Enum<TimeLabel>("TimeLabel"), r.UtcOrNull("EventTimeUtc"), r.DateOrNull("EnteredDate"), r.Utc("RecordedAtUtc"),
            r.Text("ItemName"), r.Text("Summary"), r.Text("Details"));
        var all = everything
            ? db.Query("SELECT e.* FROM Event e LEFT JOIN Project p ON p.Id=e.ProjectId WHERE p.Id IS NULL OR p.RemovedAt IS NULL", Map)
            : projectId is { } id ? db.Query("SELECT * FROM Event WHERE ProjectId=?", Map, id)
            : db.Query("SELECT * FROM Event WHERE ProjectId IS NULL", Map);
        return all
            .Where(e => type is null || (e.TargetType == type && (targetId is null || e.TargetId == targetId)))
            .Where(e => kind is null || e.Kind == kind)
            .Where(e => from is null || DateOnly.FromDateTime(e.SortKey) >= from)
            .Where(e => to is null || DateOnly.FromDateTime(e.SortKey) <= to)
            .Where(e => string.IsNullOrWhiteSpace(search)
                || (e.ItemName + " " + e.Summary + " " + e.Details).Contains(search.Trim(), StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(e => e.SortKey).ThenByDescending(e => e.Id)
            .ToList();
    }
}
