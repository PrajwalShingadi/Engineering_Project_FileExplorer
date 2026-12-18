namespace ProjectFileTracker.Core.Services;

/// <summary>Reading and recording tracked files and folders. Only the app's own records are written.</summary>
public sealed class FileService(SqliteConnection db)
{
    private static TrackedFile MapFile(SqliteConnection.DbRow r) => new(
        r.Long("Id"), r.Long("ProjectId"), r.LongOrNull("FolderId"), r.Text("CurrentPath"), r.Text("FileName"),
        r.Text("VolumeSerial"), r.Text("FileId"), r.Long("SizeBytes"), r.Utc("WindowsCreatedUtc"), r.Utc("WindowsModifiedUtc"),
        r.TextOrNull("Sha256"), r.Enum<ItemStatus>("Status"), r.Utc("LinkedAt"), r.Utc("LastSeenAt"));

    private static Folder MapFolder(SqliteConnection.DbRow r) => new(
        r.Long("Id"), r.Long("ProjectId"), r.Text("CurrentPath"), r.Text("RelativePath"), r.Text("VolumeSerial"), r.Text("FileId"),
        r.Enum<FolderRole>("Role"), r.Enum<ItemStatus>("Status"), r.Utc("WindowsCreatedUtc"), r.Utc("LinkedAt"));

    public List<TrackedFile> Files(long projectId) =>
        db.Query("SELECT * FROM TrackedFile WHERE ProjectId=? ORDER BY CurrentPath", MapFile, projectId);

    /// <summary>Files whose names end in .msg or .eml. Checked again with EmailService.IsMail.</summary>
    internal List<TrackedFile> Mails(long projectId) =>
        db.Query("SELECT * FROM TrackedFile WHERE ProjectId=? AND (FileName LIKE '%.msg' OR FileName LIKE '%.eml') ORDER BY CurrentPath", MapFile, projectId);

    public TrackedFile File(long id) => db.Query("SELECT * FROM TrackedFile WHERE Id=?", MapFile, id).Single();

    public List<Folder> Folders(long projectId) =>
        db.Query("SELECT * FROM Folder WHERE ProjectId=? ORDER BY CurrentPath", MapFolder, projectId);

    public Folder Folder(long id) => db.Query("SELECT * FROM Folder WHERE Id=?", MapFolder, id).Single();

    internal long InsertFolder(long projectId, string root, DiskItem d, FolderRole role)
    {
        var now = DateTime.UtcNow;
        return db.Insert("""
            INSERT INTO Folder(ProjectId,CurrentPath,RelativePath,VolumeSerial,FileId,Role,Status,WindowsCreatedUtc,LinkedAt,LastSeenAt)
            VALUES(?,?,?,?,?,?,?,?,?,?)
            """, projectId, d.Path, Path.GetRelativePath(root, d.Path), d.Identity.VolumeSerial, d.Identity.FileId, role,
            ItemStatus.Present, d.CreatedUtc, now, now);
    }

    internal void UpdateFolder(long id, string root, DiskItem d) =>
        db.Execute("UPDATE Folder SET CurrentPath=?,RelativePath=?,VolumeSerial=?,FileId=?,Status=?,WindowsCreatedUtc=?,LastSeenAt=? WHERE Id=?",
            d.Path, Path.GetRelativePath(root, d.Path), d.Identity.VolumeSerial, d.Identity.FileId, ItemStatus.Present, d.CreatedUtc, DateTime.UtcNow, id);

    internal long InsertFile(long projectId, DiskItem d, string? sha)
    {
        var now = DateTime.UtcNow;
        return db.Insert("""
            INSERT INTO TrackedFile(ProjectId,CurrentPath,FileName,VolumeSerial,FileId,SizeBytes,WindowsCreatedUtc,WindowsModifiedUtc,Sha256,Status,LinkedAt,LastSeenAt)
            VALUES(?,?,?,?,?,?,?,?,?,?,?,?)
            """, projectId, d.Path, Path.GetFileName(d.Path), d.Identity.VolumeSerial, d.Identity.FileId, d.Size, d.CreatedUtc, d.ModifiedUtc,
            sha, ItemStatus.Present, now, now);
    }

    internal void UpdateFile(long id, DiskItem d, string? sha) =>
        db.Execute("""
            UPDATE TrackedFile SET CurrentPath=?,FileName=?,VolumeSerial=?,FileId=?,SizeBytes=?,WindowsCreatedUtc=?,WindowsModifiedUtc=?,
            Sha256=?,Status=?,LastSeenAt=? WHERE Id=?
            """, d.Path, Path.GetFileName(d.Path), d.Identity.VolumeSerial, d.Identity.FileId, d.Size, d.CreatedUtc, d.ModifiedUtc,
            sha, ItemStatus.Present, DateTime.UtcNow, id);

    /// <summary>Records only a new path, when the content cannot be read yet.</summary>
    internal void UpdateFilePath(long id, string path) =>
        db.Execute("UPDATE TrackedFile SET CurrentPath=?,FileName=?,Status=? WHERE Id=?", path, Path.GetFileName(path), ItemStatus.Present, id);

    /// <summary>Changes only where a record points, keeping whether it is present or Missing.</summary>
    internal void Repath(bool isFolder, long id, string root, string path)
    {
        if (isFolder) db.Execute("UPDATE Folder SET CurrentPath=?,RelativePath=? WHERE Id=?", path, Path.GetRelativePath(root, path), id);
        else db.Execute("UPDATE TrackedFile SET CurrentPath=?,FileName=? WHERE Id=?", path, Path.GetFileName(path), id);
    }

    internal void MarkMissing(bool isFolder, long id) =>
        db.Execute($"UPDATE {(isFolder ? "Folder" : "TrackedFile")} SET Status=? WHERE Id=?", ItemStatus.Missing, id);

    public static readonly TimeSpan SeenPrecision = TimeSpan.FromMinutes(10);

    /// <summary>
    /// Remembers when each item was last seen on disk, to within ten minutes: writing every record at every check
    /// made a check of a big project slow.
    /// </summary>
    /// <param name="all">Every folder could be read, so every present record was seen.</param>
    internal void TouchSeen(long projectId, IReadOnlyList<DiskItem> disk, bool all = false)
    {
        var now = DateTime.UtcNow;
        if (all)
        {
            var stale = now - SeenPrecision;
            db.Execute("UPDATE TrackedFile SET LastSeenAt=? WHERE ProjectId=? AND Status=? AND LastSeenAt<?", now, projectId, ItemStatus.Present, stale);
            db.Execute("UPDATE Folder SET LastSeenAt=? WHERE ProjectId=? AND Status=? AND LastSeenAt<?", now, projectId, ItemStatus.Present, stale);
            return;
        }
        var seen = disk.Select(d => d.Path).ToHashSet(PathUtil.Comparer);
        foreach (var f in Files(projectId).Where(f => f.Status == ItemStatus.Present && seen.Contains(f.CurrentPath) && now - f.LastSeenAt > SeenPrecision))
            db.Execute("UPDATE TrackedFile SET LastSeenAt=? WHERE Id=?", now, f.Id);
        foreach (var f in Folders(projectId).Where(f => f.Status == ItemStatus.Present && seen.Contains(f.CurrentPath)))
            db.Execute("UPDATE Folder SET LastSeenAt=? WHERE Id=?", now, f.Id);
    }

    /// <summary>Saves a file's fingerprint (SHA-256 of its contents), read after the check that recorded it.</summary>
    /// Saved only if the record still points at that file as it was when read.
    internal void SetFingerprint(long id, DiskItem read, string sha) =>
        db.Execute("""
            UPDATE TrackedFile SET Sha256=? WHERE Id=? AND Sha256 IS NULL AND Status=? AND CurrentPath=?
            AND SizeBytes=? AND WindowsModifiedUtc=? AND VolumeSerial=? AND FileId=?
            """, sha, id, ItemStatus.Present, read.Path, read.Size, read.ModifiedUtc, read.Identity.VolumeSerial, read.Identity.FileId);

    internal void RefreshParents(long projectId)
    {
        var folders = new Dictionary<string, long>(PathUtil.Comparer);
        foreach (var f in Folders(projectId).Where(f => f.Status == ItemStatus.Present)) folders[f.CurrentPath] = f.Id;
        foreach (var file in Files(projectId).Where(f => f.Status == ItemStatus.Present))
        {
            long? parent = folders.TryGetValue(PathUtil.Parent(file.CurrentPath), out var id) ? id : null;
            if (parent != file.FolderId) db.Execute("UPDATE TrackedFile SET FolderId=? WHERE Id=?", parent, file.Id);
        }
    }
}
