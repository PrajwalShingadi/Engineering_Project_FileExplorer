using System.Diagnostics;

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

    /// <summary>The groove that a row of switches sits in, such as Week, Month and Year.</summary>
    public static Border Track(UIElement content) => new()
    {
        Child = content, Background = Colour("Track"), BorderBrush = Colour("LineSoft"), BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(10), Padding = new Thickness(3)
    };

    /// <summary>A rounded panel in the surface colour.</summary>
    public static Border Card(UIElement content, double padding = 16) => new()
    {
        Background = Colour("Surface"), BorderBrush = Colour("Line"), BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(12), Padding = new Thickness(padding), Child = content
    };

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
            Margin = new Thickness(11, box.AcceptsReturn ? 8 : 0, 8, 0),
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
        return scroll;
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
        Process.Start("explorer.exe", $"/select,\"{path}\"");
    }

    public static string Size(long bytes) =>
        bytes < 1024 ? $"{bytes} B" : bytes < 1024 * 1024 ? $"{bytes / 1024.0:0.#} KB"
        : bytes < 1024L * 1024 * 1024 ? $"{bytes / (1024.0 * 1024):0.#} MB" : $"{bytes / (1024.0 * 1024 * 1024):0.##} GB";
}
