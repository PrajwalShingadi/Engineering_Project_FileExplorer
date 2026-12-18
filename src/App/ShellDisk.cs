using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace ProjectFileTracker.Desktop;

/// <summary>
/// Copies, moves and deletes the way File Explorer does, through Windows itself: its progress window,
/// its "file in use" questions and its Recycle Bin.
/// </summary>
public sealed class ShellDisk(IntPtr owner) : IDiskActions
{
    private const uint AllowUndo = 0x40, NoConfirmation = 0x10, NoConfirmMakeFolder = 0x200, WarnIfForGood = 0x4000, RecycleOnDelete = 0x00080000;
    private const uint Transfer = AllowUndo | NoConfirmMakeFolder;
    private const int Cancelled = unchecked((int)0x800704C7);

    /// <summary>A short line about how far a copy has got. Called on a background thread.</summary>
    public Action<string>? Progress { get; init; }

    public void Copy(string source, string target)
    {
        // Many small files on drives of this computer: copied several at a time, which is much faster.
        if (Local(source) && Local(target) && FastCopy.Suits(source) is { } plan)
        {
            var shown = Environment.TickCount64;
            var result = FastCopy.Copy(plan, target, (done, all) =>
            {
                var now = Environment.TickCount64;
                if (now - Interlocked.Read(ref shown) < 250 && done < all) return;
                Interlocked.Exchange(ref shown, now);
                Progress?.Invoke($"Copying… {done:N0} of {all:N0} files");
            });
            // What could not be copied (a file in use, say) goes to Windows' copy, which asks the user what to do.
            foreach (var (from, to) in result.Retry) WindowsCopy(from, to);
            if (result.Problems.Count > 0) throw new IOException(string.Join("\n", result.Problems.Take(5)));
            return;
        }
        WindowsCopy(source, target);
    }

    private void WindowsCopy(string source, string target) =>
        Run(Transfer, op => op.CopyItem(Item(source), Item(PathUtil.Parent(target)), Path.GetFileName(target), IntPtr.Zero));

    private static bool Local(string path)
    {
        if (path.StartsWith(@"\\", StringComparison.Ordinal)) return false;
        try { return new DriveInfo(Path.GetPathRoot(path)!).DriveType == DriveType.Fixed; }
        catch (Exception e) when (e is ArgumentException or IOException) { return false; }
    }

    public void Move(string source, string target) => Run(Transfer, op =>
    {
        if (PathUtil.Same(PathUtil.Parent(source), PathUtil.Parent(target))) op.RenameItem(Item(source), Path.GetFileName(target), IntPtr.Zero);
        else op.MoveItem(Item(source), Item(PathUtil.Parent(target)), Path.GetFileName(target), IntPtr.Zero);
    });

    /// <summary>Only drives built into the computer are sure to have a Recycle Bin.</summary>
    public bool HasRecycleBin(string path) =>
        !path.StartsWith(@"\\", StringComparison.Ordinal) && new DriveInfo(Path.GetPathRoot(path)!).DriveType == DriveType.Fixed;

    // If something cannot go to the Bin (too large, say), Windows asks before destroying it.
    public void Recycle(string path) =>
        Run(AllowUndo | NoConfirmation | WarnIfForGood | RecycleOnDelete, op => op.DeleteItem(Item(path), IntPtr.Zero));

    private void Run(uint flags, Action<IFileOperation> add)
    {
        var operation = (IFileOperation)new FileOperation();
        try
        {
            operation.SetOperationFlags(flags);
            if (owner != IntPtr.Zero) operation.SetOwnerWindow(owner);
            add(operation);
            var result = operation.PerformOperations();
            operation.GetAnyOperationsAborted(out var aborted);
            if (aborted || result == Cancelled) throw new OperationCanceledException();
            if (result < 0) throw new IOException("Windows could not finish: " + Marshal.GetExceptionForHR(result)?.Message);
        }
        finally { Marshal.ReleaseComObject(operation); }
    }

    private static IShellItem Item(string path)
    {
        SHCreateItemFromParsingName(path, IntPtr.Zero, typeof(IShellItem).GUID, out var item);
        return item;
    }

    /// <summary>Runs work on a thread of its own that Windows file operations accept, so the window keeps answering.</summary>
    public static Task InBackground(Action work)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try { work(); done.SetResult(); }
            catch (Exception e) { done.SetException(e); }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return done.Task;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    private static extern void SHCreateItemFromParsingName(string path, IntPtr context, in Guid id,
        [MarshalAs(UnmanagedType.Interface)] out IShellItem item);

    [ComImport, Guid("3ad05575-8857-4850-9277-11b85bdb8e09")]
    private class FileOperation { }

    [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem { }

    // The order of these must match Windows exactly.
    [ComImport, Guid("947aab5f-0a5c-4c13-b4d6-4bf7836fc9f8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFileOperation
    {
        void Advise(IntPtr sink, out uint cookie);
        void Unadvise(uint cookie);
        void SetOperationFlags(uint flags);
        void SetProgressMessage([MarshalAs(UnmanagedType.LPWStr)] string message);
        void SetProgressDialog(IntPtr dialog);
        void SetProperties(IntPtr properties);
        void SetOwnerWindow(IntPtr window);
        void ApplyPropertiesToItem(IShellItem item);
        void ApplyPropertiesToItems(IntPtr items);
        void RenameItem(IShellItem item, [MarshalAs(UnmanagedType.LPWStr)] string name, IntPtr sink);
        void RenameItems(IntPtr items, [MarshalAs(UnmanagedType.LPWStr)] string name);
        void MoveItem(IShellItem item, IShellItem folder, [MarshalAs(UnmanagedType.LPWStr)] string name, IntPtr sink);
        void MoveItems(IntPtr items, IShellItem folder);
        void CopyItem(IShellItem item, IShellItem folder, [MarshalAs(UnmanagedType.LPWStr)] string name, IntPtr sink);
        void CopyItems(IntPtr items, IShellItem folder);
        void DeleteItem(IShellItem item, IntPtr sink);
        void DeleteItems(IntPtr items);
        void NewItem(IShellItem folder, uint attributes, [MarshalAs(UnmanagedType.LPWStr)] string name,
            [MarshalAs(UnmanagedType.LPWStr)] string template, IntPtr sink);
        [PreserveSig] int PerformOperations();
        void GetAnyOperationsAborted([MarshalAs(UnmanagedType.Bool)] out bool aborted);
    }
}
