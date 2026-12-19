namespace ProjectFileTracker.Desktop;

/// <summary>
/// Files and folders dragged in from outside the map, from the Places panel or from File Explorer, are copied
/// into the folder they are dropped on. They are always copied, never moved, so the original stays where it was.
/// The copy is the same as Paste: nothing is written over.
/// </summary>
public sealed partial class MapView
{
    private void AcceptOutsideDrops()
    {
        _scroll.AllowDrop = true;
        _scroll.DragEnter += (_, e) => Ui.Try(() => DragFromOutside(e));
        _scroll.DragOver += (_, e) => Ui.Try(() => DragFromOutside(e));
        _scroll.DragLeave += (_, _) => { _canvas.DropTarget = -1; Hint(HintText, false); };
        _scroll.Drop += (_, e) => Ui.Try(() => DropFromOutside(e));
    }

    private static List<string>? Dropped(DragEventArgs e) =>
        e.Data.GetDataPresent(DataFormats.FileDrop) && e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } paths ? paths.ToList() : null;

    /// <summary>The folder under the mouse, or null and why nothing can be dropped there.</summary>
    private (MapBranch? Target, int Index, string Why) OutsideTarget(DragEventArgs e, List<string> paths)
    {
        if (Busy) return (null, -1, "Wait until the copy that is running has finished.");
        var i = _canvas.NodeAt(e.GetPosition(_canvas));
        if (i < 0) return (null, -1, "Drop onto a folder to copy there.");
        var target = _canvas.Map.Nodes[i].Branch;
        if (!target.Entry.IsFolder || !OnDisk(target)) return (null, -1, "Drop onto a folder to copy there.");
        var folder = target.Entry.FullPath;
        if (paths.Any(p => PathUtil.Same(p, folder) || PathUtil.IsUnder(folder, p))) return (null, -1, "A folder cannot go inside itself.");
        return (target, i, "");
    }

    private void DragFromOutside(DragEventArgs e)
    {
        e.Handled = true;
        if (_carried is not null) return; // a drag on the map itself is handled there
        if (Dropped(e) is not { } paths) { e.Effects = DragDropEffects.None; return; }
        ScrollNearEdge(e.GetPosition(_scroll));
        var (target, i, why) = OutsideTarget(e, paths);
        _canvas.DropTarget = i;
        e.Effects = target is null ? DragDropEffects.None : DragDropEffects.Copy;
        var what = paths.Count == 1 ? Path.GetFileName(Path.TrimEndingDirectorySeparator(paths[0])) : $"{paths.Count} items";
        Hint(target is null ? why : $"Copy {what} to {target.Entry.Name}", true);
    }

    private void DropFromOutside(DragEventArgs e)
    {
        e.Handled = true;
        _canvas.DropTarget = -1;
        Hint(HintText, false);
        if (Dropped(e) is not { } paths) return;
        var (target, _, why) = OutsideTarget(e, paths);
        if (target is null) { Said?.Invoke(why); return; }
        if (target.Entry.Id is { } id && !target.IsProject) _fold.Closed.Remove(id); // show what arrived
        PasteInto(target.ProjectId, target.Entry.FullPath, paths, false);
    }
}
