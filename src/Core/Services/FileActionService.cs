using System.ComponentModel;
using System.Runtime.InteropServices;

namespace ProjectFileTracker.Core.Services;

/// <summary>The disk work itself. In the app Windows does it, so that it behaves like File Explorer.</summary>
public interface IDiskActions
{
    /// <summary>Copies a file or folder to a place where nothing is yet.</summary>
    void Copy(string source, string target);
    /// <summary>Moves or renames a file or folder to a place where nothing is yet.</summary>
    void Move(string source, string target);
    bool HasRecycleBin(string path);
    void Recycle(string path);
}

public sealed record PasteResult(List<string> Pasted, List<string> Problems);

/// <summary>
/// What the toolbar does to files: new, copy, move, rename and delete, asked for by the user on 5 December 2026
/// in place of the earlier "never rename, move or delete" rule. Nothing is ever written over, deleting only
/// goes to the Recycle Bin, and the records are moved along so that notes and history stay with their item.
/// This is the only class that changes user files after a project is set up.
/// </summary>
public sealed class FileActionService(SqliteConnection db, TimelineService timeline, ProjectService projects, FileService files,
    EmailService emails, ScanService scans)
{
    private const string OnlyInside = "That is not a folder of this project.";

    public TrackedFile NewFile(long projectId, string folder, string name, NewFileKind kind)
    {
        var project = projects.Get(projectId);
        var parent = Target(project, folder);
        name = ItemNames.Check(name);
        var extension = BlankDocument.Extension(kind);
        if (!name.EndsWith(extension, StringComparison.OrdinalIgnoreCase)) name += extension;
        var path = Path.Combine(parent, name);
        if (Exists(path)) throw new ArgumentException("Something with that name is already there.");
        lock (db.FileGate)
        {
            db.NoteFileChange(projectId);
            using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write)) BlankDocument.Write(kind, stream);
            var item = DiskReader.Read(path)!;
            long id = 0;
            db.Transaction(() =>
            {
                id = files.InsertFile(projectId, item, DiskReader.TryHash(item));
                files.RefreshParents(projectId);
                timeline.Recorded(projectId, TargetType.File, id, EventKind.FileAdded, name, "File created in the app", path);
                emails.Discover(projectId);
            });
            return files.File(id);
        }
    }

    /// <summary>Renames a file or folder and returns its new path.</summary>
    public string Rename(TargetType type, long id, string newName, IDiskActions disk)
    {
        var (project, path, isFolder) = Item(type, id);
        newName = ItemNames.Check(newName);
        var target = Path.Combine(PathUtil.Parent(path), newName);
        if (string.Equals(target, path, StringComparison.Ordinal)) return path;
        // On Windows a change of capitals only is the same place, and is allowed.
        if (!PathUtil.Same(target, path) && Exists(target)) throw new ArgumentException("Something with that name is already there.");
        using (scans.Hold(project.Id))
        {
            disk.Move(path, target);
            if (!ExistsAs(target, isFolder)) throw new IOException("Windows did not rename it.");
            Relink(project, path, target, isFolder);
        }
        return target;
    }

    /// <summary>
    /// Puts files or folders into a project folder. A name already in use gets a new one; nothing is written over.
    /// One item that cannot be done does not stop the others. Cancelling in Windows stops the rest.
    /// </summary>
    public PasteResult Paste(long projectId, string targetFolder, IReadOnlyList<string> sources, bool move, IDiskActions disk)
    {
        var project = projects.Get(projectId);
        var folder = Target(project, targetFolder);
        var result = new PasteResult(new(), new());
        foreach (var raw in sources)
        {
            var name = raw;
            try
            {
                var source = PathUtil.Normalize(raw);
                name = Path.GetFileName(source);
                var isFolder = Directory.Exists(source);
                if (!isFolder && !File.Exists(source)) throw new IOException("It is not there any more.");
                if (isFolder && (PathUtil.Same(source, folder) || PathUtil.IsUnder(folder, source)))
                    throw new ArgumentException("A folder cannot be put inside itself.");
                var all = projects.List();
                var from = all.FirstOrDefault(p => PathUtil.IsUnder(source, p.RootPath));
                if (move)
                {
                    if (all.Any(p => PathUtil.Same(p.RootPath, source) || PathUtil.IsUnder(p.RootPath, source)))
                        throw new ArgumentException("It holds a whole project, which cannot be moved here. Copy it instead.");
                    if (from is not null && from.Id != projectId)
                        throw new ArgumentException("Moving between projects would separate it from its notes. Copy it instead.");
                    if (PathUtil.Same(PathUtil.Parent(source), folder)) continue; // it is there already
                }
                var target = FreeName(folder, name, isFolder, move);
                using (scans.Hold(projectId))
                {
                    if (move) disk.Move(source, target);
                    else disk.Copy(source, target);
                    if (!ExistsAs(target, isFolder)) throw new IOException(move ? "Windows did not move it." : "Windows did not copy it.");
                    if (move && from is not null)
                    {
                        if (Exists(source)) throw new IOException("Only part of it could be moved. Check both places.");
                        Relink(project, source, target, isFolder);
                    }
                }
                result.Pasted.Add(target);
            }
            catch (OperationCanceledException) { break; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or Win32Exception or COMException)
            {
                result.Problems.Add($"{name}: {e.Message}");
            }
        }
        return result;
    }

    /// <summary>
    /// Copies one file from anywhere into a project folder, for example a mail saved on the desktop.
    /// A name already in use gets a new one; nothing is written over, and the original stays where it is.
    /// Returns where the copy is. The next check records it.
    /// </summary>
    public string CopyIn(long projectId, string targetFolder, string source)
    {
        var project = projects.Get(projectId);
        var folder = Target(project, targetFolder);
        source = PathUtil.Normalize(source);
        if (!File.Exists(source)) throw new ArgumentException("The file was not found:\n" + source);
        if (PathUtil.Same(PathUtil.Parent(source), folder)) return source; // it is there already
        var target = FreeName(folder, Path.GetFileName(source), false, false);
        File.Copy(source, target, false);
        return target;
    }

    /// <summary>
    /// Records mails saved in the mail folder straight away, without waiting for a full check of the project,
    /// which can take long on a big project. Only new files at new places are recorded: a mail that may have been
    /// moved (its file is known under another path) is left to the full check, so that its notes follow it.
    /// Returns whether a mail was added.
    /// </summary>
    public bool FindNewMails(long projectId)
    {
        var problems = new List<string>();
        try { return FindNewMails(projectId, problems); }
        finally { _mailProblems[projectId] = problems; }
    }

    private readonly System.Collections.Concurrent.ConcurrentDictionary<long, List<string>> _mailProblems = new();

    /// <summary>Mail files in the mail folder that could not be read at the last look, each with the reason.</summary>
    public List<string> MailProblems(long projectId) => _mailProblems.GetValueOrDefault(projectId) ?? new();

    private bool FindNewMails(long projectId, List<string> problems)
    {
        var folder = emails.EmailsFolder(projectId);
        if (folder is not { Status: ItemStatus.Present } || !Directory.Exists(folder.CurrentPath)) return false;
        List<string> onDisk;
        try
        {
            onDisk = Directory.EnumerateFiles(folder.CurrentPath, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true })
                .Where(f => EmailService.IsMail(f) && !PathUtil.IsIgnored(Path.GetFileName(f))).ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            problems.Add($"{folder.Name}: {e.Message}");
            return false;
        }

        // The disk is read outside the file lock, so a new folder or a rename never waits for it.
        var (places, identities) = Recorded(projectId);
        var read = new List<(string Path, DiskItem Item, string? Sha)>();
        foreach (var path in onDisk.Where(f => !places.Contains(f)))
        {
            DiskItem? item;
            try { item = DiskReader.Read(path); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or Win32Exception)
            {
                problems.Add($"{Path.GetFileName(path)}: {e.Message}");
                continue;
            }
            if (item is null || item.IsFolder || identities.Contains(item.Identity)) continue;
            var sha = DiskReader.TryHash(item);
            if (sha is null && !item.CloudOnly)
            {
                if (!DiskReader.Settled(item)) continue; // still being saved: the next look takes it
                problems.Add($"{Path.GetFileName(path)}: it is open in another program, so its contents could not be read yet. It is shown anyway.");
            }
            read.Add((path, item, sha));
        }
        if (read.Count == 0) return false;

        lock (db.FileGate)
        {
            // While the app is moving files about, nothing is recorded. The check asked for meanwhile comes back.
            if (scans.Held(projectId)) return false;
            // Ask again what is recorded: a full check or another look may have recorded these while the disk was read.
            (places, identities) = Recorded(projectId);
            var added = read.Where(x => !places.Contains(x.Path) && !identities.Contains(x.Item.Identity) && Unchanged(x.Item)).ToList();
            if (added.Count == 0) return false;
            db.NoteFileChange(projectId);
            db.Transaction(() =>
            {
                foreach (var (path, item, sha) in added)
                {
                    var id = files.InsertFile(projectId, item, sha);
                    timeline.Detected(projectId, TargetType.File, id, EventKind.FileAdded, Path.GetFileName(path), "Added",
                        $"{path}\nWindows created: {Time.Show(item.CreatedUtc)}\nWindows last modified: {Time.Show(item.ModifiedUtc)}");
                }
                // Once for the whole batch: both look at every record of the project.
                files.RefreshParents(projectId);
                emails.Discover(projectId);
            });
            return true;
        }
    }

    /// <summary>Where the recorded files are, and which files on disk they are.</summary>
    private (HashSet<string> Places, HashSet<FileIdentity> Identities) Recorded(long projectId)
    {
        var known = files.Files(projectId);
        return (known.Where(f => f.Status == ItemStatus.Present).Select(f => f.CurrentPath).ToHashSet(PathUtil.Comparer),
            known.Select(f => new FileIdentity(f.VolumeSerial, f.FileId)).ToHashSet());
    }

    /// <summary>Whether a file read a moment ago is still the same file, in the same place.</summary>
    private static bool Unchanged(DiskItem read)
    {
        try
        {
            return DiskReader.Read(read.Path) is { } now && now.Identity == read.Identity && now.Size == read.Size
                && now.ModifiedUtc == read.ModifiedUtc;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or Win32Exception) { return false; }
    }

    /// <summary>How many files and folders on disk are recorded inside a folder.</summary>
    public int CountInside(long folderId)
    {
        var folder = files.Folder(folderId);
        return files.Folders(folder.ProjectId).Count(f => f.Status == ItemStatus.Present && PathUtil.IsUnder(f.CurrentPath, folder.CurrentPath))
             + files.Files(folder.ProjectId).Count(f => f.Status == ItemStatus.Present && PathUtil.IsUnder(f.CurrentPath, folder.CurrentPath));
    }

    /// <summary>Sends a file or folder to the Recycle Bin. Its records, notes and history are kept.</summary>
    public void Delete(TargetType type, long id, IDiskActions disk)
    {
        var (project, path, isFolder) = Item(type, id);
        if (!disk.HasRecycleBin(path))
            throw new InvalidOperationException("This drive has no Recycle Bin (network and USB drives have none), so the app will not delete here.\n" +
                                                "If you are sure, delete it in File Explorer.");
        using (scans.Hold(project.Id))
        {
            disk.Recycle(path);
            if (Exists(path)) throw new IOException("Windows did not delete all of it.");
            MarkDeleted(project.Id, type, id, path, isFolder);
        }
    }

    // ---- checks ----

    private static bool Exists(string path) => File.Exists(path) || Directory.Exists(path);
    private static bool ExistsAs(string path, bool folder) => folder ? Directory.Exists(path) : File.Exists(path);

    private (Project Project, string Path, bool IsFolder) Item(TargetType type, long id)
    {
        var (projectId, path, status) = type switch
        {
            TargetType.Folder => files.Folder(id) is var f ? (f.ProjectId, f.CurrentPath, f.Status) : default,
            TargetType.File => files.File(id) is var f ? (f.ProjectId, f.CurrentPath, f.Status) : default,
            _ => throw new ArgumentException("A project's own folder cannot be renamed, moved or deleted here.")
        };
        var isFolder = type == TargetType.Folder;
        if (status != ItemStatus.Present || !ExistsAs(path, isFolder)) throw new ArgumentException("This item is not on disk any more.");
        var project = projects.Get(projectId);
        if (!PathUtil.IsUnder(path, project.RootPath)) throw new ArgumentException(OnlyInside);
        return (project, path, isFolder);
    }

    private static string Target(Project project, string folder)
    {
        var path = PathUtil.Normalize(folder);
        if (!PathUtil.Same(path, project.RootPath) && !PathUtil.IsUnder(path, project.RootPath)) throw new ArgumentException(OnlyInside);
        if (!Directory.Exists(path)) throw new ArgumentException("That folder was not found.");
        return path;
    }

    /// <summary>The name itself if it is free; otherwise the way File Explorer numbers copies.</summary>
    private static string FreeName(string folder, string name, bool isFolder, bool move)
    {
        var path = Path.Combine(folder, name);
        if (!Exists(path)) return path;
        var extension = isFolder ? "" : Path.GetExtension(name);
        var stem = name[..^extension.Length];
        if (stem.Length == 0) (stem, extension) = (name, "");
        for (var n = move ? 2 : 1; ; n++)
        {
            var mark = move ? $" ({n})" : n == 1 ? " - Copy" : $" - Copy ({n})";
            path = Path.Combine(folder, stem + mark + extension);
            if (!Exists(path)) return path;
        }
    }

    // ---- records ----

    private static DiskItem? TryRead(string path)
    {
        try { return DiskReader.Read(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or Win32Exception) { return null; }
    }

    /// <summary>Moves the records along with an item the app has just moved or renamed, so nothing has to be guessed.</summary>
    private void Relink(Project project, string oldPath, string newPath, bool isFolder)
    {
        bool Within(string path, bool folder) => (folder == isFolder && PathUtil.Same(path, oldPath)) || (isFolder && PathUtil.IsUnder(path, oldPath));
        string New(string path) => newPath + path[oldPath.Length..];
        lock (db.FileGate)
        {
            db.NoteFileChange(project.Id);
            db.Transaction(() =>
            {
                (TargetType Type, long Id)? top = null;
                foreach (var f in files.Folders(project.Id).Where(f => Within(f.CurrentPath, true)))
                {
                    var itself = PathUtil.Same(f.CurrentPath, oldPath);
                    if (itself && f.Status != ItemStatus.Present) continue; // an older record of the same name stays where it was
                    if (itself) top = (TargetType.Folder, f.Id);
                    if (f.Status == ItemStatus.Present && TryRead(New(f.CurrentPath)) is { IsFolder: true } d) files.UpdateFolder(f.Id, project.RootPath, d);
                    else files.Repath(true, f.Id, project.RootPath, New(f.CurrentPath));
                }
                foreach (var f in files.Files(project.Id).Where(f => Within(f.CurrentPath, false)))
                {
                    var itself = !isFolder;
                    if (itself && f.Status != ItemStatus.Present) continue;
                    if (itself) top = (TargetType.File, f.Id);
                    if (f.Status == ItemStatus.Present && TryRead(New(f.CurrentPath)) is { IsFolder: false } d) files.UpdateFile(f.Id, d, f.Sha256);
                    else files.Repath(false, f.Id, project.RootPath, New(f.CurrentPath));
                }
                foreach (var p in scans.Prompts(project.Id).Where(p => p.Status == PromptStatus.Pending && Within(p.CandidatePath, p.IsFolder)))
                    db.Execute("UPDATE MatchPrompt SET CandidatePath=? WHERE Id=?", New(p.CandidatePath), p.Id);

                files.RefreshParents(project.Id);
                if (top is { } t)
                {
                    var moved = !PathUtil.Same(PathUtil.Parent(oldPath), PathUtil.Parent(newPath));
                    var kind = isFolder ? (moved ? EventKind.FolderMoved : EventKind.FolderRenamed) : (moved ? EventKind.FileMoved : EventKind.FileRenamed);
                    timeline.Recorded(project.Id, t.Type, t.Id, kind, Path.GetFileName(newPath),
                        moved ? "Moved in the app" : "Renamed in the app from " + Path.GetFileName(oldPath),
                        $"Old path: {oldPath}\nNew path: {newPath}");
                }
                emails.Discover(project.Id);
            });
        }
    }

    private void MarkDeleted(long projectId, TargetType type, long id, string path, bool isFolder)
    {
        lock (db.FileGate)
        {
            db.NoteFileChange(projectId);
            db.Transaction(() =>
            {
                var gone = files.Folders(projectId)
                    .Where(f => f.Status == ItemStatus.Present && isFolder && (PathUtil.Same(f.CurrentPath, path) || PathUtil.IsUnder(f.CurrentPath, path)))
                    .Select(f => (Type: TargetType.Folder, f.Id, f.CurrentPath))
                    .Concat(files.Files(projectId)
                    .Where(f => f.Status == ItemStatus.Present && (isFolder ? PathUtil.IsUnder(f.CurrentPath, path) : f.Id == id))
                    .Select(f => (Type: TargetType.File, f.Id, f.CurrentPath)))
                    .ToList();
                foreach (var item in gone)
                {
                    var folder = item.Type == TargetType.Folder;
                    files.MarkMissing(folder, item.Id);
                    scans.ExpirePrompts(folder, item.Id, Array.Empty<Candidate>());
                    var itself = item.Type == type && item.Id == id;
                    timeline.Recorded(projectId, item.Type, item.Id, folder ? EventKind.FolderMissing : EventKind.FileMissing,
                        Path.GetFileName(item.CurrentPath),
                        itself ? "Moved to the Recycle Bin from the app" : "Moved to the Recycle Bin with its folder", "Path: " + item.CurrentPath);
                }
                files.RefreshParents(projectId);
            });
        }
    }
}
