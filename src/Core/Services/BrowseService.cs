namespace ProjectFileTracker.Core.Services;

/// <summary>A project's own folder, or one folder or file in it, as shown on the map.</summary>
/// <param name="Id">The record, or null for an item that is waiting for a match answer.</param>
public sealed record BrowseEntry(bool IsFolder, long? Id, string Name, string FullPath, long? SizeBytes, DateTime? ModifiedUtc,
    DateTime? CreatedUtc, KindInfo Kind, int Notes, string LatestNote, bool Missing, bool Waiting);

/// <summary>What the map shows. It only reads the app's own records.</summary>
public sealed class BrowseService(FileService files, NoteService notes, MatchService matches)
{
    /// <summary>
    /// A project as a tree. A closed project comes without its branches. Missing records are kept, but only shown
    /// when <see cref="FoldState.ShowMissing"/> holds the project. Items waiting for a match answer are included without a record.
    /// </summary>
    public MapBranch Map(Project project, bool open, FoldState? folds = null)
    {
        var folders = files.Folders(project.Id);
        var all = files.Files(project.Id);
        notes.Summaries(project.Id, TargetType.Project).TryGetValue(project.Id, out var own);
        var root = new MapBranch(project.Id, new BrowseEntry(true, project.Id, project.Name, project.RootPath, null, null,
            project.CreatedRecordedAt, FileKinds.Folder, own.Count, own.Latest ?? "", false, false), true)
        {
            Open = open,
            Inside = folders.Count(f => f.Status == ItemStatus.Present) + all.Count(f => f.Status == ItemStatus.Present)
        };
        var showMissing = folds is null || folds.ShowMissing.Contains(project.Id);
        if (!showMissing) root.HiddenMissing = folders.Count(f => f.Status == ItemStatus.Missing) + all.Count(f => f.Status == ItemStatus.Missing);
        if (!open) return root;

        var folderNotes = notes.Summaries(project.Id, TargetType.Folder);
        var fileNotes = notes.Summaries(project.Id, TargetType.File);
        var made = new List<MapBranch>();
        // The branch that holds whatever is stored under a path.
        var holders = new Dictionary<string, MapBranch>(PathUtil.Comparer) { [project.RootPath] = root };

        var records = new Dictionary<long, MapBranch>();
        foreach (var f in folders)
        {
            folderNotes.TryGetValue(f.Id, out var n);
            made.Add(records[f.Id] = new MapBranch(project.Id, new BrowseEntry(true, f.Id, f.Name, f.CurrentPath, null, null,
                f.WindowsCreatedUtc, FileKinds.Folder, n.Count, n.Latest ?? "", f.Status == ItemStatus.Missing, false), false));
        }
        // Where a missing and a present folder share a path, the contents belong to the present one.
        foreach (var same in folders.GroupBy(f => f.CurrentPath, PathUtil.Comparer))
            holders.TryAdd(same.Key, records[same.OrderBy(f => f.Status).ThenByDescending(f => f.Id).First().Id]);

        foreach (var f in all)
        {
            fileNotes.TryGetValue(f.Id, out var n);
            made.Add(new MapBranch(project.Id, new BrowseEntry(false, f.Id, f.FileName, f.CurrentPath, f.SizeBytes, f.WindowsModifiedUtc,
                f.WindowsCreatedUtc, FileKinds.Of(f.FileName), n.Count, n.Latest ?? "", f.Status == ItemStatus.Missing, false), false));
        }

        // Items that are on disk but not linked yet, because the app is waiting for an answer.
        var onDisk = made.Where(b => !b.Entry.Missing).Select(b => b.Entry.FullPath).ToHashSet(PathUtil.Comparer);
        foreach (var g in matches.Pending(project.Id).GroupBy(p => p.CandidatePath, PathUtil.Comparer))
        {
            if (onDisk.Contains(g.Key)) continue;
            var folder = g.First().IsFolder;
            var name = Path.GetFileName(g.Key);
            var waiting = new MapBranch(project.Id, new BrowseEntry(folder, null, name, g.Key, null, null, null,
                folder ? FileKinds.Folder : FileKinds.Of(name), 0, "", false, true), false);
            made.Add(waiting);
            if (folder && (!holders.TryGetValue(g.Key, out var held) || held.Entry.Missing)) holders[g.Key] = waiting;
        }

        foreach (var branch in made)
        {
            // Normally the folder directly above; if that has no record, the nearest one above that has.
            var above = PathUtil.Parent(branch.Entry.FullPath);
            MapBranch? holder = null;
            while (above.Length > 0 && !holders.TryGetValue(above, out holder)) above = PathUtil.Parent(above);
            (holder ?? root).Children.Add(branch);
        }
        if (!showMissing) Prune(root);
        Order(root);
        Count(root);
        if (folds is not null) Fold(root, folds);
        return root;
    }

    /// <summary>Closes the folders the user closed, and the big ones that have not been seen before.</summary>
    private static void Fold(MapBranch branch, FoldState folds)
    {
        foreach (var child in branch.Children)
        {
            if (!child.Entry.IsFolder || child.Entry.Id is not { } id) continue;
            if (folds.Known.Add(id) && child.Children.Count > FoldState.AutoClose) folds.Closed.Add(id);
            if (folds.Closed.Contains(id))
            {
                child.Children.Clear(); // its count was taken before
                child.Open = false;
            }
            else Fold(child, folds);
        }
    }

    /// <summary>
    /// Gives every folder the number of items on disk inside it, at any depth, so that the map can show it
    /// whether the folder is open or closed. Returns the number for the branch itself.
    /// </summary>
    private static int Count(MapBranch branch)
    {
        var inside = 0;
        foreach (var child in branch.Children)
        {
            if (child.Entry.IsFolder) child.Inside = Count(child);
            inside += (child.Entry.Missing || child.Entry.Waiting ? 0 : 1) + (child.Entry.IsFolder ? child.Inside : 0);
        }
        return inside;
    }

    /// <summary>Takes missing items off the map. Their records, notes and history stay.</summary>
    private static void Prune(MapBranch branch)
    {
        branch.Children.RemoveAll(c => c.Entry.Missing);
        foreach (var child in branch.Children) Prune(child);
    }

    private static void Order(MapBranch branch)
    {
        var ordered = Sort(branch.Children);
        branch.Children.Clear();
        branch.Children.AddRange(ordered);
        foreach (var child in ordered) Order(child);
    }

    /// <summary>Folders first, then files, numbers read as numbers; Missing items at the bottom.</summary>
    private static List<MapBranch> Sort(IEnumerable<MapBranch> branches) =>
        branches.OrderBy(b => b.Entry.Missing).ThenByDescending(b => b.Entry.IsFolder)
            .ThenBy(b => b.Entry.Name, NaturalComparer.Instance).ToList();
}
