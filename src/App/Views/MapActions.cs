using System.Collections.Specialized;
using System.Windows.Interop;

namespace ProjectFileTracker.Desktop;

/// <summary>Which toolbar buttons make sense right now.</summary>
public sealed record ToolState(bool New, bool Cut, bool Copy, bool Paste, bool Rename, bool Delete)
{
    public static readonly ToolState None = new(false, false, false, false, false, false);
}

/// <summary>What the toolbar, the keys and the right-click menu do to the selected file or folder.</summary>
public sealed partial class MapView
{
    private const string DropEffect = "Preferred DropEffect"; // how File Explorer tells "cut" from "copy"
    private const int MoveEffect = 2, CopyEffect = 5;

    /// <summary>A copy, move, rename or delete is running.</summary>
    public bool Busy { get; private set; }

    /// <summary>The toolbar should look again at what is possible.</summary>
    public event Action? ToolsChanged;
    /// <summary>A short line about what has just happened.</summary>
    public event Action<string>? Said;

    private static bool OnDisk(MapBranch b) => b.IsProject || b.Entry is { Id: not null, Missing: false, Waiting: false };

    /// <summary>Where new and pasted things go: the selected folder, or the folder of the selected file.</summary>
    private string? Destination() => Selected is { } b && OnDisk(b)
        ? b.Entry.IsFolder ? b.Entry.FullPath : PathUtil.Parent(b.Entry.FullPath)
        : null;

    public ToolState Tools()
    {
        if (Busy || Selected is not { } b || !OnDisk(b)) return ToolState.None;
        if (Picked is { Count: > 1 } many)
        {
            // Several items: cut, copy and delete act on all of them; rename only on one.
            var all = many.All(p => !p.IsProject && OnDisk(p));
            return new ToolState(true, all, all, ClipboardHasFiles(), false, all);
        }
        var item = !b.IsProject;
        return new ToolState(true, item, true, ClipboardHasFiles(), item, item);
    }

    /// <summary>The picked items, leaving out any that are inside a picked folder, since they go with it.</summary>
    private List<MapBranch> Outermost()
    {
        var all = Picked;
        return all.Where(b => !all.Any(o => o != b && o.Entry.IsFolder && PathUtil.IsUnder(b.Entry.FullPath, o.Entry.FullPath))).ToList();
    }

    /// <summary>Copies the full paths of everything picked, one to a line.</summary>
    public void CopyPaths()
    {
        if (Picked is { Count: > 0 } all) Ui.Copy(string.Join(Environment.NewLine, all.Select(b => b.Entry.FullPath)));
    }

    private static bool ClipboardHasFiles()
    {
        // Another program may be holding the clipboard; then let Paste be tried.
        try { return Clipboard.ContainsFileDropList(); }
        catch (System.Runtime.InteropServices.ExternalException) { return true; }
    }

    /// <summary>A new folder, or a new empty file of a kind, in the selected folder.</summary>
    public void NewItem(NewFileKind? kind)
    {
        if (!Tools().New || Selected is not { } branch || Destination() is not { } parent) return;
        if (kind is not { } k)
        {
            NewFolder(branch.ProjectId, parent);
            return;
        }
        var what = k switch { NewFileKind.Word => "Word document", NewFileKind.Excel => "Excel workbook", _ => "text document" };
        var dialog = new FormDialog("New " + what);
        dialog.AddHint("The file is created on disk inside:\n" + parent);
        var name = dialog.AddText("File name", "New " + what);
        name.Loaded += (_, _) => { name.Focus(); name.SelectAll(); };
        TrackedFile? made = null;
        if (!dialog.Run(() => made = _session.Tracker.Actions.NewFile(branch.ProjectId, parent, name.Text, k), "Create")) return;
        _session.Refresh();
        Select(new MapKey(branch.ProjectId, TargetType.File, made!.Id));
    }

    public void CopySelected() => ToClipboard(false);
    public void CutSelected() => ToClipboard(true);

    /// <summary>Uses the Windows clipboard, so pasting works in File Explorer too, and the other way round.</summary>
    private void ToClipboard(bool cut)
    {
        var tools = Tools();
        if (Selected is null || !(cut ? tools.Cut : tools.Copy)) return;
        var items = Outermost();
        var paths = new StringCollection();
        foreach (var b in items)
        {
            var path = b.Entry.FullPath;
            if (!File.Exists(path) && !Directory.Exists(path)) throw new FileNotFoundException("This item is not on disk any more:\n" + path);
            paths.Add(path);
        }
        var data = new DataObject();
        data.SetFileDropList(paths);
        data.SetData(DropEffect, new MemoryStream(BitConverter.GetBytes(cut ? MoveEffect : CopyEffect)));
        Clipboard.SetDataObject(data, true);
        var what = items.Count == 1 ? items[0].Entry.Name : $"{items.Count} items";
        Said?.Invoke(cut ? $"Cut {what}. Select a folder and press Paste." : $"Copied {what}.");
        ToolsChanged?.Invoke();
    }

    public void PasteHere()
    {
        if (Busy || Selected is not { } branch || Destination() is not { } folder) return;
        if (!Clipboard.ContainsFileDropList())
        {
            Ui.Info("Nothing to paste. Cut or copy a file or folder first.");
            return;
        }
        var sources = Clipboard.GetFileDropList().Cast<string>().ToList();
        var move = Clipboard.GetData(DropEffect) is MemoryStream effect && effect.Length >= 4
                   && (new BinaryReader(new MemoryStream(effect.ToArray())).ReadInt32() & MoveEffect) != 0;
        PasteInto(branch.ProjectId, folder, sources, move);
    }

    /// <summary>The folder that pasted or copied things go into now, if any.</summary>
    public string? TargetFolder => Busy ? null : Destination();

    /// <summary>Copies files and folders from anywhere, such as the Places panel, into the selected folder.</summary>
    public void CopyInto(List<string> sources)
    {
        if (Busy || Selected is not { } branch || Destination() is not { } folder || sources.Count == 0) return;
        PasteInto(branch.ProjectId, folder, sources, false);
    }

    /// <summary>Copies or moves into a folder of a project, through the same Paste as the toolbar.</summary>
    private void PasteInto(long project, string folder, List<string> sources, bool move)
    {
        var t = _session.Tracker;
        var disk = Disk();
        PasteResult? result = null;
        _open.Add(project);
        Run(move ? "Moving…" : "Copying…", project, () =>
        {
            result = t.Actions.Paste(project, folder, sources, move, disk);
            if (result.Pasted.Count > 0) t.Scans.Scan(project, false); // so that what arrived is on the map straight away
        }, () =>
        {
            if (result is null) return;
            if (move && result.Pasted.Count > 0 && result.Problems.Count == 0) Clipboard.Clear();
            if (result.Pasted.Count > 0) SelectPath(project, result.Pasted[0]);
            var done = result.Pasted.Count == 1 ? Path.GetFileName(result.Pasted[0]) : $"{result.Pasted.Count} items";
            if (result.Pasted.Count > 0) Said?.Invoke($"{(move ? "Moved" : "Copied")} {done} to {Path.GetFileName(folder)}.");
            if (result.Problems.Count > 0)
                Ui.Info((move ? "Not everything was moved:\n\n" : "Not everything was copied:\n\n") + string.Join("\n", result.Problems.Take(8)));
        });
    }

    public void RenameSelected()
    {
        if (!Tools().Rename || Selected is not { Entry: { Id: { } id } e } branch) return;
        var type = branch.Key.Type;
        var dialog = new FormDialog("Rename");
        var box = dialog.AddText("New name", e.Name);
        // As in File Explorer, the name is selected without its extension.
        var stem = e.IsFolder ? e.Name.Length : Path.GetFileNameWithoutExtension(e.Name).Length;
        box.Loaded += (_, _) => { box.Focus(); box.Select(0, stem == 0 ? e.Name.Length : stem); };
        var name = "";
        if (!dialog.Run(() =>
            {
                name = ItemNames.Check(box.Text);
                var target = Path.Combine(PathUtil.Parent(e.FullPath), name);
                if (!PathUtil.Same(target, e.FullPath) && (File.Exists(target) || Directory.Exists(target)))
                    throw new ArgumentException("Something with that name is already there.");
            }, "Rename"))
            return;
        if (name == e.Name) return;
        if (!e.IsFolder && !Path.GetExtension(name).Equals(Path.GetExtension(e.Name), StringComparison.OrdinalIgnoreCase)
            && !Ui.Ask("You are changing the file name extension, so the file may stop opening.\n\nRename it anyway?"))
            return;
        var t = _session.Tracker;
        var disk = Disk();
        Run("Renaming…", branch.ProjectId, () => t.Actions.Rename(type, id, name, disk), () => { });
    }

    public void DeleteSelected()
    {
        if (!Tools().Delete) return;
        var outermost = Outermost();
        if (outermost.Count > 1)
        {
            DeleteSeveral(outermost);
            return;
        }
        if (outermost.FirstOrDefault() is not { Entry: { Id: { } id } e } branch) return;
        var type = branch.Key.Type;
        var t = _session.Tracker;
        var inside = e.IsFolder ? t.Actions.CountInside(id) : 0;
        var question = $"Move \"{e.Name}\" to the Recycle Bin?"
            + (inside == 0 ? "" : inside == 1 ? "\n\n1 item inside it goes too." : $"\n\n{inside} items inside it go too.")
            + "\n\nIts notes and history stay in the app.";
        if (!Ui.Ask(question)) return;
        var disk = Disk();
        Run("Deleting…", branch.ProjectId, () => t.Actions.Delete(type, id, disk), () => Said?.Invoke(e.Name + " is in the Recycle Bin."));
    }

    /// <summary>Sends several items to the Recycle Bin. One that cannot go does not stop the others.</summary>
    private void DeleteSeveral(List<MapBranch> items)
    {
        var t = _session.Tracker;
        var inside = items.Where(b => b.Entry.IsFolder).Sum(b => t.Actions.CountInside(b.Entry.Id!.Value));
        var question = $"Move these {items.Count} items to the Recycle Bin?"
            + (inside == 0 ? "" : inside == 1 ? "\n\n1 item inside them goes too." : $"\n\n{inside} items inside them go too.")
            + "\n\nTheir notes and history stay in the app.";
        if (!Ui.Ask(question)) return;
        var work = items.Select(b => (b.Key.Type, Id: b.Entry.Id!.Value, b.Entry.Name)).ToList();
        var disk = Disk();
        var problems = new List<string>();
        var done = 0;
        Run("Deleting…", items[0].ProjectId, () =>
        {
            foreach (var (type, id, name) in work)
            {
                try
                {
                    t.Actions.Delete(type, id, disk);
                    done++;
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException
                                              or System.ComponentModel.Win32Exception or System.Runtime.InteropServices.COMException)
                {
                    problems.Add($"{name}: {e.Message}");
                }
            }
        }, () =>
        {
            Said?.Invoke(done == 1 ? "1 item is in the Recycle Bin." : $"{done} items are in the Recycle Bin.");
            if (problems.Count > 0) Ui.Info("Not everything was deleted:\n\n" + string.Join("\n", problems.Take(8)));
        });
    }

    private ShellDisk Disk() => new(Window.GetWindow(this) is { } window ? new WindowInteropHelper(window).Handle : IntPtr.Zero)
    {
        Progress = line => Dispatcher.BeginInvoke(() => { if (Busy) Said?.Invoke(line); })
    };

    private void SelectPath(long projectId, string path)
    {
        // Found among the records rather than on the map, because it may be inside a closed folder.
        var t = _session.Tracker;
        if (t.Files.Folders(projectId).FirstOrDefault(f => f.Status == ItemStatus.Present && PathUtil.Same(f.CurrentPath, path)) is { } folder)
            Select(new MapKey(projectId, TargetType.Folder, folder.Id));
        else if (t.Files.Files(projectId).FirstOrDefault(f => f.Status == ItemStatus.Present && PathUtil.Same(f.CurrentPath, path)) is { } file)
            Select(new MapKey(projectId, TargetType.File, file.Id));
    }

    /// <summary>Does the disk work away from the window, then shows the result.</summary>
    private async void Run(string doing, long projectId, Action work, Action after)
    {
        PreviewPane.ReleaseAll(); // a file being previewed may be held open by its preview program
        Busy = true;
        Said?.Invoke(doing);
        ToolsChanged?.Invoke();
        Exception? failed = null;
        var cancelled = false;
        try { await ShellDisk.InBackground(work); }
        catch (OperationCanceledException) { cancelled = true; }
        catch (Exception e) { failed = e; }
        Busy = false;
        Ui.Try(() =>
        {
            _session.Refresh();
            _session.CheckNow(projectId);
            if (cancelled) Said?.Invoke("Cancelled.");
            else if (failed is null) after();
            ToolsChanged?.Invoke();
        });
        if (failed is not null) Ui.Error(failed);
    }
}
