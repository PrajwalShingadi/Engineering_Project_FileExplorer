namespace ProjectFileTracker.Core.Services;

/// <summary>The user's answers to match questions.</summary>
public sealed class MatchService(SqliteConnection db, TimelineService timeline, FileService files, ScanService scans)
{
    public List<MatchPromptRow> Pending(long projectId) =>
        scans.Prompts(projectId).Where(p => p.Status == PromptStatus.Pending).ToList();

    /// <summary>"Same file, link it".</summary>
    public void Confirm(long promptId)
    {
        var projectId = db.Query("SELECT ProjectId FROM MatchPrompt WHERE Id=?", r => r.Long("ProjectId"), promptId).Single();
        lock (db.FileGate)
        {
            db.NoteFileChange(projectId);
            var prompt = Pending(projectId).FirstOrDefault(p => p.Id == promptId)
                ?? throw new InvalidOperationException("This question has already been answered or is out of date.");
            var disk = DiskReader.Read(prompt.CandidatePath);
            if (disk is null || disk.IsFolder != prompt.IsFolder || disk.Identity.FileId != prompt.CandidateFileId)
                throw new InvalidOperationException("That item is no longer there. The list will be refreshed.");
            var sha = disk.IsFolder ? null : DiskReader.TryHash(disk);
            if (!disk.IsFolder && sha is null && !disk.CloudOnly)
                throw new InvalidOperationException("That file is in use. Close it and try again.");

            var root = db.Query("SELECT RootPath FROM Project WHERE Id=?", r => r.Text("RootPath"), projectId).Single();
            var oldPath = prompt.IsFolder ? files.Folder(prompt.MissingId).CurrentPath : files.File(prompt.MissingId).CurrentPath;
            db.Transaction(() =>
            {
                if (prompt.IsFolder) files.UpdateFolder(prompt.MissingId, root, disk);
                else files.UpdateFile(prompt.MissingId, disk, sha);
                var now = DateTime.UtcNow;
                db.Execute("UPDATE MatchPrompt SET Status=?,ResolvedAt=? WHERE Id=?", PromptStatus.Confirmed, now, promptId);
                db.Execute("UPDATE MatchPrompt SET Status=?,ResolvedAt=? WHERE Status=? AND ProjectId=? AND ((IsFolder=? AND MissingId=?) OR CandidatePath=?)",
                    PromptStatus.Expired, now, PromptStatus.Pending, projectId, prompt.IsFolder, prompt.MissingId, prompt.CandidatePath);
                timeline.Recorded(projectId, prompt.IsFolder ? TargetType.Folder : TargetType.File, prompt.MissingId, EventKind.MatchConfirmed,
                    Path.GetFileName(prompt.CandidatePath), "Match confirmed", $"Old path: {oldPath}\nNew path: {prompt.CandidatePath}");
            });
        }
        scans.Scan(projectId);
    }

    /// <summary>"Not the same, keep Missing". Applies to every candidate listed for that missing item.</summary>
    public void Reject(long projectId, bool isFolder, long missingId)
    {
        lock (db.FileGate)
        {
            db.NoteFileChange(projectId);
            var rows = Pending(projectId).Where(p => p.IsFolder == isFolder && p.MissingId == missingId).ToList();
            if (rows.Count == 0) return;
            var oldPath = isFolder ? files.Folder(missingId).CurrentPath : files.File(missingId).CurrentPath;
            db.Transaction(() =>
            {
                foreach (var p in rows)
                    db.Execute("UPDATE MatchPrompt SET Status=?,ResolvedAt=? WHERE Id=?", PromptStatus.Rejected, DateTime.UtcNow, p.Id);
                timeline.Recorded(projectId, isFolder ? TargetType.Folder : TargetType.File, missingId, EventKind.MatchRejected,
                    Path.GetFileName(oldPath), "Match rejected", string.Join("\n", rows.Select(p => p.CandidatePath)));
            });
        }
        scans.Scan(projectId);
    }
}
