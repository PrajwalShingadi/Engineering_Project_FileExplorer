namespace ProjectFileTracker.Core.Services;

/// <summary>Dates the user types in. They cannot be edited; a wrong one is corrected by a new entry.</summary>
public sealed class DatedEventService(SqliteConnection db, TimelineService timeline)
{
    public static readonly string[] CommonKinds = { "Inputs received", "Outputs given", "Q&A submitted" };

    public List<DatedEvent> List(long projectId) =>
        db.Query("""
            SELECT d.*, EXISTS(SELECT 1 FROM DatedEvent c WHERE c.CorrectsId=d.Id) AS Corrected FROM DatedEvent d WHERE d.ProjectId=?
            """, r => new DatedEvent(r.Long("Id"), r.Long("ProjectId"), r.Text("Kind"), r.DateOrNull("EnteredDate")!.Value,
                r.Utc("RecordedAtUtc"), r.LongOrNull("TrackedFileId"), r.LongOrNull("CorrectsId"), r.Long("Corrected") != 0), projectId)
          .OrderByDescending(d => d.EnteredDate).ThenByDescending(d => d.Id).ToList();

    public long Add(long projectId, string kind, DateOnly date, string note = "", long? fileId = null, long? correctsId = null)
    {
        kind = kind.Trim();
        if (kind.Length == 0) throw new ArgumentException("Enter what the date is for.");
        var existing = List(projectId);
        if (correctsId is { } c && existing.All(d => d.Id != c || d.IsCorrected))
            throw new ArgumentException("That date cannot be corrected. Correct the newest version instead.");
        long id = 0;
        db.Transaction(() =>
        {
            id = db.Insert("INSERT INTO DatedEvent(ProjectId,Kind,EnteredDate,RecordedAtUtc,TrackedFileId,CorrectsId) VALUES(?,?,?,?,?,?)",
                projectId, kind, date, DateTime.UtcNow, fileId, correctsId);
            var detail = fileId is null ? "" : "File: " + db.Query("SELECT FileName FROM TrackedFile WHERE Id=? AND ProjectId=?",
                r => r.Text("FileName"), fileId, projectId).Single();
            if (correctsId is { } o)
            {
                var original = existing.Single(d => d.Id == o);
                timeline.Recorded(projectId, TargetType.DatedEvent, id, EventKind.DateCorrected, kind, "Date corrected",
                    $"Was: {original.Kind}, {Time.Show(original.EnteredDate)}\nNow: {kind}, {Time.Show(date)}");
            }
            timeline.Entered(projectId, TargetType.DatedEvent, id, EventKind.DateEntered, date, kind, kind, detail);
            if (!string.IsNullOrWhiteSpace(note)) new NoteService(db, timeline).Add(projectId, TargetType.DatedEvent, id, note);
        });
        return id;
    }
}
