using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace ProjectFileTracker.Desktop;

/// <summary>
/// The right-click menu of File Explorer ("Show more options" in Windows 11) for files and folders of one folder:
/// Open with, Send to, Properties, and what other programs add, such as 7-Zip or a PDF tool.
/// What the Windows menu does is done by Windows and those programs, as in File Explorer. Cut, Paste, Rename and
/// Delete are left out, because the app does those itself, keeping notes with their items and asking before a delete.
/// Share is left out too, as the app does not share.
/// </summary>
public static class ShellMenu
{
    /// <summary>Verbs that the app's own menu does, or that it does not offer.</summary>
    private static readonly HashSet<string> LeftOut = new(StringComparer.OrdinalIgnoreCase)
    {
        "cut", "paste", "pastelink", "rename", "delete", "Windows.Share", "Windows.ModernShare", "share"
    };

    private const int First = 1, Last = 0x7FFF;

    /// <summary>The items of the menu, as text and verb, without showing it. Used by the screen checks.</summary>
    public static List<(string Text, string Verb)> Items(IntPtr owner, IReadOnlyList<string> paths)
    {
        var found = new List<(string, string)>();
        Build(owner, paths, (menu, context) =>
        {
            var count = GetMenuItemCount(menu);
            for (var i = 0; i < count; i++)
            {
                var text = new System.Text.StringBuilder(256);
                GetMenuString(menu, (uint)i, text, text.Capacity, 0x400);
                var id = GetMenuItemID(menu, i);
                // Only real commands are asked for their verb: lines have no number, and submenus have none of their own.
                found.Add((text.ToString().Replace("&", ""), id == -1 ? "(submenu)" : id >= First ? Verb(context, id) ?? "" : ""));
            }
            return 0;
        });
        return found;
    }

    /// <summary>Shows the Windows menu at a point on the screen (in pixels) and does what is chosen.</summary>
    public static void Show(Window owner, IReadOnlyList<string> paths, Point screen)
    {
        var handle = new WindowInteropHelper(owner).Handle;
        var source = HwndSource.FromHwnd(handle);
        IContextMenu2? second = null;
        IContextMenu3? third = null;
        // Submenus such as Send to and Open with are filled in only while they open, through these messages.
        IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            const int initMenuPopup = 0x117, drawItem = 0x2B, measureItem = 0x2C, menuChar = 0x120;
            if (msg is not (initMenuPopup or drawItem or measureItem or menuChar)) return IntPtr.Zero;
            try
            {
                if (third is not null && third.HandleMenuMsg2((uint)msg, wParam, lParam, out var result) == 0) { handled = true; return result; }
                if (second is not null && second.HandleMenuMsg((uint)msg, wParam, lParam) == 0) { handled = true; return IntPtr.Zero; }
            }
            catch (COMException) { }
            return IntPtr.Zero;
        }
        source?.AddHook(Hook);
        try
        {
            Build(handle, paths, (menu, context) =>
            {
                second = context as IContextMenu2;
                third = context as IContextMenu3;
                const uint returnCommand = 0x100, rightButton = 0x2;
                // Without this the menu can close at once, before it is seen, when the app is not the foreground window.
                SetForegroundWindow(handle);
                Opened?.Invoke(menu);
                var chosen = TrackPopupMenuEx(menu, returnCommand | rightButton, (int)screen.X, (int)screen.Y, handle, IntPtr.Zero);
                PostMessage(handle, 0, IntPtr.Zero, IntPtr.Zero); // as Windows asks, so the next menu opens properly
                if (chosen < First) return 0;
                var info = new InvokeInfo
                {
                    Size = Marshal.SizeOf<InvokeInfo>(),
                    Mask = 0x4000 | 0x20000000, // Unicode, point of invoking
                    Window = handle,
                    Verb = (IntPtr)(chosen - First),
                    VerbW = (IntPtr)(chosen - First),
                    Show = 1,
                    X = (int)screen.X,
                    Y = (int)screen.Y,
                };
                context.InvokeCommand(ref info);
                return 0;
            });
        }
        finally
        {
            source?.RemoveHook(Hook);
        }
    }

    /// <summary>Makes the menu for items that share one folder, leaves out what the app does itself, and hands it on.</summary>
    private static void Build(IntPtr owner, IReadOnlyList<string> paths, Func<IntPtr, IContextMenu, int> use)
    {
        if (paths.Count == 0) return;
        var parent = PathUtil.Parent(paths[0]);
        if (paths.Any(p => !PathUtil.Same(PathUtil.Parent(p), parent)))
            throw new ArgumentException("The Windows menu works on items of one folder. Select items that are side by side.");
        var full = new List<IntPtr>();
        IShellFolder? folder = null;
        IContextMenu? context = null;
        var menu = IntPtr.Zero;
        try
        {
            foreach (var path in paths)
            {
                var hr = SHParseDisplayName(path, IntPtr.Zero, out var pidl, 0, out _);
                if (hr < 0) throw new IOException("Windows could not find this item:\n" + path);
                full.Add(pidl);
            }
            var shellFolder = typeof(IShellFolder).GUID;
            Marshal.ThrowExceptionForHR(SHBindToParent(full[0], shellFolder, out var folderObject, out _));
            folder = (IShellFolder)folderObject;
            var children = full.Select(ILFindLastID).ToArray();
            var contextMenu = typeof(IContextMenu).GUID;
            Marshal.ThrowExceptionForHR(folder.GetUIObjectOf(owner, (uint)children.Length, children, contextMenu, IntPtr.Zero, out var contextObject));
            context = (IContextMenu)contextObject;
            menu = CreatePopupMenu();
            Marshal.ThrowExceptionForHR(context.QueryContextMenu(menu, 0, First, Last, 0));
            LeaveOut(menu, context);
            use(menu, context);
        }
        finally
        {
            if (menu != IntPtr.Zero) DestroyMenu(menu);
            if (context is not null) Marshal.ReleaseComObject(context);
            if (folder is not null) Marshal.ReleaseComObject(folder);
            foreach (var pidl in full) Marshal.FreeCoTaskMem(pidl);
        }
    }

    private static void LeaveOut(IntPtr menu, IContextMenu context)
    {
        for (var i = GetMenuItemCount(menu) - 1; i >= 0; i--)
        {
            var id = GetMenuItemID(menu, i);
            if (id >= First && Verb(context, id) is { } verb && LeftOut.Contains(verb)) DeleteMenu(menu, (uint)i, 0x400);
        }
        // No line at the top or bottom, and never two lines together.
        const uint separator = 0x800;
        bool Line(int i) => (GetMenuState(menu, (uint)i, 0x400) & separator) != 0;
        for (var i = GetMenuItemCount(menu) - 1; i >= 0; i--)
            if (Line(i) && (i == 0 || i == GetMenuItemCount(menu) - 1 || Line(i - 1))) DeleteMenu(menu, (uint)i, 0x400);
    }

    private static string? Verb(IContextMenu context, int id)
    {
        var text = new System.Text.StringBuilder(256);
        const uint verbW = 4;
        try { return context.GetCommandString((UIntPtr)(id - First), verbW, IntPtr.Zero, text, (uint)text.Capacity) == 0 ? text.ToString() : null; }
        catch (Exception e) when (e is COMException or ArgumentException) { return null; }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct InvokeInfo
    {
        public int Size; public int Mask; public IntPtr Window; public IntPtr Verb;
        [MarshalAs(UnmanagedType.LPStr)] public string? Parameters;
        [MarshalAs(UnmanagedType.LPStr)] public string? Directory;
        public int Show; public int HotKey; public IntPtr Icon;
        [MarshalAs(UnmanagedType.LPStr)] public string? Title;
        public IntPtr VerbW;
        [MarshalAs(UnmanagedType.LPWStr)] public string? ParametersW;
        [MarshalAs(UnmanagedType.LPWStr)] public string? DirectoryW;
        [MarshalAs(UnmanagedType.LPWStr)] public string? TitleW;
        public int X, Y;
    }

    // The order of these must match Windows exactly.
    [ComImport, Guid("000214E6-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellFolder
    {
        [PreserveSig] int ParseDisplayName(IntPtr hwnd, IntPtr bindContext, [MarshalAs(UnmanagedType.LPWStr)] string name, out uint eaten, out IntPtr pidl, ref uint attributes);
        [PreserveSig] int EnumObjects(IntPtr hwnd, int flags, out IntPtr list);
        [PreserveSig] int BindToObject(IntPtr pidl, IntPtr bindContext, in Guid id, out IntPtr result);
        [PreserveSig] int BindToStorage(IntPtr pidl, IntPtr bindContext, in Guid id, out IntPtr result);
        [PreserveSig] int CompareIDs(IntPtr lParam, IntPtr pidl1, IntPtr pidl2);
        [PreserveSig] int CreateViewObject(IntPtr owner, in Guid id, out IntPtr result);
        [PreserveSig] int GetAttributesOf(uint count, [MarshalAs(UnmanagedType.LPArray)] IntPtr[] pidls, ref uint attributes);
        [PreserveSig] int GetUIObjectOf(IntPtr owner, uint count, [MarshalAs(UnmanagedType.LPArray)] IntPtr[] pidls, in Guid id, IntPtr reserved,
            [MarshalAs(UnmanagedType.Interface)] out object result);
        [PreserveSig] int GetDisplayNameOf(IntPtr pidl, uint flags, IntPtr name);
        [PreserveSig] int SetNameOf(IntPtr hwnd, IntPtr pidl, [MarshalAs(UnmanagedType.LPWStr)] string name, uint flags, out IntPtr result);
    }

    [ComImport, Guid("000214e4-0000-0000-c000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IContextMenu
    {
        [PreserveSig] int QueryContextMenu(IntPtr menu, uint index, uint first, uint last, uint flags);
        [PreserveSig] int InvokeCommand(ref InvokeInfo info);
        [PreserveSig] int GetCommandString(UIntPtr command, uint type, IntPtr reserved,
            [MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder name, uint size);
    }

    [ComImport, Guid("000214f4-0000-0000-c000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IContextMenu2
    {
        [PreserveSig] int QueryContextMenu(IntPtr menu, uint index, uint first, uint last, uint flags);
        [PreserveSig] int InvokeCommand(ref InvokeInfo info);
        [PreserveSig] int GetCommandString(UIntPtr command, uint type, IntPtr reserved,
            [MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder name, uint size);
        [PreserveSig] int HandleMenuMsg(uint msg, IntPtr wParam, IntPtr lParam);
    }

    [ComImport, Guid("bcfce0a0-ec17-11d0-8d10-00a0c90f2719"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IContextMenu3
    {
        [PreserveSig] int QueryContextMenu(IntPtr menu, uint index, uint first, uint last, uint flags);
        [PreserveSig] int InvokeCommand(ref InvokeInfo info);
        [PreserveSig] int GetCommandString(UIntPtr command, uint type, IntPtr reserved,
            [MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder name, uint size);
        [PreserveSig] int HandleMenuMsg(uint msg, IntPtr wParam, IntPtr lParam);
        [PreserveSig] int HandleMenuMsg2(uint msg, IntPtr wParam, IntPtr lParam, out IntPtr result);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHParseDisplayName(string name, IntPtr bindContext, out IntPtr pidl, uint want, out uint got);

    [DllImport("shell32.dll")]
    private static extern int SHBindToParent(IntPtr pidl, in Guid id, [MarshalAs(UnmanagedType.Interface)] out object folder, out IntPtr last);

    [DllImport("shell32.dll")] private static extern IntPtr ILFindLastID(IntPtr pidl);
    [DllImport("user32.dll")] private static extern IntPtr CreatePopupMenu();
    [DllImport("user32.dll")] private static extern bool DestroyMenu(IntPtr menu);
    [DllImport("user32.dll")] private static extern int GetMenuItemCount(IntPtr menu);
    [DllImport("user32.dll")] private static extern int GetMenuItemID(IntPtr menu, int position);
    [DllImport("user32.dll")] private static extern uint GetMenuState(IntPtr menu, uint id, uint flags);
    [DllImport("user32.dll")] private static extern bool DeleteMenu(IntPtr menu, uint position, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetMenuString(IntPtr menu, uint item, System.Text.StringBuilder text, int max, uint flags);
    /// <summary>The Windows menu is open now. Used by the screen checks.</summary>
    public static event Action<IntPtr>? Opened;

    /// <summary>Shows the Windows Properties window of a file or folder.</summary>
    public static void Properties(string path)
    {
        if (!SHObjectProperties(IntPtr.Zero, 2, path, null)) throw new IOException("Windows could not show the properties of:\n" + path);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern bool SHObjectProperties(IntPtr hwnd, uint type, string name, string? page);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] public static extern bool EndMenu();
    [DllImport("user32.dll")]
    private static extern int TrackPopupMenuEx(IntPtr menu, uint flags, int x, int y, IntPtr hwnd, IntPtr parameters);
}
