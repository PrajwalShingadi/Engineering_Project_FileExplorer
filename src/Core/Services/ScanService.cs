namespace ProjectFileTracker.Core.Services;

/// <param name="RootMissing">The project folder itself was not found; nothing was changed.</param>
/// <param name="Retry">Something was locked or still being written; scan again shortly.</param>
public sealed record ScanResult(bool RootMissing, bool Changed, bool Retry);

public sealed class ScanService(SqliteConnection db, TimelineService timeline, ProjectService projects, FileService files, EmailService emails)
{
    private readonly object _oneAtATime = new();
    private volatile CancellationTokenSource _stopping = new();
    private readonly Dictionary<long, int> _held = new(); // use only while holding db.FileGate

    /// <summary>Called after the disk has been read and before records are changed. Used by the tests.</summary>
    public Action<long>? BeforeApply { get; set; }

    private readonly object _fingerprintGate = new();
    private readonly HashSet<long> _toFingerprint = new(); // lock it before use
    private Thread? _fingerprinter;

    /// <summary>
    /// Checks the project folder against the records, then fills in the fingerprints of files that have none yet.
    /// The records are saved before any file is read whole, so a check of a big project shows its changes quickly.
    /// Pass false to fill in the fingerprints in the background instead of waiting for them.
    /// </summary>
    public ScanResult Scan(long projectId, bool fingerprintNow = true)
    {
        ScanResult result;
        lock (_oneAtATime)
        {
            // Files already read are not read again if the scan has to start over.
            var read = new Dictionary<DiskItem, string>();
            while (true)
                if (Attempt(projectId, read, _stopping.Token) is { } done) { result = done; break; }
        }
        if (result.RootMissing) return result;
        if (fingerprintNow) Fingerprint(projectId);
        else FingerprintLater(projectId);
        return result;
    }

    /// <summary>
    /// Fills in fingerprints on a background thread with low priority, so that neither the window nor the next
    /// check waits for it. Several projects asked for meanwhile are done one after another.
    /// </summary>
    public void FingerprintLater(long projectId)
    {
        lock (_toFingerprint)
        {
            _toFingerprint.Add(projectId);
            if (_fingerprinter is not null) return;
            _fingerprinter = new Thread(Fingerprinter) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "Fingerprints" };
            _fingerprinter.Start();
        }
    }

    private void Fingerprinter()
    {
        DiskReader.ReadQuietly(true);
        while (true)
        {
            long projectId;
            lock (_toFingerprint)
            {
                if (_toFingerprint.Count == 0 || _stopping.IsCancellationRequested) { _fingerprinter = null; return; }
                projectId = _toFingerprint.First();
                _toFingerprint.Remove(projectId);
            }
            // A fingerprint is only a help for recognising files later: a problem here must not stop the app.
            try { Fingerprint(projectId, true); }
            catch (Exception e) { ErrorLog.Write("Fingerprints", e); }
        }
    }

    /// <summary>
    /// The fingerprint (SHA-256 of the contents) lets the app recognise a file that was copied, or moved in a way
    /// that changed its Windows file ID. Reading every file whole is the slow part of a check, so it is done
    /// after the records are saved, smallest files first. Files that cannot be read now (open in another program,
    /// or kept only online) are tried again after the next check.
    /// </summary>
    public void Fingerprint(long projectId) => Fingerprint(projectId, false);

    private void Fingerprint(long projectId, bool quietly)
    {
        lock (_fingerprintGate)
        {
            var stop = _stopping.Token;
            // The database is only used at normal priority: a quiet thread can be kept waiting by a busy disk, and
            // would keep everyone else waiting while it holds the database.
            if (quietly) DiskReader.ReadQuietly(false);
            var todo = files.Files(projectId).Where(f => f.Status == ItemStatus.Present && f.Sha256 is null && f.SizeBytes > 0)
                .OrderBy(f => f.SizeBytes).ToList();
            if (quietly) DiskReader.ReadQuietly(true);
            // Saved a batch at a time: saving each on its own made the window wait for the disk thousands of times.
            var read = new List<(TrackedFile File, DiskItem Disk, string Sha)>();
            var since = System.Diagnostics.Stopwatch.StartNew();
            void Save()
            {
                if (read.Count == 0) return;
                // A slow write here would hold up the window, which waits for the database: write at normal priority.
                if (quietly) DiskReader.ReadQuietly(false);
                lock (db.FileGate)
                    db.Transaction(() =>
                    {
                        foreach (var (f, d, sha) in read) files.SetFingerprint(f.Id, d, sha);
                    });
                if (quietly) DiskReader.ReadQuietly(true);
                read.Clear();
                since.Restart();
            }
            try
            {
                foreach (var f in todo)
                {
                    if (stop.IsCancellationRequested) return;
                    if (read.Count >= 500 || since.ElapsedMilliseconds > 2000) Save();
                    DiskItem? d;
                    try { d = DiskReader.Read(f.CurrentPath); }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception) { continue; }
                    if (d is null || d.IsFolder || !Same(f, d)) continue; // changed since the check: the next check sees it
                    if (DiskReader.TryHash(d, stop) is { } sha) read.Add((f, d, sha));
                }
            }
            catch (OperationCanceledException) { }
            finally { Save(); }
        }
    }

    private static bool Same(TrackedFile f, DiskItem d) =>
        f.SizeBytes == d.Size && f.WindowsModifiedUtc == d.ModifiedUtc && new FileIdentity(f.VolumeSerial, f.FileId) == d.Identity;

    /// <summary>
    /// Keeps checks of a project from changing its records while the app itself is moving files about,
    /// so that a half finished copy or move is never recorded. A check asked for meanwhile reports "try again".
    /// </summary>
    public IDisposable Hold(long projectId)
    {
        lock (db.FileGate)
        {
            _held[projectId] = _held.GetValueOrDefault(projectId) + 1;
            db.NoteFileChange(projectId);
        }
        return new Release(() =>
        {
            lock (db.FileGate)
            {
                _held[projectId]--;
                db.NoteFileChange(projectId);
            }
        });
    }

    /// <summary>Whether the app is moving files of this project about right now. Use only while holding FileGate.</summary>
    internal bool Held(long projectId) => _held.GetValueOrDefault(projectId) > 0;

    private sealed class Release(Action release) : IDisposable
    {
        private Action? _release = release;
        public void Dispose() => Interlocked.Exchange(ref _release, null)?.Invoke();
    }

    /// <summary>Ends a running scan without changing anything, and returns when it has ended. Used when the app closes.</summary>
    public void CancelAndWait()
    {
        _stopping.Cancel();
        Thread? fingerprinter;
        lock (_toFingerprint)
        {
            _toFingerprint.Clear();
            fingerprinter = _fingerprinter;
        }
        fingerprinter?.Join();
        lock (_oneAtATime) lock (_fingerprintGate) _stopping = new CancellationTokenSource();
    }

    /// <summary>Returns null if the user changed the records while the disk was being read, so the scan must start again.</summary>
    private ScanResult? Attempt(long projectId, Dictionary<DiskItem, string> read, CancellationToken stop)
    {
        stop.ThrowIfCancellationRequested();
        long changesBefore;
        lock (db.FileGate)
        {
            if (_held.GetValueOrDefault(projectId) > 0) return new ScanResult(false, false, true);
            changesBefore = db.FileChanges(projectId);
        }
        var project = projects.Get(projectId);
        var root = project.RootPath;
        if (!Directory.Exists(root)) return new ScanResult(true, false, false);
        var snapshot = DiskReader.Scan(root, stop);
        // If the root itself cannot be listed, change nothing.
        if (snapshot.Unreadable.Any(u => PathUtil.Same(u.Path, root)))
        {
            Warn(projectId, project.Name, "The project folder could not be read");
            return new ScanResult(false, false, true);
        }

        bool Hidden(string path) => snapshot.Unreadable.Any(u => PathUtil.Same(path, u.Path) || PathUtil.IsUnder(path, u.Path));
        var stored = files.Folders(projectId)
            .Select(f => new StoredItem(f.Id, true, f.CurrentPath, new FileIdentity(f.VolumeSerial, f.FileId), 0, default, null, f.Status == ItemStatus.Present))
            .Concat(files.Files(projectId)
            .Select(f => new StoredItem(f.Id, false, f.CurrentPath, new FileIdentity(f.VolumeSerial, f.FileId), f.SizeBytes, f.WindowsModifiedUtc, f.Sha256, f.Status == ItemStatus.Present)))
            .Where(s => !Hidden(s.Path))
            // Present records first, so they get the first claim on a match.
            .OrderByDescending(s => s.Present).ThenBy(s => s.Id)
            .ToList();
        var prompts = Prompts(projectId);

        var hashes = new Dictionary<DiskItem, string?>(ReferenceEqualityComparer.Instance);
        string? Hash(DiskItem d)
        {
            if (hashes.TryGetValue(d, out var h)) return h;
            if (!read.TryGetValue(d, out var known))
            {
                known = DiskReader.TryHash(d, stop);
                if (known is not null) read[d] = known;
            }
            return hashes[d] = known;
        }

        var plan = Matcher.Plan(stored, snapshot.Items, prompts, Hash);

        // Read what must be read before opening the database transaction. Other files are read afterwards (Fingerprint).
        foreach (var (s, d) in plan.Links) if (!s.IsFolder && NeedsHash(s, d)) Hash(d);
        foreach (var (_, c) in plan.Prompts) foreach (var x in c) if (!x.Item.IsFolder) Hash(x.Item);
        var busy = plan.Links.Where(l => !l.Stored.IsFolder && Changed(l.Stored, l.Disk) && !NeedsHash(l.Stored, l.Disk)).Select(l => l.Disk)
            .Concat(plan.New.Where(d => !d.IsFolder)).Where(DiskReader.BeingWritten).ToHashSet(ReferenceEqualityComparer.Instance);

        BeforeApply?.Invoke(projectId);
        var changed = false;
        var retry = false;
        lock (db.FileGate)
        {
            stop.ThrowIfCancellationRequested();
            if (db.FileChanges(projectId) != changesBefore) return null;
            db.Transaction(() =>
            {
                foreach (var (path, problem) in snapshot.Unreadable)
                {
                    changed |= Warn(projectId, Path.GetFileName(path), $"Could not read: {path}. It will be tried again.", problem);
                    retry = true;
                }

                foreach (var (s, d) in plan.Links)
                {
                    var name = Path.GetFileName(d.Path);
                    var type = s.IsFolder ? TargetType.Folder : TargetType.File;
                    var details = $"Old path: {s.Path}\nNew path: {d.Path}";
                    if (!s.Present)
                    {
                        ExpirePrompts(s.IsFolder, s.Id, Array.Empty<Candidate>());
                        timeline.Detected(projectId, type, s.Id, s.IsFolder ? EventKind.FolderFound : EventKind.FileFound, name, "Found again", details);
                        changed = true;
                    }
                    if (!string.Equals(s.Path, d.Path, StringComparison.Ordinal))
                    {
                        if (!PathUtil.Same(PathUtil.Parent(s.Path), PathUtil.Parent(d.Path)))
                            timeline.Detected(projectId, type, s.Id, s.IsFolder ? EventKind.FolderMoved : EventKind.FileMoved, name, "Moved", details);
                        if (!string.Equals(Path.GetFileName(s.Path), name, StringComparison.Ordinal))
                            timeline.Detected(projectId, type, s.Id, s.IsFolder ? EventKind.FolderRenamed : EventKind.FileRenamed, name,
                                $"Renamed from {Path.GetFileName(s.Path)}", details);
                        changed = true;
                    }
                    var moved = !string.Equals(s.Path, d.Path, StringComparison.Ordinal);
                    var newId = d.Identity != s.Identity;
                    if (s.IsFolder)
                    {
                        if (moved || newId || !s.Present) { files.UpdateFolder(s.Id, root, d); changed = true; }
                        continue;
                    }
                    if (!Changed(s, d))
                    {
                        if (moved || !s.Present) files.UpdateFile(s.Id, d, s.Sha256);
                        continue;
                    }
                    // Changed in place: the old fingerprint no longer fits, and a new one is made after the check.
                    var sha = NeedsHash(s, d) ? Hash(d) : null;
                    if (busy.Contains(d) || (NeedsHash(s, d) && sha is null && !d.CloudOnly))
                    {
                        // Locked or still being written: keep the old details and try again.
                        files.UpdateFilePath(s.Id, d.Path);
                        changed |= Warn(projectId, name, $"Could not read yet: {d.Path}. It will be tried again.");
                        retry = true;
                        continue;
                    }
                    var statChanged = d.Size != s.Size || d.ModifiedUtc != s.ModifiedUtc;
                    var contentChanged = newId
                        ? (sha is null || s.Sha256 is null ? statChanged : sha != s.Sha256)
                        : statChanged;
                    files.UpdateFile(s.Id, d, sha);
                    if (contentChanged)
                    {
                        timeline.Detected(projectId, type, s.Id, EventKind.FileModified, name, "Modified",
                            $"Windows last modified: {Time.Show(d.ModifiedUtc)}\nSize: {d.Size} bytes");
                        changed = true;
                    }
                }

                foreach (var s in plan.Missing)
                {
                    ExpirePrompts(s.IsFolder, s.Id, Array.Empty<Candidate>());
                    if (s.Present) { MarkMissing(projectId, s); changed = true; }
                }

                foreach (var (s, candidates) in plan.Prompts)
                {
                    if (s.Present) { MarkMissing(projectId, s); changed = true; }
                    ExpirePrompts(s.IsFolder, s.Id, candidates);
                    var added = 0;
                    foreach (var c in candidates)
                    {
                        var existing = Prompts(projectId).FirstOrDefault(p => p.Status == PromptStatus.Pending && p.IsFolder == s.IsFolder
                            && p.MissingId == s.Id && PathUtil.Same(p.CandidatePath, c.Item.Path)
                            && p.CandidateFileId == c.Item.Identity.FileId);
                        if (existing is not null) continue;
                        db.Execute("""
                            INSERT INTO MatchPrompt(ProjectId,IsFolder,MissingId,CandidatePath,CandidateVolumeSerial,CandidateFileId,CandidateSha256,Reason,Status,CreatedAt)
                            VALUES(?,?,?,?,?,?,?,?,?,?)
                            """, projectId, s.IsFolder, s.Id, c.Item.Path, c.Item.Identity.VolumeSerial, c.Item.Identity.FileId,
                            c.Item.IsFolder ? null : Hash(c.Item), c.Reason, PromptStatus.Pending, DateTime.UtcNow);
                        added++;
                    }
                    if (added > 0 && !prompts.Any(p => p.Status == PromptStatus.Pending && p.IsFolder == s.IsFolder && p.MissingId == s.Id))
                    {
                        timeline.Detected(projectId, s.IsFolder ? TargetType.Folder : TargetType.File, s.Id, EventKind.MatchPrompted,
                            Path.GetFileName(s.Path), "Waiting for you to confirm a match",
                            string.Join("\n", candidates.Select(c => $"{c.Item.Path} ({c.Reason})")));
                        changed = true;
                    }
                }

                foreach (var d in plan.New.OrderByDescending(d => d.IsFolder).ThenBy(d => d.Path.Length))
                {
                    var name = Path.GetFileName(d.Path);
                    if (d.IsFolder)
                    {
                        var id = files.InsertFolder(projectId, root, d, FolderRole.Custom);
                        timeline.Detected(projectId, TargetType.Folder, id, EventKind.FolderAdded, name, "Folder added", d.Path);
                    }
                    else
                    {
                        // Still being written: wait. Its contents are read after the check (Fingerprint).
                        if (busy.Contains(d))
                        {
                            retry = true;
                            changed |= Warn(projectId, name, $"Could not read yet: {d.Path}. It will be tried again.");
                            continue;
                        }
                        var id = files.InsertFile(projectId, d, null);
                        timeline.Detected(projectId, TargetType.File, id, EventKind.FileAdded, name, "Added",
                            $"{d.Path}\nWindows created: {Time.Show(d.CreatedUtc)}\nWindows last modified: {Time.Show(d.ModifiedUtc)}");
                    }
                    changed = true;
                }

                files.RefreshParents(projectId);
                files.TouchSeen(projectId, snapshot.Items, snapshot.Unreadable.Count == 0);
                changed |= emails.Discover(projectId);
            });
        }
        return new ScanResult(false, changed, retry);
    }

    private static bool Changed(StoredItem s, DiskItem d) =>
        d.Identity != s.Identity || d.Size != s.Size || d.ModifiedUtc != s.ModifiedUtc;

    /// <summary>
    /// A file with a new Windows file ID is read during the check, to tell whether only its ID changed (some programs
    /// save that way) or its contents too. A file changed in place is not: its size or date already says so.
    /// </summary>
    private static bool NeedsHash(StoredItem s, DiskItem d) => d.Identity != s.Identity && s.Sha256 is not null;

    private void MarkMissing(long projectId, StoredItem s)
    {
        files.MarkMissing(s.IsFolder, s.Id);
        timeline.Detected(projectId, s.IsFolder ? TargetType.Folder : TargetType.File, s.Id,
            s.IsFolder ? EventKind.FolderMissing : EventKind.FileMissing, Path.GetFileName(s.Path), "Missing", "Last known path: " + s.Path);
    }

    internal void ExpirePrompts(bool isFolder, long missingId, IReadOnlyCollection<Candidate> keep)
    {
        var rows = db.Query("SELECT * FROM MatchPrompt WHERE IsFolder=? AND MissingId=? AND Status=?", MapPrompt, isFolder, missingId, PromptStatus.Pending);
        foreach (var p in rows)
            if (!keep.Any(c => PathUtil.Same(c.Item.Path, p.CandidatePath) && c.Item.Identity.FileId == p.CandidateFileId))
                db.Execute("UPDATE MatchPrompt SET Status=?,ResolvedAt=? WHERE Id=?", PromptStatus.Expired, DateTime.UtcNow, p.Id);
    }

    /// <summary>Logs a warning once a day for the same problem, so retries do not flood the timeline.</summary>
    private bool Warn(long projectId, string item, string summary, string details = "")
    {
        var since = Time.ToDb(DateTime.UtcNow.AddDays(-1));
        var seen = db.Query("SELECT Id FROM Event WHERE ProjectId=? AND Kind=? AND Summary=? AND RecordedAtUtc>?",
            r => r.Long("Id"), projectId, EventKind.ScanWarning, summary, since).Count > 0;
        if (seen) return false;
        timeline.Detected(projectId, TargetType.Project, projectId, EventKind.ScanWarning, item, summary, details);
        return true;
    }

    private static MatchPromptRow MapPrompt(SqliteConnection.DbRow r) => new(
        r.Long("Id"), r.Long("ProjectId"), r.Long("IsFolder") != 0, r.Long("MissingId"), r.Text("CandidatePath"),
        r.Text("CandidateVolumeSerial"), r.Text("CandidateFileId"), r.TextOrNull("CandidateSha256"), r.Text("Reason"),
        r.Enum<PromptStatus>("Status"));

    internal List<MatchPromptRow> Prompts(long projectId) =>
        db.Query("SELECT * FROM MatchPrompt WHERE ProjectId=? ORDER BY Id", MapPrompt, projectId);
}
