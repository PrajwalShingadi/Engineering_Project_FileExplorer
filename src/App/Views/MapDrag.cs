using System.Windows.Input;

namespace ProjectFileTracker.Desktop;

/// <summary>
/// Dragging files and folders on the map onto a folder, as in File Explorer: dropped, they move there;
/// with Ctrl held, they are copied. The move and copy are the same as Cut, Copy and Paste: done by Windows,
/// nothing is written over, and notes and history stay with the items. Moving into another project is refused.
/// </summary>
public sealed partial class MapView
{
    private (MapKey Key, Point At, bool Several)? _press; // a press on an item that becomes a drag once the mouse moves
    private List<MapBranch>? _carried;                     // what is being dragged
    private MapBranch? _into;                              // the folder it would go into if dropped now

    private void PressItem(MapKey key, Point at, bool several)
    {
        if (Busy) return;
        _press = (key, at, several);
        _canvas.CaptureMouse();
    }

    /// <summary>Returns true when the mouse move belongs to a press or a drag of items.</summary>
    private bool DragMoved(MouseEventArgs e)
    {
        if (_press is not { } press) return false;
        if (e.LeftButton != MouseButtonState.Pressed) { StopCarry(); return true; }
        var at = e.GetPosition(_canvas);
        if (_carried is null)
        {
            if (Math.Abs(at.X - press.At.X) < SystemParameters.MinimumHorizontalDragDistance
                && Math.Abs(at.Y - press.At.Y) < SystemParameters.MinimumVerticalDragDistance) return true;
            if (!BeginCarry(press.Key)) { StopCarry(); return true; }
        }
        ScrollNearEdge(e.GetPosition(_scroll));
        CarryOver(_canvas.NodeAt(at), Keyboard.Modifiers.HasFlag(ModifierKeys.Control));
        return true;
    }

    /// <summary>Returns true when letting go of the button ended a press or a drag of items.</summary>
    private bool DragEnded()
    {
        if (_press is not { } press) return false;
        var carried = _carried is not null;
        if (carried) FinishCarry(Keyboard.Modifiers.HasFlag(ModifierKeys.Control));
        else if (press.Several && _canvas.Map.IndexOf(press.Key) is var i and >= 0) Choose(i); // a click, not a drag
        StopCarry();
        return true;
    }

    /// <summary>Ctrl switches between move and copy while dragging; Esc stops the drag.</summary>
    private bool CarryKey(Key key)
    {
        if (_carried is null) return false;
        if (key == Key.Escape)
        {
            StopCarry();
            Said?.Invoke("Drag cancelled.");
            return true;
        }
        if (key is Key.LeftCtrl or Key.RightCtrl)
        {
            CarryOver(_canvas.NodeAt(Mouse.GetPosition(_canvas)), Keyboard.Modifiers.HasFlag(ModifierKeys.Control));
            return true;
        }
        return false;
    }

    /// <summary>Starts dragging the picked items, or the pressed one. Projects themselves cannot be dragged.</summary>
    private bool BeginCarry(MapKey pressed)
    {
        if (Busy) return false;
        if (!_picked.Contains(pressed)) Only(pressed);
        var items = Outermost();
        if (items.Count == 0 || items.Any(b => b.IsProject || !OnDisk(b))) return false;
        _carried = items;
        Hint("Drop onto a folder to move it there. Hold Ctrl to copy. Esc cancels.", true);
        return true;
    }

    /// <summary>Shows where a drop would go. Returns the line shown at the bottom of the window.</summary>
    private string CarryOver(int i, bool copy)
    {
        if (_carried is not { } items) return "";
        var (target, why) = DropInto(i, items, copy);
        _into = target;
        _canvas.DropTarget = target is null ? -1 : i;
        _canvas.Cursor = target is null ? Cursors.No : Cursors.Hand;
        var what = items.Count == 1 ? items[0].Entry.Name : $"{items.Count} items";
        var line = target is not null ? $"{(copy ? "Copy" : "Move")} {what} to {target.Entry.Name}" : why;
        Hint(line + (target is null ? "" : "   ·   Ctrl copies, Esc cancels"), true);
        return line;
    }

    /// <summary>The folder a drop on node <paramref name="i"/> goes into, or null and the reason it cannot.</summary>
    private (MapBranch? Target, string Why) DropInto(int i, List<MapBranch> items, bool copy)
    {
        if (i < 0) return (null, "Drop onto a folder.");
        var target = _canvas.Map.Nodes[i].Branch;
        if (!target.Entry.IsFolder || !OnDisk(target)) return (null, "Drop onto a folder.");
        var folder = target.Entry.FullPath;
        foreach (var b in items)
        {
            if (b.Entry.IsFolder && (PathUtil.Same(b.Entry.FullPath, folder) || PathUtil.IsUnder(folder, b.Entry.FullPath)))
                return (null, "A folder cannot go inside itself.");
        }
        if (copy) return (target, "");
        if (items.Any(b => b.ProjectId != target.ProjectId))
            return (null, "Moving to another project is not allowed: notes belong to one project. Hold Ctrl to copy.");
        if (items.All(b => PathUtil.Same(PathUtil.Parent(b.Entry.FullPath), folder))) return (null, "Already in this folder.");
        return (target, "");
    }

    /// <summary>Moves or copies what was dragged into the folder under the mouse.</summary>
    private void FinishCarry(bool copy)
    {
        if (_carried is not { } items || _into is not { } target) return;
        var sources = items.Select(b => b.Entry.FullPath).ToList();
        var project = target.ProjectId;
        var folder = target.Entry.FullPath;
        var t = _session.Tracker;
        var disk = Disk();
        PasteResult? result = null;
        _open.Add(project);
        if (target.Entry.Id is { } id && !target.IsProject) _fold.Closed.Remove(id); // show what arrived
        StopCarry();
        Run(copy ? "Copying…" : "Moving…", project, () =>
        {
            result = t.Actions.Paste(project, folder, sources, !copy, disk);
            // A move is recorded as it is done; a copy is new and needs a look at the disk to be on the map straight away.
            if (copy && result.Pasted.Count > 0) t.Scans.Scan(project, false);
        }, () =>
        {
            if (result is null) return;
            if (result.Pasted.Count > 0) SelectPath(project, result.Pasted[0]);
            var done = result.Pasted.Count == 1 ? Path.GetFileName(result.Pasted[0]) : $"{result.Pasted.Count} items";
            if (result.Pasted.Count > 0) Said?.Invoke($"{(copy ? "Copied" : "Moved")} {done} to {target.Entry.Name}.");
            if (result.Problems.Count > 0)
                Ui.Info((copy ? "Not everything was copied:\n\n" : "Not everything was moved:\n\n") + string.Join("\n", result.Problems.Take(8)));
        });
    }

    private void StopCarry()
    {
        var was = _press is not null;
        _press = null;
        _carried = null;
        _into = null;
        _canvas.DropTarget = -1;
        if (!was) return;
        Hint(HintText, false);
        _canvas.Cursor = null;
        if (_canvas.IsMouseCaptured) _canvas.ReleaseMouseCapture();
    }

    /// <summary>The line under the map: while dragging it says, in the accent colour, where a drop would go.</summary>
    private void Hint(string text, bool dragging)
    {
        _hint.Text = text;
        _hint.Foreground = Ui.Colour(dragging ? "AccentDark" : "Faint");
        _hint.FontWeight = dragging ? FontWeights.SemiBold : FontWeights.Normal;
    }

    /// <summary>Scrolls the map while an item is dragged near its edge, so that any folder can be reached.</summary>
    private void ScrollNearEdge(Point p)
    {
        const double edge = 36, step = 14;
        if (p.X < edge) _scroll.ScrollToHorizontalOffset(_scroll.HorizontalOffset - step);
        else if (p.X > _scroll.ViewportWidth - edge) _scroll.ScrollToHorizontalOffset(_scroll.HorizontalOffset + step);
        if (p.Y < edge) _scroll.ScrollToVerticalOffset(_scroll.VerticalOffset - step);
        else if (p.Y > _scroll.ViewportHeight - edge) _scroll.ScrollToVerticalOffset(_scroll.VerticalOffset + step);
    }
}
