namespace ProjectFileTracker.Core.Services;

/// <summary>One line in the explorer's file list.</summary>
/// <param name="Id">The record, or null for an item that is waiting for a match answer.</param>
public sealed record BrowseEntry(bool IsFolder, long? Id, string Name, string FullPath, long? SizeBytes, DateTime? ModifiedUtc,
    DateTime? CreatedUtc, KindInfo Kind, int Notes, string LatestNote, bool Missing, bool Waiting);

public enum SortColumn { Name, Modified, Type, Size, Notes }

public sealed record Crumb(string Name, Location Location);

/// <summary>What the explorer shows. It only reads: records from the app's database, and folder dates from the disk.</summary>
public sealed class BrowseService(ProjectService projects, FileService files, NoteService notes, MatchService matches)
{
    public string PathOf(Location at) => at.FolderId is { } id ? files.Folder(id).CurrentPath : projects.Get(at.ProjectId).RootPath;

    /// <summary>The folder that contains this one, or null at the project's own folder.</summary>
    public Location? Parent(Location at)
    {
        if (at.FolderId is null) return null;
        return new Location(at.ProjectId, FolderAt(files.Folders(at.ProjectId), PathUtil.Parent(PathOf(at)))?.Id);
    }

    /// <summary>The address bar: the project first, then each folder down to this one.</summary>
    public List<Crumb> Crumbs(Location at)
    {
        var project = projects.Get(at.ProjectId);
        var result = new List<Crumb>();
        if (at.FolderId is { } id)
        {
            var folders = files.Folders(at.ProjectId);
            for (var folder = folders.FirstOrDefault(f => f.Id == id); folder is not null;
                 folder = FolderAt(folders, PathUtil.Parent(folder.CurrentPath)))
                result.Add(new Crumb(folder.Name, new Location(at.ProjectId, folder.Id)));
        }
        result.Add(new Crumb(project.Name, new Location(at.ProjectId, null)));
        result.Reverse();
        return result;
    }

    private static Folder? FolderAt(IEnumerable<Folder> folders, string path) =>
        folders.Where(f => PathUtil.Same(f.CurrentPath, path)).OrderBy(f => f.Status).ThenByDescending(f => f.Id).FirstOrDefault();

    /// <summary>
    /// Understands a path typed into the address bar: a full path inside any project, or a path inside the current project.
    /// A file's path gives its folder, with the file to select. Returns null if no project has it.
    /// </summary>
    public (Location Location, string? Select)? Resolve(string typed, long? currentProject)
    {
        typed = typed.Trim().Trim('"').Trim();
        if (typed.Length == 0) return null;
        string path;
        try
        {
            if (Path.IsPathFullyQualified(typed)) path = PathUtil.Normalize(typed);
            else if (currentProject is { } current) path = PathUtil.Normalize(Path.Combine(projects.Get(current).RootPath, typed));
            else return null;
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return null; }

        foreach (var p in projects.List())
        {
            if (PathUtil.Same(path, p.RootPath)) return (new Location(p.Id, null), null);
            if (!PathUtil.IsUnder(path, p.RootPath)) continue;
            var folders = files.Folders(p.Id);
            if (FolderAt(folders, path) is { } folder) return (new Location(p.Id, folder.Id), null);
            var file = files.Files(p.Id).Where(f => PathUtil.Same(f.CurrentPath, path)).OrderBy(f => f.Status).FirstOrDefault();
            if (file is null) return null;
            return (new Location(p.Id, FolderAt(folders, PathUtil.Parent(file.CurrentPath))?.Id), file.CurrentPath);
        }
        return null;
    }

    /// <summary>The folders and files directly inside a place, folders first. Missing records are kept and listed last.</summary>
    public List<BrowseEntry> List(Location at)
    {
        var path = PathOf(at);
        bool Here(string child) => PathUtil.Same(PathUtil.Parent(child), path);
        var folderNotes = notes.Summaries(at.ProjectId, TargetType.Folder);
        var fileNotes = notes.Summaries(at.ProjectId, TargetType.File);
        var result = new List<BrowseEntry>();

        foreach (var f in files.Folders(at.ProjectId).Where(f => Here(f.CurrentPath)))
        {
            folderNotes.TryGetValue(f.Id, out var n);
            var missing = f.Status == ItemStatus.Missing;
            result.Add(new BrowseEntry(true, f.Id, f.Name, f.CurrentPath, null, missing ? null : FolderDate(f.CurrentPath),
                f.WindowsCreatedUtc, FileKinds.Folder, n.Count, n.Latest ?? "", missing, false));
        }
        foreach (var f in files.Files(at.ProjectId).Where(f => Here(f.CurrentPath)))
        {
            fileNotes.TryGetValue(f.Id, out var n);
            result.Add(new BrowseEntry(false, f.Id, f.FileName, f.CurrentPath, f.SizeBytes, f.WindowsModifiedUtc, f.WindowsCreatedUtc,
                FileKinds.Of(f.FileName), n.Count, n.Latest ?? "", f.Status == ItemStatus.Missing, false));
        }
        // Items that are on disk but not linked yet, because the app is waiting for an answer.
        foreach (var g in matches.Pending(at.ProjectId).Where(p => Here(p.CandidatePath)).GroupBy(p => p.CandidatePath, PathUtil.Comparer))
        {
            if (result.Any(e => !e.Missing && PathUtil.Same(e.FullPath, g.Key))) continue;
            var folder = g.First().IsFolder;
            var name = Path.GetFileName(g.Key);
            result.Add(new BrowseEntry(folder, null, name, g.Key, null, null, null, folder ? FileKinds.Folder : FileKinds.Of(name),
                0, "", false, true));
        }
        return Sort(result, SortColumn.Name, true);
    }

    private static DateTime? FolderDate(string path)
    {
        try { return Directory.Exists(path) ? Directory.GetLastWriteTimeUtc(path) : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Folders stay above files and Missing items stay at the bottom, whichever column is sorted.</summary>
    public static List<BrowseEntry> Sort(IEnumerable<BrowseEntry> entries, SortColumn column, bool ascending)
    {
        var grouped = entries.OrderBy(e => e.Missing).ThenByDescending(e => e.IsFolder);
        IOrderedEnumerable<BrowseEntry> By<T>(Func<BrowseEntry, T> key, IComparer<T>? comparer = null) =>
            ascending ? grouped.ThenBy(key, comparer) : grouped.ThenByDescending(key, comparer);
        var sorted = column switch
        {
            SortColumn.Modified => By(e => e.ModifiedUtc ?? DateTime.MinValue),
            SortColumn.Type => By(e => e.Kind.Label, StringComparer.OrdinalIgnoreCase),
            SortColumn.Size => By(e => e.SizeBytes ?? -1),
            SortColumn.Notes => By(e => e.Notes),
            _ => By(e => e.Name, NaturalComparer.Instance)
        };
        return sorted.ThenBy(e => e.Name, NaturalComparer.Instance).ToList();
    }

    /// <summary>The latest note on a folder, shown above its contents as "what this folder is".</summary>
    public string About(Location at) =>
        at.FolderId is { } id ? notes.For(TargetType.Folder, id).FirstOrDefault()?.Body ?? "" : "";
}
