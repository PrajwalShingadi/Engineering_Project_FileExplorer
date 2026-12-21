using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using Microsoft.Win32;

namespace ProjectFileTracker.Desktop;

/// <summary>
/// Light and dark. Every colour in Theme.xaml has a light and a dark value (Canvas.Light, Canvas.Dark), and one brush
/// (Canvas) that the screens use. Switching changes the colour inside each brush, so whatever is on screen follows
/// at once. The app follows the Windows setting for apps (Settings, Personalization, Colors) unless the user chose.
/// </summary>
/// <remarks>
/// WPF freezes every brush put in the application's resources, and a frozen brush cannot change colour. A brush whose
/// colour is bound to something cannot be frozen, so each brush takes its colour from a <see cref="Paint"/> by binding.
/// </remarks>
public static class Themes
{
    private static readonly List<string> Keys = new();
    private static readonly Dictionary<string, Paint> Paints = new();

    private sealed class Paint : INotifyPropertyChanged
    {
        private Color _color;
        public Color Color
        {
            get => _color;
            set { _color = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Color))); }
        }
        public event PropertyChangedEventHandler? PropertyChanged;
    }

    /// <summary>A brush that follows its paint, and that WPF cannot freeze.</summary>
    private static SolidColorBrush Live(string name, Color colour)
    {
        var paint = new Paint { Color = colour };
        Paints[name] = paint;
        var brush = new SolidColorBrush(colour);
        BindingOperations.SetBinding(brush, SolidColorBrush.ColorProperty, new Binding(nameof(Paint.Color)) { Source = paint, Mode = BindingMode.OneWay });
        return brush;
    }
    private static readonly List<WeakReference<Window>> Windows = new();

    public static ThemeChoice Choice { get; private set; } = ThemeChoice.Windows;
    public static bool Dark { get; private set; }

    /// <summary>Raised after the colours changed, for what is drawn by hand (the mind map) or built with mixed colours.</summary>
    public static event Action? Changed;

    /// <summary>Takes charge of the colours in the app's resources. Call once, after Theme.xaml is loaded.</summary>
    public static void Start(ThemeChoice choice)
    {
        var resources = Application.Current.Resources;
        Keys.Clear();
        foreach (var key in resources.Keys.OfType<string>().Where(k => k.EndsWith(".Light", StringComparison.Ordinal)))
        {
            var name = key[..^".Light".Length];
            if (resources.Contains(name + ".Dark") && resources.Contains(name)) Keys.Add(name);
        }
        // Brushes of the app's own, never frozen, so that their colour can change while they are on screen.
        foreach (var name in Keys) resources[name] = Live(name, Value(name, false));
        // Parts that WPF draws itself, such as the corner between two scroll bars, take these.
        resources[SystemColors.ControlBrushKey] = resources["Canvas"];
        resources[SystemColors.WindowBrushKey] = resources["Surface"];
        resources[SystemColors.WindowTextBrushKey] = resources["Ink"];
        resources[SystemColors.ControlTextBrushKey] = resources["Ink"];
        resources[SystemColors.GrayTextBrushKey] = resources["Faint"];
        Choice = choice;
        Apply(Wanted(choice), true);
    }

    /// <summary>Follow Windows, or stay light or dark.</summary>
    public static void Choose(ThemeChoice choice)
    {
        Choice = choice;
        Apply(Wanted(choice), true); // also when the colours stay: what shows the choice must follow
    }

    /// <summary>Whether Windows is set to show apps dark.</summary>
    public static bool WindowsIsDark()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int light && light == 0;
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return false;
        }
    }

    private static bool Wanted(ThemeChoice choice) => choice switch
    {
        ThemeChoice.Light => false,
        ThemeChoice.Dark => true,
        _ => WindowsIsDark()
    };

    private static Color Value(string name, bool dark) => (Color)Application.Current.Resources[name + (dark ? ".Dark" : ".Light")];

    private static void Apply(bool dark, bool always = false)
    {
        if (dark == Dark && !always) return;
        Dark = dark;
        var resources = Application.Current.Resources;
        foreach (var name in Keys)
        {
            var colour = Value(name, dark);
            if (Paints.TryGetValue(name, out var paint) && resources[name] is SolidColorBrush { IsFrozen: false }) paint.Color = colour;
            else resources[name] = Live(name, colour); // a brush that was replaced or frozen after all: only what looks it up again follows
        }
        foreach (var window in Open()) TitleBar(window);
        Changed?.Invoke();
    }

    private static List<Window> Open()
    {
        Windows.RemoveAll(w => !w.TryGetTarget(out _));
        return Windows.Select(w => w.TryGetTarget(out var window) ? window : null).OfType<Window>().ToList();
    }

    /// <summary>
    /// Gives a window a frame in the theme's colours (every window: the main one and the dialogs), and lets the app
    /// notice when Windows switches between light and dark.
    /// </summary>
    public static void Attach(Window window)
    {
        Windows.Add(new WeakReference<Window>(window));
        if (new WindowInteropHelper(window).Handle != IntPtr.Zero) Hook(window);
        else window.SourceInitialized += (_, _) => Hook(window);
    }

    private static void Hook(Window window)
    {
        TitleBar(window);
        HwndSource.FromHwnd(new WindowInteropHelper(window).Handle)?.AddHook(Listen);
    }

    private const int SettingChanged = 0x001A; // WM_SETTINGCHANGE

    private static IntPtr Listen(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message == SettingChanged && Choice == ThemeChoice.Windows && lParam != IntPtr.Zero
            && Marshal.PtrToStringUni(lParam) == "ImmersiveColorSet")
            Application.Current.Dispatcher.BeginInvoke(new Action(() => Ui.Try(() => Apply(WindowsIsDark()))));
        return IntPtr.Zero;
    }

    // The frame is drawn by Windows. Windows 10 (from 20H1) and 11 can draw it dark; Windows 11 can also take the
    // app's own colours and round the corners, so that the title bar and the page are one surface. Older Windows
    // ignore the requests, and a request that fails changes nothing.
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

    private const int DarkTitle = 20, DarkTitleOld = 19, Corners = 33, BorderColour = 34, CaptionColour = 35, CaptionText = 36;
    private const int Round = 2; // DWMWCP_ROUND

    private static void TitleBar(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero) return;
        try
        {
            var dark = Dark ? 1 : 0;
            if (DwmSetWindowAttribute(handle, DarkTitle, ref dark, sizeof(int)) != 0)
                DwmSetWindowAttribute(handle, DarkTitleOld, ref dark, sizeof(int));
            var round = Round;
            DwmSetWindowAttribute(handle, Corners, ref round, sizeof(int));
            var caption = Rgb(Value("Canvas", Dark));
            var text = Rgb(Value("Ink", Dark));
            var border = Rgb(Value("Canvas", Dark));
            DwmSetWindowAttribute(handle, CaptionColour, ref caption, sizeof(int));
            DwmSetWindowAttribute(handle, CaptionText, ref text, sizeof(int));
            DwmSetWindowAttribute(handle, BorderColour, ref border, sizeof(int));
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            // Without the Desktop Window Manager the frame keeps the Windows look.
        }
    }

    private static int Rgb(Color c) => c.R | (c.G << 8) | (c.B << 16); // COLORREF is 0x00BBGGRR
}
