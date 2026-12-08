namespace ProjectFileTracker.Core.Services;

/// <summary>Notes can only be added. A correction is a new note that points to the original.</summary>
public sealed class NoteService(SqliteConnection db, TimelineService timeline)
{
    private static Note Map(SqliteConnection.DbRow r) => new(
        r.Long("Id"), r.Long("ProjectId"), r.Enum<TargetType>("TargetType"), r.Long("TargetId"), r.Text("Body"),
        r.Utc("RecordedAtUtc"), r.LongOrNull("CorrectsNoteId"));

    public Note Add(long projectId, TargetType type, long targetId, string body, long? correctsNoteId = null)
    {
        body = body.Trim();
        if (body.Length == 0) throw new ArgumentException("Write something in the note first.");
        if (correctsNoteId is { } original)
        {
            var o = Get(original);
            if (o.ProjectId != projectId || o.TargetType != type || o.TargetId != targetId)
                throw new ArgumentException("A correction must belong to the same item as the original note.");
        }
        long id = 0;
        db.Transaction(() =>
        {
            id = db.Insert("INSERT INTO Note(ProjectId,TargetType,TargetId,Body,RecordedAtUtc,CorrectsNoteId) VALUES(?,?,?,?,?,?)",
                projectId, type, targetId, body, DateTime.UtcNow, correctsNoteId);
            timeline.Recorded(projectId, type, targetId, correctsNoteId is null ? EventKind.NoteAdded : EventKind.NoteCorrected,
                ItemName(type, targetId), correctsNoteId is null ? "Note added" : "Note corrected", body);
        });
        return Get(id);
    }

    public Note Get(long id) => db.Query("SELECT * FROM Note WHERE Id=?", Map, id).Single();

    public List<Note> For(TargetType type, long targetId) =>
        db.Query("SELECT * FROM Note WHERE TargetType=? AND TargetId=? ORDER BY Id DESC", Map, type, targetId);

    /// <summary>Note count and latest note for every item of one type in a project.</summary>
    public Dictionary<long, (int Count, string Latest)> Summaries(long projectId, TargetType type) =>
        db.Query("SELECT * FROM Note WHERE ProjectId=? AND TargetType=? ORDER BY Id", Map, projectId, type)
          .GroupBy(n => n.TargetId)
          .ToDictionary(g => g.Key, g => (g.Count(), g.Last().Body.ReplaceLineEndings(" ")));

    private string ItemName(TargetType type, long id)
    {
        var sql = type switch
        {
            TargetType.Project => "SELECT Name AS N FROM Project WHERE Id=?",
            TargetType.Folder => "SELECT RelativePath AS N FROM Folder WHERE Id=?",
            TargetType.File => "SELECT FileName AS N FROM TrackedFile WHERE Id=?",
            TargetType.Email => "SELECT f.FileName AS N FROM Email e JOIN TrackedFile f ON f.Id=e.TrackedFileId WHERE e.Id=?",
            TargetType.Task => "SELECT Title AS N FROM Task WHERE Id=?",
            TargetType.Milestone => "SELECT Name AS N FROM Milestone WHERE Id=?",
            _ => "SELECT Kind AS N FROM DatedEvent WHERE Id=?"
        };
        return db.Query(sql, r => r.Text("N"), id).FirstOrDefault() ?? throw new ArgumentException("That item no longer exists.");
    }
}
