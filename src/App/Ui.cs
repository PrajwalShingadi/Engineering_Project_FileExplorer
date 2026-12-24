using System.Diagnostics;
using System.Windows.Automation;

namespace ProjectFileTracker.Desktop;

/// <summary>What every screen needs.</summary>
/// <param name="Go">Opens a record on its tab: (project, or null for a general task; kind of record; record).</param>
public sealed record Session(Tracker Tracker, Action Refresh, Action<TargetType, long, string> ShowHistory,
    Action<long> CheckNow, Action<long> ReviewMatches, Action<long?, TargetType, long> Go)
{
    /// <summary>Opens the Timesheet tab.</summary>
    public Action OpenTimesheet { get; init; } = () => { };
}

public interface IProjectView
{
    void Reload(Project project);
}

/// <summary>A screen that can show every project at once, and general tasks, when the project box says All projects.</summary>
public interface IAllProjects
{
    void ReloadAll();
}

/// <summary>A screen that can jump to one of its records, for search results.</summary>
public interface ISelects
{
    void Select(long id);
}

/// <summary>An entry in a drop-down list.</summary>
public sealed record Choice<T>(T Value, string Text)
{
    public override string ToString() => Text;
}

public static class Ui
{
    public const string AppName = "Project File Tracker";

    /// <summary>The version set in Directory.Build.props, such as "2.1".</summary>
    public static readonly string Version =
        (typeof(Ui).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
            .OfType<System.Reflection.AssemblyInformationalVersionAttribute>().FirstOrDefault()?.InformationalVersion ?? "")
        .Split('+')[0];

    /// <summary>Used by the screen check, so that an error fails the check instead of waiting on a message box.</summary>
    public static Action<Exception>? ErrorHook;

    public static void Error(Exception e)
    {
        // A plain ArgumentException is the app asking to check what was typed. Anything else is worth keeping.
        if (e.GetType() != typeof(ArgumentException)) ErrorLog.Write("Shown to the user", e);
        if (ErrorHook is { } hook) hook(e);
        else MessageBox.Show(e.Message, AppName, MessageBoxButton.OK, MessageBoxImage.Warning);
    }
    /// <summary>Used by the screen check in place of message boxes.</summary>
    public static Action<string>? InfoHook;
    public static Func<string, bool>? AskHook;

    public static void Info(string text)
    {
        if (InfoHook is { } hook) hook(text);
        else MessageBox.Show(text, AppName, MessageBoxButton.OK, MessageBoxImage.Information);
    }

    /// <summary>A yes or no question; "No" is the answer if Enter is pressed without looking.</summary>
    public static bool Ask(string text) => AskHook is { } hook ? hook(text)
        : MessageBox.Show(text, AppName, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;

    public static void Try(Action action)
    {
        try { action(); }
        catch (Exception e) { Error(e); }
    }

    // ---- the look (see Theme.xaml) ----

    public static Brush Colour(string key) => (Brush)Application.Current.FindResource(key);

    private static readonly Dictionary<string, Color> Sections = new()
    {
        ["Blue"] = Color.FromRgb(0x25, 0x63, 0xEB), ["Green"] = Color.FromRgb(0x16, 0xA3, 0x4A), ["Red"] = Color.FromRgb(0xDC, 0x26, 0x26),
        ["Orange"] = Color.FromRgb(0xEA, 0x58, 0x0C), ["Purple"] = Color.FromRgb(0x93, 0x33, 0xEA), ["Teal"] = Color.FromRgb(0x0D, 0x94, 0x88),
        ["Pink"] = Color.FromRgb(0xDB, 0x27, 0x77), ["Amber"] = Color.FromRgb(0xD9, 0x77, 0x06), ["Indigo"] = Color.FromRgb(0x4F, 0x46, 0xE5),
        ["Lime"] = Color.FromRgb(0x65, 0xA3, 0x0D), ["Brown"] = Color.FromRgb(0x92, 0x40, 0x0E), ["Grey"] = Color.FromRgb(0x64, 0x74, 0x8B),
    };

    /// <summary>How a mail section colour looks: strong for the edge and text, soft for the background.</summary>
    public static (Brush Strong, Brush Soft) SectionColour(string name)
    {
        var c = Sections.TryGetValue(name, out var found) ? found : Sections["Grey"];
        // On a dark background the colour is lifted towards white, so that its text stays easy to read.
        if (Themes.Dark) c = Color.FromRgb((byte)(c.R + (255 - c.R) * 0.4), (byte)(c.G + (255 - c.G) * 0.4), (byte)(c.B + (255 - c.B) * 0.4));
        var strong = new SolidColorBrush(c);
        var soft = new SolidColorBrush(Color.FromArgb(0x30, c.R, c.G, c.B));
        strong.Freeze();
        soft.Freeze();
        return (strong, soft);
    }
    public static Style Look(object key) => (Style)Application.Current.FindResource(key);
    public static FontFamily Font(string key) => (FontFamily)Application.Current.FindResource(key);
    public static DataTemplate Template(string key) => (DataTemplate)Application.Current.FindResource(key);

    /// <summary>Gives a window the app's background and font.</summary>
    public static void Dress(Window window)
    {
        window.Background = Colour("Canvas");
        window.Foreground = Colour("Ink");
        window.FontFamily = Font("UiFont");
        window.FontSize = 13;
        window.UseLayoutRounding = true;
        TextOptions.SetTextFormattingMode(window, TextFormattingMode.Display);
        Themes.Attach(window);
    }

    /// <summary>
    /// The smooth corner of a button drawn by the SquircleButton template (Theme.xaml), such as 13 on a 38 px icon
    /// button or 11 on a 30 px one.
    /// </summary>
    public static readonly DependencyProperty CornerProperty = DependencyProperty.RegisterAttached("Corner", typeof(CornerRadius), typeof(Ui),
        new FrameworkPropertyMetadata(new CornerRadius(13), FrameworkPropertyMetadataOptions.AffectsRender));
    public static CornerRadius GetCorner(DependencyObject element) => (CornerRadius)element.GetValue(CornerProperty);
    public static void SetCorner(DependencyObject element, CornerRadius value) => element.SetValue(CornerProperty, value);

    /// <summary>The sunk capsule that a row of switches sits in, such as Week, Month and Year.</summary>
    public static SquircleBorder Track(UIElement content) => new()
    {
        Child = content, Capsule = true, Background = Colour("Sunk"), BorderBrush = Colour("LineSoft"), BorderThickness = 1,
        Padding = new Thickness(3)
    };

    /// <summary>A card: a squircle in the surface colour with a hairline, radius 22.</summary>
    public static SquircleBorder Card(UIElement content, double padding = 16) => new LiftedBorder
    {
        Background = Colour("Surface"), BorderBrush = Colour("LineSoft"), BorderThickness = 1, Lift = 1,
        CornerRadius = new CornerRadius(22), Padding = new Thickness(padding), Child = content
    };

    /// <summary>
    /// The standard card with a title row: the title on the left, a legend, actions or a switch on the right, and the
    /// content under it. <paramref name="inset"/> is the room around the content; rows that run from edge to edge
    /// (with a hairline between them) take 0 at the sides.
    /// </summary>
    public static SquircleBorder Panel(string title, UIElement? right, UIElement content, Thickness? inset = null)
    {
        var heading = new TextBlock
        {
            Text = title, FontFamily = Font("DisplayFont"), FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = Colour("Ink"),
            VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis
        };
        var head = new DockPanel { Margin = new Thickness(22, 18, 22, 0), MinHeight = 30, LastChildFill = true };
        if (right is not null)
        {
            if (right is FrameworkElement r) r.VerticalAlignment = VerticalAlignment.Center;
            Dock(head, right, System.Windows.Controls.Dock.Right);
        }
        head.Children.Add(heading);
        if (content is FrameworkElement c) c.Margin = inset ?? new Thickness(22, 12, 22, 20);
        var body = new DockPanel();
        Dock(body, head, System.Windows.Controls.Dock.Top);
        body.Children.Add(content);
        return Card(body, 0);
    }

    /// <summary>
    /// An outline capsule (26 px) with a small squircle dot and a word, such as "18 days late" or "On plan".
    /// <paramref name="state"/> is "late" (orange, with a glow), "soon" (amber), "ok" (green), "now" (ice blue) or
    /// "plain" (grey).
    /// </summary>
    public static SquircleBorder StatusChip(string text, string state, bool small = false)
    {
        var (dot, ink, ring) = state switch
        {
            "late" => ("Accent", "LateInk", "LateRing"),
            "soon" => ("Soon", "WarnInk", "SoonRing"),
            "ok" => ("Ok", "Ok", "OkRing"),
            "now" => ("Now", "Muted", "Line"),
            _ => ("Faint", "Muted", "Line")
        };
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(new Dot { Fill = Colour(dot), Size = 7, Glow = state == "late", Margin = new Thickness(0, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center });
        row.Children.Add(new TextBlock
        {
            Text = text, FontSize = small ? 11.5 : 12, FontWeight = FontWeights.Medium, Foreground = Colour(ink), VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        return new SquircleBorder
        {
            Child = row, Capsule = true, BorderBrush = Colour(ring), BorderThickness = 1, Height = small ? 22 : 26,
            Padding = new Thickness(small ? 8 : 9, 0, small ? 10 : 11, 0), VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Left, ToolTip = text
        };
    }

    /// <summary>A fact in mono on a sunk capsule, such as a path, a count or a date.</summary>
    public static SquircleBorder MonoTag(string text) => new()
    {
        Child = new TextBlock
        {
            Text = text, FontFamily = Font("MonoFont"), FontSize = 11.5, Foreground = Colour("Muted"), VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        },
        Capsule = true, Background = Colour("Sunk"), BorderBrush = Colour("LineSoft"), BorderThickness = 1, Height = 24,
        Padding = new Thickness(10, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left
    };

    /// <summary>
    /// A notice that needs a look: an amber capsule with a live dot, one line of text and, if given, a small action
    /// capsule such as "Review". The whole text is in its tip.
    /// </summary>
    public static SquircleBorder Notice(string text, string? action = null, Action? click = null)
    {
        var line = text.Replace("\r", "").Replace("\n", "  ");
        var row = new DockPanel { LastChildFill = true };
        Dock(row, new Dot { Fill = Colour("Soon"), Size = 7, Glow = true, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center },
            System.Windows.Controls.Dock.Left);
        if (action is not null && click is not null)
        {
            var words = new StackPanel { Orientation = Orientation.Horizontal };
            words.Children.Add(new TextBlock { Text = action, VerticalAlignment = VerticalAlignment.Center });
            words.Children.Add(new TextBlock
            {
                Text = "\uE72A", FontFamily = Font("IconFont"), FontSize = 10, Margin = new Thickness(6, 1, 0, 0), VerticalAlignment = VerticalAlignment.Center
            });
            var go = new Button
            {
                Content = words, Style = Look("Small"), MinHeight = 24, Height = 24, Padding = new Thickness(11, 0, 10, 0), FontWeight = FontWeights.SemiBold,
                Background = Colour("Surface"), BorderBrush = Colour("LineSoft"), Foreground = Colour("Ink"), Margin = new Thickness(12, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            go.Click += (_, _) => Try(click);
            Dock(row, go, System.Windows.Controls.Dock.Right);
        }
        row.Children.Add(new TextBlock
        {
            Text = line, Foreground = Colour("WarnInk"), FontWeight = FontWeights.Medium, VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        return new SquircleBorder
        {
            Child = row, Capsule = true, Background = Colour("WarnSoft"), Height = 34, Padding = new Thickness(14, 0, 5, 0),
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, ToolTip = text
        };
    }

    /// <summary>A switch of a few choices in a sunk capsule, the chosen one raised: "Weeks / Project", "4 weeks / Month / All".</summary>
    public static Segmented Segmented(params string[] options) => new(options);

    /// <summary>A capsule button with words and an optional symbol before them. Primary is the ink one; small is 30 px tall.</summary>
    public static Button CapsuleButton(string text, Action click, string? glyph = null, bool primary = false, bool small = false)
    {
        var b = new Button { Style = Look(primary ? small ? "PrimarySmall" : "Primary" : small ? "Small" : "Secondary") };
        if (glyph is null) b.Content = text;
        else
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(new TextBlock
            {
                Text = glyph, FontFamily = Font("IconFont"), FontSize = small ? 12 : 14, FontWeight = FontWeights.Normal,
                Margin = new Thickness(0, 1, small ? 7 : 9, 0), VerticalAlignment = VerticalAlignment.Center
            });
            row.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
            b.Content = row;
            AutomationProperties.SetName(b, text);
        }
        b.Click += (_, _) => Try(click);
        return b;
    }

    /// <summary>
    /// A squircle button with one symbol. <paramref name="size"/> is 38 by default (radius 13); 30 gives the small one
    /// (radius 11). On a plate, it has the surface colour and a hairline, as in the top bar.
    /// </summary>
    public static Button SquircleButton(string glyph, string hint, Action click, double size = 38, bool plate = false)
    {
        var b = new Button { Content = glyph, ToolTip = hint, Style = Look(plate ? "IconPlate" : "IconButton"), Width = size, Height = size };
        SetCorner(b, new CornerRadius(Math.Round(size * 0.35)));
        if (size < 34) b.FontSize = 12;
        AutomationProperties.SetName(b, hint);
        b.Click += (_, _) => Try(click);
        return b;
    }

    /// <summary>"More": a squircle with three dots that opens a menu, filled when it opens.</summary>
    public static Button More(string hint, Action<ContextMenu> fill, double size = 38)
    {
        Button? b = null;
        b = SquircleButton("\uE712", hint, () =>
        {
            var menu = Menu();
            fill(menu);
            menu.PlacementTarget = b;
            menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            b!.ContextMenu = menu;
            menu.IsOpen = true;
        }, size);
        return b;
    }

    /// <summary>A small squircle marker in a colour of the theme, glowing when it shows something live.</summary>
    public static Dot Dot(string colourKey, double size = 7, bool glow = false) => new() { Fill = Colour(colourKey), Size = size, Glow = glow };

    public static Button Button(string text, Action click, string? look = null)
    {
        var b = new Button { Content = text, Margin = new Thickness(0, 0, 8, 8) };
        if (look is not null) b.Style = Look(look);
        b.Click += (_, _) => Try(click);
        return b;
    }

    /// <summary>A small square button showing one symbol from the Windows icon font.</summary>
    public static Button IconButton(string glyph, string hint, Action click)
    {
        var b = new Button { Content = glyph, ToolTip = hint, Style = Look("IconButton") };
        b.Click += (_, _) => Try(click);
        return b;
    }

    public static TextBlock Text(string text = "", bool bold = false, double size = 0)
    {
        var t = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) };
        if (bold) t.FontWeight = FontWeights.SemiBold;
        if (size > 0) t.FontSize = size;
        return t;
    }

    public static TextBlock Muted(string text = "", double size = 12) => new()
    {
        Text = text, TextWrapping = TextWrapping.Wrap, FontSize = size, Foreground = Colour("Muted")
    };

    /// <summary>Text the user can select and copy.</summary>
    public static TextBox ReadOnly() => new()
    {
        Style = Look("Plain"), Margin = new Thickness(0, 0, 0, 8), MaxHeight = 220, VerticalScrollBarVisibility = ScrollBarVisibility.Auto
    };

    /// <summary>A text box that shows a faint hint while it is empty.</summary>
    public static Grid Hinted(TextBox box, string hint)
    {
        var label = new TextBlock
        {
            Text = hint, Foreground = Colour("Faint"), IsHitTestVisible = false, TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(13, box.AcceptsReturn ? 9 : 0, 10, 0),
            VerticalAlignment = box.AcceptsReturn ? VerticalAlignment.Top : VerticalAlignment.Center
        };
        box.TextChanged += (_, _) => label.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        label.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        var grid = new Grid();
        grid.Children.Add(box);
        grid.Children.Add(label);
        return grid;
    }

    public static WrapPanel Bar(params UIElement[] items)
    {
        var bar = new WrapPanel { Margin = new Thickness(0, 0, 0, 4) };
        foreach (var i in items) bar.Children.Add(i);
        return bar;
    }

    public static T Dock<T>(DockPanel panel, T element, Dock side) where T : UIElement
    {
        DockPanel.SetDock(element, side);
        panel.Children.Add(element);
        return element;
    }

    /// <summary>
    /// Leaves the square where two scroll bars meet unpainted. Windows fills it with the window's colour, which cut the
    /// rounded corner of the card behind it.
    /// </summary>
    public static ScrollViewer ClearCorner(ScrollViewer scroll)
    {
        scroll.Loaded += (_, _) =>
        {
            if (scroll.Template?.FindName("Corner", scroll) is System.Windows.Shapes.Shape corner) corner.Fill = Brushes.Transparent;
        };
        return scroll;
    }

    /// <summary>Fills the space it is given, and scrolls when that is smaller than the screen needs.</summary>
    public static ScrollViewer Roomy(UIElement content, double width, double height)
    {
        var holder = new Border { Child = content };
        var scroll = new ScrollViewer
        {
            Content = holder, Focusable = false,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        void Fit()
        {
            if (scroll.ViewportWidth <= 0) return;
            holder.Width = Math.Max(width, scroll.ViewportWidth);
            holder.Height = Math.Max(height, scroll.ViewportHeight);
        }
        scroll.SizeChanged += (_, _) => Fit();
        scroll.ScrollChanged += (_, e) => { if (e.ViewportWidthChange != 0 || e.ViewportHeightChange != 0) Fit(); };
        return ClearCorner(scroll);
    }

    /// <summary>Two resizable areas side by side.</summary>
    public static Grid Split(UIElement left, UIElement right, double leftWeight = 2, double rightWeight = 1)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(leftWeight, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(rightWeight, GridUnitType.Star) });
        var splitter = new GridSplitter { Width = 12, HorizontalAlignment = HorizontalAlignment.Stretch, Background = Brushes.Transparent };
        Grid.SetColumn(left, 0);
        Grid.SetColumn(splitter, 1);
        Grid.SetColumn(right, 2);
        grid.Children.Add(left);
        grid.Children.Add(splitter);
        grid.Children.Add(right);
        return grid;
    }

    /// <summary>A read-only table. Each column is (heading, property name, width; 0 means fill).</summary>
    public static DataGrid Table(params (string Header, string Property, double Width)[] columns)
    {
        var grid = EmptyTable();
        foreach (var (header, property, width) in columns)
            grid.Columns.Add(Column(header, property, width, grid.Columns.Count == 0 ? "CellText" : "CellMuted"));
        return grid;
    }

    public static DataGrid EmptyTable() => new()
    {
        AutoGenerateColumns = false, IsReadOnly = true, SelectionMode = DataGridSelectionMode.Single, CanUserAddRows = false
    };

    public static DataGridTextColumn Column(string header, string property, double width, string look) => new()
    {
        Header = header,
        Binding = new Binding(property) { Mode = BindingMode.OneWay },
        Width = width > 0 ? new DataGridLength(width) : new DataGridLength(1, DataGridLengthUnitType.Star),
        // Columns keep their width in a small window; the table scrolls sideways instead of squeezing them.
        MinWidth = width > 0 ? width : 150,
        ElementStyle = Look(look)
    };

    /// <summary>The element of a kind that was clicked on, if any: for telling a row from the empty space.</summary>
    public static T? Within<T>(object source) where T : DependencyObject
    {
        for (var node = source as DependencyObject; node is not null;
             node = node is Visual ? VisualTreeHelper.GetParent(node) : LogicalTreeHelper.GetParent(node))
            if (node is T found) return found;
        return null;
    }

    public static ContextMenu Menu() => new() { Style = Look("Menu"), FontFamily = Font("UiFont"), FontSize = 13 };

    public static void Entry(ContextMenu menu, string text, Action click, string keys = "", bool enabled = true)
    {
        var item = new MenuItem { Header = text, InputGestureText = keys, IsEnabled = enabled, Style = Look("MenuEntry") };
        item.Click += (_, _) => Try(click);
        menu.Items.Add(item);
    }

    public static void Line(ContextMenu menu) => menu.Items.Add(new Separator { Style = Look("MenuLine") });

    public static DateOnly? Date(DatePicker picker) => picker.SelectedDate is { } d ? DateOnly.FromDateTime(d) : null;

    public static void Copy(string text) => Clipboard.SetText(text);

    /// <summary>Used by the screen check in place of the Save as window: given the suggested name, it returns a path or null.</summary>
    public static Func<string, string?>? SaveAsHook;

    /// <summary>
    /// Asks where to save a new file, starting in Documents. A name that is already taken is refused, because the app
    /// never overwrites a file. Returns null when the user cancels.
    /// </summary>
    public static string? SaveAs(string suggested, string kind, string extension)
    {
        while (true)
        {
            string? path;
            if (SaveAsHook is { } hook) path = hook(suggested);
            else
            {
                var dialog = new Microsoft.Win32.SaveFileDialog
                {
                    FileName = suggested, DefaultExt = extension, AddExtension = true, OverwritePrompt = false,
                    Filter = $"{kind} (*{extension})|*{extension}",
                    InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)
                };
                path = dialog.ShowDialog() == true ? dialog.FileName : null;
            }
            if (path is null) return null;
            if (!File.Exists(path) && !Directory.Exists(path)) return path;
            Info($"There is already a file called {Path.GetFileName(path)} there.\n\nThe app never overwrites a file. Choose another name.");
        }
    }

    public static void Open(string path)
    {
        if (!File.Exists(path) && !Directory.Exists(path)) throw new FileNotFoundException("This item is not on disk any more:\n" + path);
        Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
    }

    public static void ShowInExplorer(string path)
    {
        if (!File.Exists(path) && !Directory.Exists(path)) throw new FileNotFoundException("This item is not on disk any more:\n" + path);
        Process.Start(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), $"/select,\"{path}\"");
    }

    public static string Size(long bytes) =>
        bytes < 1024 ? $"{bytes} B" : bytes < 1024 * 1024 ? $"{bytes / 1024.0:0.#} KB"
        : bytes < 1024L * 1024 * 1024 ? $"{bytes / (1024.0 * 1024):0.#} MB" : $"{bytes / (1024.0 * 1024 * 1024):0.##} GB";
}

/// <summary>
/// A <see cref="SquircleBorder"/> that stands up from the page with a soft shadow of its own: Lift 1 for cards (a
/// faint 1 px shadow, seen in light mode), Lift 2 for what is raised, such as the chosen tab or segment. The shadow
/// is drawn as a few widening layers of the theme's Shadow colour, not as an effect, so it costs nothing in a list.
/// </summary>
public class LiftedBorder : SquircleBorder
{
    public static readonly DependencyProperty LiftProperty = DependencyProperty.Register(nameof(Lift), typeof(double), typeof(LiftedBorder),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public double Lift { get => (double)GetValue(LiftProperty); set => SetValue(LiftProperty, value); }

    // (how far down, how much wider, opacity) of each layer, from the outer one in
    private static readonly (double Down, double Grow, double Opacity)[] Low = { (1, 0, 0.55) };
    private static readonly (double Down, double Grow, double Opacity)[] High =
        { (4, 6, 0.07), (3, 3.5, 0.12), (2, 1.5, 0.22), (1, 0, 0.45) };

    protected override void OnRender(DrawingContext dc)
    {
        if (Lift > 0 && ActualWidth > 0 && ActualHeight > 0 && Background is not null)
        {
            var shadow = Ui.Colour("Shadow");
            foreach (var (down, grow, opacity) in Lift >= 2 ? High : Low)
            {
                var rect = new Rect(-grow, down - grow, ActualWidth + 2 * grow, ActualHeight + 2 * grow);
                var shape = Capsule ? Squircle.Capsule(rect)
                    : Squircle.Shape(rect, new CornerRadius(CornerRadius.TopLeft + grow, CornerRadius.TopRight + grow,
                        CornerRadius.BottomRight + grow, CornerRadius.BottomLeft + grow), Smoothing);
                dc.PushOpacity(opacity);
                dc.DrawGeometry(shadow, null, shape);
                dc.Pop();
            }
        }
        base.OnRender(dc);
    }
}

/// <summary>A small squircle marker (0.36 of its size as radius). A live one glows, like a lamp: the timer, a late chip.</summary>
public sealed class Dot : FrameworkElement
{
    public static readonly DependencyProperty FillProperty = DependencyProperty.Register(nameof(Fill), typeof(Brush), typeof(Dot),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public Brush? Fill { get => (Brush?)GetValue(FillProperty); set => SetValue(FillProperty, value); }
    public double Size { get; set; } = 7;
    public bool Glow { get; set; }

    protected override Size MeasureOverride(Size available) => new(Size, Size);

    protected override void OnRender(DrawingContext dc)
    {
        var rect = new Rect(0, 0, Size, Size);
        if (Glow)
            foreach (var (grow, opacity) in new[] { (6.0, 0.06), (4.0, 0.10), (2.4, 0.16), (1.2, 0.24) })
            {
                dc.PushOpacity(opacity);
                var halo = new Rect(-grow, -grow, Size + 2 * grow, Size + 2 * grow);
                dc.DrawGeometry(Fill, null, Squircle.Shape(halo, (Size + 2 * grow) * 0.42));
                dc.Pop();
            }
        dc.DrawGeometry(Fill, null, Squircle.Shape(rect, Size * 0.36));
    }
}

/// <summary>A switch of a few choices in a sunk capsule, the chosen one raised (Ui.Segmented).</summary>
public sealed class Segmented : SquircleBorder
{
    private readonly List<RadioButton> _parts = new();
    private bool _setting;

    /// <summary>Raised when the user chooses another part, with its index.</summary>
    public event Action<int>? Changed;

    public Segmented(IEnumerable<string> options)
    {
        Capsule = true;
        Background = Ui.Colour("Sunk");
        BorderBrush = Ui.Colour("LineSoft");
        BorderThickness = 1;
        Padding = new Thickness(3);
        HorizontalAlignment = HorizontalAlignment.Left;
        VerticalAlignment = VerticalAlignment.Center;
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        var group = "Segmented" + GetHashCode();
        foreach (var option in options)
        {
            var index = _parts.Count;
            var part = new RadioButton { Content = option, Style = Ui.Look("Segment"), GroupName = group, IsChecked = index == 0 };
            part.Checked += (_, _) =>
            {
                if (_setting) return;
                Ui.Try(() => Changed?.Invoke(index));
            };
            _parts.Add(part);
            row.Children.Add(part);
        }
        Child = row;
    }

    /// <summary>The chosen part. Setting it does not raise <see cref="Changed"/>.</summary>
    public int SelectedIndex
    {
        get => _parts.FindIndex(p => p.IsChecked == true);
        set
        {
            _setting = true;
            for (var i = 0; i < _parts.Count; i++) _parts[i].IsChecked = i == value;
            _setting = false;
        }
    }
}
