using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Windows.Interop;

namespace ProjectFileTracker.Desktop;

/// <summary>
/// Shows a file the way File Explorer's preview pane does, through the preview programs installed in Windows
/// (Word, Excel, PDF, pictures, text and others). They run in a Windows helper program of their own, so a preview
/// that fails cannot take the app down. They only read the file. Web pages and shortcuts are not previewed,
/// because their previews may go to the internet, and the app makes no network calls.
/// </summary>
public sealed class PreviewPane : Grid
{
    private const string PreviewKey = "{8895b1c6-b41f-4c1c-a562-0d564250836f}";
    private static readonly HashSet<string> NotPreviewed = new(StringComparer.OrdinalIgnoreCase)
        { ".htm", ".html", ".mht", ".mhtml", ".xml", ".svg", ".url", ".lnk", ".website" };
    private static readonly List<WeakReference<PreviewPane>> All = new();

    private readonly TextBlock _message = Ui.Muted("", 12.5);
    private readonly StackPanel _empty = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 240 };
    private readonly Host _host = new() { Margin = new Thickness(6) };
    private IPreviewHandler? _handler;
    private string? _path;

    /// <summary>Whether a preview is showing now. Used by the screen checks.</summary>
    public bool Showing => _handler is not null;

    public PreviewPane()
    {
        // A sunk squircle panel holds the preview; with nothing to show it says why, under a document symbol.
        _message.TextWrapping = TextWrapping.Wrap;
        _message.TextAlignment = TextAlignment.Center;
        _message.Margin = new Thickness(0, 10, 0, 0);
        _empty.Children.Add(new TextBlock
        {
            Text = "\uE8A5", FontFamily = Ui.Font("IconFont"), FontSize = 22, Foreground = Ui.Colour("Faint"), HorizontalAlignment = HorizontalAlignment.Center
        });
        _empty.Children.Add(_message);
        Children.Add(new SquircleBorder
        {
            Background = Ui.Colour("Sunk"), BorderBrush = Ui.Colour("LineSoft"), BorderThickness = 1, CornerRadius = new CornerRadius(14)
        });
        Children.Add(_host);
        Children.Add(_empty);
        _host.Resized += () => { if (_handler is not null) Ui.Try(() => _handler.SetRect(_host.Area)); };
        Unloaded += (_, _) => Clear("");
        lock (All) All.Add(new WeakReference<PreviewPane>(this));
    }

    /// <summary>Lets go of every file being previewed, so that it can be renamed, moved or deleted.</summary>
    public static void ReleaseAll()
    {
        lock (All)
            foreach (var weak in All)
                if (weak.TryGetTarget(out var pane)) pane.Clear("The preview is shown again when you select the file.");
    }

    /// <summary>Previews a file, or says why there is none. Null clears the preview.</summary>
    public void Show(string? path, string why = "")
    {
        if (path is not null && PathUtil.Same(path, _path ?? "") && _handler is not null) return;
        Clear(why);
        if (path is null) return;
        if (!File.Exists(path)) { Clear("The file is not on disk, so there is nothing to preview."); return; }
        var extension = Path.GetExtension(path);
        if (NotPreviewed.Contains(extension) || Handler(extension) is not { } clsid)
        {
            Clear("No preview for this kind of file. Open it to see it.");
            return;
        }
        _path = path;
        _message.Text = "Loading the preview…";
        _empty.Visibility = Visibility.Visible;
        _host.Visibility = Visibility.Visible;
        // After the panel has its size, so that the preview gets the right room.
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () =>
        {
            if (!PathUtil.Same(_path ?? "", path)) return;
            try { Start(clsid, path); }
            catch (Exception e) when (e is COMException or InvalidCastException or IOException or UnauthorizedAccessException or ArgumentException)
            {
                Clear("This file could not be previewed. Open it to see it.");
            }
        });
    }

    private void Start(Guid clsid, string path)
    {
        if (_host.Handle == IntPtr.Zero) throw new InvalidCastException();
        Marshal.ThrowExceptionForHR(CoCreateInstance(clsid, IntPtr.Zero, 4 /* in a program of its own */, typeof(IPreviewHandler).GUID, out var created));
        var handler = (IPreviewHandler)created;
        try
        {
            const uint read = 0;
            if (created is IInitializeWithFile withFile) withFile.Initialize(path, read);
            else if (created is IInitializeWithItem withItem)
            {
                SHCreateItemFromParsingName(path, IntPtr.Zero, typeof(IShellItem).GUID, out var item);
                withItem.Initialize(item, read);
            }
            else if (created is IInitializeWithStream withStream)
            {
                const uint shareAll = 0x40; // others may keep reading and writing the file meanwhile
                Marshal.ThrowExceptionForHR(SHCreateStreamOnFileEx(path, read | shareAll, 0, false, IntPtr.Zero, out var stream));
                withStream.Initialize(stream, read);
            }
            else throw new InvalidCastException();
            var area = _host.Area;
            handler.SetWindow(_host.Handle, ref area);
            handler.DoPreview();
        }
        catch
        {
            try { handler.Unload(); } catch (COMException) { }
            Marshal.FinalReleaseComObject(handler);
            throw;
        }
        _handler = handler;
        _message.Text = "";
        _empty.Visibility = Visibility.Collapsed;
        _host.Visibility = Visibility.Visible;
    }

    private void Clear(string why)
    {
        _path = null;
        _message.Text = why;
        _empty.Visibility = why.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        _host.Visibility = Visibility.Collapsed;
        if (_handler is not { } handler) return;
        _handler = null;
        try { handler.Unload(); }
        catch (COMException) { }
        Marshal.FinalReleaseComObject(handler);
    }

    /// <summary>The preview program Windows has for a kind of file, if any.</summary>
    private static Guid? Handler(string extension)
    {
        if (extension.Length == 0) return null;
        var text = new System.Text.StringBuilder(64);
        var size = (uint)text.Capacity;
        const int defaultToStar = 0x4, shellExtension = 16;
        if (AssocQueryString(defaultToStar, shellExtension, extension, PreviewKey, text, ref size) != 0) return null;
        return Guid.TryParse(text.ToString(), out var id) ? id : null;
    }

    /// <summary>A window of Windows' own inside the panel, for the preview program to draw in.</summary>
    private sealed class Host : HwndHost
    {
        public event Action? Resized;
        private Rect _pixels;

        public RECT Area => new() { Right = (int)_pixels.Width, Bottom = (int)_pixels.Height };

        protected override HandleRef BuildWindowCore(HandleRef parent)
        {
            const int child = 0x40000000, visible = 0x10000000, clipChildren = 0x02000000;
            var hwnd = CreateWindowEx(0, "static", "", child | visible | clipChildren, 0, 0, 10, 10, parent.Handle, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
            return new HandleRef(this, hwnd);
        }

        protected override void DestroyWindowCore(HandleRef hwnd) => DestroyWindow(hwnd.Handle);

        protected override void OnWindowPositionChanged(Rect box)
        {
            base.OnWindowPositionChanged(box);
            _pixels = box;
            Resized?.Invoke();
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT { public int Left, Top, Right, Bottom; }

    // The order of these must match Windows exactly.
    [ComImport, Guid("8895b1c6-b41f-4c1c-a562-0d564250836f"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPreviewHandler
    {
        void SetWindow(IntPtr hwnd, ref RECT area);
        void SetRect(ref RECT area);
        void DoPreview();
        void Unload();
        void SetFocus();
        void QueryFocus(out IntPtr hwnd);
        [PreserveSig] int TranslateAccelerator(IntPtr message);
    }

    [ComImport, Guid("b7d14566-0509-4cce-a71f-0a554233bd9b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IInitializeWithFile { void Initialize([MarshalAs(UnmanagedType.LPWStr)] string path, uint mode); }

    [ComImport, Guid("7f73be3f-fb79-493c-a6c7-7ee14e245841"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IInitializeWithItem { void Initialize(IShellItem item, uint mode); }

    [ComImport, Guid("b824b49d-22ac-4161-ac8a-9916e8fa3f7f"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IInitializeWithStream { void Initialize(IStream stream, uint mode); }

    [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem { }

    [DllImport("ole32.dll")]
    private static extern int CoCreateInstance(in Guid clsid, IntPtr outer, uint context, in Guid id, [MarshalAs(UnmanagedType.Interface)] out object result);

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
    private static extern int AssocQueryString(int flags, int what, string association, string extra, System.Text.StringBuilder result, ref uint size);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    private static extern void SHCreateItemFromParsingName(string path, IntPtr context, in Guid id, [MarshalAs(UnmanagedType.Interface)] out IShellItem item);

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
    private static extern int SHCreateStreamOnFileEx(string path, uint mode, uint attributes, bool create, IntPtr template, out IStream stream);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateWindowEx(int exStyle, string className, string name, int style, int x, int y, int width, int height,
        IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);

    [DllImport("user32.dll")] private static extern bool DestroyWindow(IntPtr hwnd);
}
