using System.Collections.Specialized;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Input;

namespace ProjectFileTracker.Desktop;

/// <summary>
/// The panel on the left: Desktop, Downloads, Documents, Pictures and the drives of the computer, and what is in
/// them. Something downloaded, such as a datasheet, can be dragged onto a folder of the map, or copied into the
/// folder selected on the map, without going to File Explorer. The panel only reads: copying goes through the same
/// Paste as the toolbar, so nothing is written over and the original stays where it is.
/// </summary>
public sealed class PlacesPanel : DockPanel
{
    /// <param name="Sign">"folder" or "drive": which picture the place gets.</param>
    /// <param name="Used">For a drive: the share of it in use, 0 to 1; otherwise null.</param>
    public sealed record Place(string Name, string Path, string Sign, string? Detail = null, double? Used = null);

    /// <summary>One file or folder in the list.</summary>
    public sealed record Entry(string Path, string Name, bool IsFolder, DateTime ModifiedUtc, long Size)
    {
        public string Info => IsFolder ? "Folder" : $"{Time.Show(ModifiedUtc)} · {Ui.Size(Size)}";
        public ImageSource Icon => Icons.For(IsFolder ? FileKinds.Folder : FileKinds.Of(Name));
    }

    private readonly StackPanel _places = new();
    private readonly TextBlock _where = new() { FontSize = 13, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _up;
    private readonly ListBox _list = new() { SelectionMode = SelectionMode.Extended, BorderThickness = new Thickness(0), Background = Brushes.Transparent };
    private readonly TextBlock _empty = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12.5, Margin = new Thickness(2, 12, 2, 0) };
    private readonly Func<string?> _target;
    private readonly Action<List<string>> _copyHere;
    private string? _folder;
    private int _loads;
    private Point _pressed;

    /// <param name="target">The folder selected on the map, if any, for "Copy into the selected folder".</param>
    /// <param name="copyHere">Copies the given files and folders into the folder selected on the map.</param>
    public PlacesPanel(Func<string?> target, Action<List<string>> copyHere)
    {
        _target = target;
        _copyHere = copyHere;
        Margin = new Thickness(16, 16, 12, 8);
        _empty.Foreground = Ui.Colour("Muted");

        var title = new TextBlock
        {
            Text = "Places", FontFamily = Ui.Font("DisplayFont"), FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = Ui.Colour("Ink"),
            Margin = new Thickness(2, 0, 0, 2)
        };
        var hint = Ui.Muted("Drag a file onto a folder of the map to copy it there.", 12);
        hint.Foreground = Ui.Colour("Faint");
        hint.Margin = new Thickness(2, 0, 0, 10);
        var top = new StackPanel();
        top.Children.Add(title);
        top.Children.Add(hint);
        top.Children.Add(_places);
        Dock(this, top, System.Windows.Controls.Dock.Top);

        // The folder shown: up one folder, and its name. A hairline sets it apart from the places above.
        _up = Ui.SquircleButton("\uE74A", "Up one folder", Up, 30);
        _up.Margin = new Thickness(0, 0, 10, 0);
        var bar = new DockPanel { Margin = new Thickness(2, 0, 0, 0), Height = 44 };
        Dock(bar, _up, System.Windows.Controls.Dock.Left);
        bar.Children.Add(_where);
        var rule = new Border
        {
            Child = bar, BorderBrush = Ui.Colour("LineSoft"), BorderThickness = new Thickness(0, 1, 0, 1), Margin = new Thickness(-16, 8, -12, 4),
            Padding = new Thickness(14, 0, 12, 0)
        };
        Dock(this, rule, System.Windows.Controls.Dock.Top);

        _list.ItemTemplate = Template();
        ScrollViewer.SetHorizontalScrollBarVisibility(_list, ScrollBarVisibility.Disabled);
        VirtualizingPanel.SetIsVirtualizing(_list, true);
        var body = new Grid();
        body.Children.Add(_list);
        body.Children.Add(_empty);
        Children.Add(body);

        _list.MouseDoubleClick += (_, e) => { if (Item(e.OriginalSource) is { } item) Ui.Try(() => Open(item)); };
        _list.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && _list.SelectedItem is Entry item) { e.Handled = true; Ui.Try(() => Open(item)); }
            else if (e.Key == Key.Back) { e.Handled = true; Up(); }
            else if (e.Key == Key.C && Keyboard.Modifiers == ModifierKeys.Control) { e.Handled = true; Ui.Try(CopyToClipboard); }
        };
        _list.PreviewMouseLeftButtonDown += (_, e) => _pressed = e.GetPosition(_list);
        _list.PreviewMouseMove += (_, e) => Ui.Try(() => DragOut(e));
        _list.ContextMenu = Ui.Menu();
        _list.ContextMenuOpening += (_, _) => Ui.Try(FillMenu);
        IsVisibleChanged += (_, _) => { if (IsVisible && _places.Children.Count == 0) Ui.Try(FillPlaces); };
    }

    /// <summary>What is in the list now. Used by the screen checks.</summary>
    public IReadOnlyList<Entry> Entries => _list.ItemsSource as IReadOnlyList<Entry> ?? Array.Empty<Entry>();

    /// <summary>The folder shown now. Used by the screen checks.</summary>
    public string? Folder => _folder;

    /// <summary>A row of the list: the picture of the kind, the name, and its date and size in mono.</summary>
    private static DataTemplate Template()
    {
        var name = new FrameworkElementFactory(typeof(TextBlock));
        name.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding(nameof(Entry.Name)));
        name.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
        name.SetValue(TextBlock.FontSizeProperty, 12.5);
        var info = new FrameworkElementFactory(typeof(TextBlock));
        info.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding(nameof(Entry.Info)));
        info.SetValue(TextBlock.FontFamilyProperty, Ui.Font("MonoFont"));
        info.SetValue(TextBlock.FontSizeProperty, 10.5);
        info.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
        info.SetValue(TextBlock.ForegroundProperty, Ui.Colour("Faint"));
        info.SetValue(MarginProperty, new Thickness(0, 1, 0, 0));
        var icon = new FrameworkElementFactory(typeof(Image));
        icon.SetBinding(Image.SourceProperty, new System.Windows.Data.Binding(nameof(Entry.Icon)));
        icon.SetValue(WidthProperty, 18.0);
        icon.SetValue(HeightProperty, 18.0);
        icon.SetValue(MarginProperty, new Thickness(0, 0, 10, 0));
        icon.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        var words = new FrameworkElementFactory(typeof(StackPanel));
        words.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        words.AppendChild(name);
        words.AppendChild(info);
        var row = new FrameworkElementFactory(typeof(DockPanel));
        row.SetValue(MinHeightProperty, 38.0);
        row.SetValue(ToolTipProperty, new System.Windows.Data.Binding(nameof(Entry.Path)));
        icon.SetValue(DockProperty, System.Windows.Controls.Dock.Left);
        row.AppendChild(icon);
        row.AppendChild(words);
        return new DataTemplate { VisualTree = row };
    }

    private static void Dock(DockPanel panel, UIElement child, System.Windows.Controls.Dock side)
    {
        DockPanel.SetDock(child, side);
        panel.Children.Add(child);
    }

    // ---- the places ----

    private void FillPlaces()
    {
        _places.Children.Clear();
        foreach (var place in Places()) _places.Children.Add(PlaceButton(place));
        if (_folder is null) Clear();
    }

    /// <summary>The usual folders of the user, then every drive that is ready.</summary>
    public static List<Place> Places()
    {
        var list = new List<Place>();
        void Add(string name, string? path, string sign)
        {
            if (!string.IsNullOrEmpty(path) && Directory.Exists(path)) list.Add(new Place(name, path, sign));
        }
        Add("Desktop", Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "folder");
        Add("Downloads", KnownFolder(new Guid("374DE290-123F-4565-9164-39C4925E467B")), "folder");
        Add("Documents", Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "folder");
        Add("Pictures", Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "folder");
        foreach (var drive in DriveInfo.GetDrives())
        {
            // A network drive that is not connected can take long to answer, so it is listed without asking it.
            string label;
            try
            {
                if (drive.DriveType == DriveType.Network) label = "Network drive";
                else if (!drive.IsReady) continue;
                else label = drive.VolumeLabel.Length > 0 ? drive.VolumeLabel : drive.DriveType == DriveType.Removable ? "USB drive" : "Local disk";
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
            var letter = drive.Name.TrimEnd('\\');
            string? detail = null;
            double? used = null;
            try
            {
                if (drive.DriveType != DriveType.Network && drive.TotalSize > 0)
                {
                    detail = $"{Ui.Size(drive.AvailableFreeSpace)} free of {Ui.Size(drive.TotalSize)}";
                    used = 1 - (double)drive.TotalFreeSpace / drive.TotalSize;
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            list.Add(new Place($"{label} ({letter})", drive.RootDirectory.FullName, "drive", detail, used));
        }
        return list;
    }

    /// <summary>
    /// A place: its picture (a drawn folder or drive), its name and, for a drive, how full it is: a thin capsule bar in
    /// ink, orange when nearly full, with the free space in mono.
    /// </summary>
    private Button PlaceButton(Place place)
    {
        var content = new DockPanel { HorizontalAlignment = HorizontalAlignment.Stretch, MinHeight = 28 };
        var picture = new Image
        {
            Source = place.Sign == "drive" ? Icons.Drive() : Icons.Folder(true), Width = 22, Height = 18, Margin = new Thickness(0, 0, 10, 0),
            VerticalAlignment = place.Used is null ? VerticalAlignment.Center : VerticalAlignment.Top
        };
        if (place.Used is not null) picture.Margin = new Thickness(0, 2, 10, 0);
        Dock(content, picture, System.Windows.Controls.Dock.Left);
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        words.Children.Add(new TextBlock { Text = place.Name, TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 13 });
        if (place.Used is { } used)
        {
            var share = Math.Clamp(used, 0, 1);
            var bar = new Grid { Height = 4, Margin = new Thickness(0, 5, 0, 3) };
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(share, GridUnitType.Star) });
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1 - share, GridUnitType.Star) });
            var track = new SquircleBorder { Background = Ui.Colour("LineSoft"), Capsule = true };
            Grid.SetColumnSpan(track, 2);
            bar.Children.Add(track);
            bar.Children.Add(new SquircleBorder { Background = Ui.Colour(share > 0.9 ? "Accent" : "Ink"), Capsule = true });
            words.Children.Add(bar);
        }
        if (place.Detail is not null)
            words.Children.Add(new TextBlock
            {
                Text = place.Detail, FontFamily = Ui.Font("MonoFont"), FontSize = 10.5, Foreground = Ui.Colour("Faint"),
                TextTrimming = TextTrimming.CharacterEllipsis
            });
        content.Children.Add(words);
        var button = Ui.Button("", () => Show(place.Path), "Quiet");
        button.Content = content;
        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        button.HorizontalAlignment = HorizontalAlignment.Stretch;
        // A tall row is a squircle (radius 12), not a capsule, so that its corners stay small.
        button.Template = (ControlTemplate)Application.Current.FindResource("SquircleButton");
        Ui.SetCorner(button, new CornerRadius(12));
        button.Margin = new Thickness(-8, 0, 0, 2);
        button.Padding = new Thickness(8, 6, 8, 6);
        button.ToolTip = place.Path;
        button.Tag = place.Path;
        return button;
    }

    /// <summary>Marks the place that holds the folder shown.</summary>
    private void MarkPlace()
    {
        var best = _places.Children.OfType<Button>()
            .Where(b => _folder is not null && b.Tag is string p && (PathUtil.Same(p, _folder) || PathUtil.IsUnder(_folder, p)))
            .OrderByDescending(b => ((string)b.Tag).Length).FirstOrDefault();
        foreach (var b in _places.Children.OfType<Button>())
        {
            b.Background = b == best ? Ui.Colour("Chosen") : Brushes.Transparent;
            b.FontWeight = b == best ? FontWeights.SemiBold : FontWeights.Normal;
            b.Foreground = b == best ? Ui.Colour("Ink") : Ui.Colour("Muted");
        }
    }

    /// <summary>Nothing chosen yet: the list stays empty until a place is clicked.</summary>
    private void Clear()
    {
        _loads++;
        _folder = null;
        _where.Text = "";
        _where.ToolTip = null;
        _up.IsEnabled = false;
        _list.ItemsSource = null;
        _empty.Text = "Click a place above to see what is in it.";
        _empty.Visibility = Visibility.Visible;
        MarkPlace();
    }

    // ---- the list ----

    /// <summary>Shows what is in a folder: folders first by name, then files with the newest first.</summary>
    public async void Show(string folder)
    {
        var load = ++_loads;
        _folder = folder;
        _where.Text = Path.GetFileName(Path.TrimEndingDirectorySeparator(folder)) is { Length: > 0 } n ? n : folder;
        _where.ToolTip = folder;
        _up.IsEnabled = Directory.GetParent(folder) is not null;
        MarkPlace();
        _empty.Text = "Reading…";
        _list.ItemsSource = null;
        List<Entry>? entries = null;
        string? problem = null;
        // Read away from the window: a slow or network drive must not freeze it.
        await Task.Run(() =>
        {
            try { entries = Read(folder); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { problem = e.Message; }
        });
        if (load != _loads) return;
        _list.ItemsSource = entries;
        _empty.Text = problem is not null ? "This folder could not be read: " + problem : entries!.Count == 0 ? "This folder is empty." : "";
        _empty.Visibility = _empty.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    public static List<Entry> Read(string folder)
    {
        var options = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System };
        var items = new DirectoryInfo(folder).EnumerateFileSystemInfos("*", options)
            .Where(i => !PathUtil.IsIgnored(i.Name))
            .Select(i => new Entry(i.FullName, i.Name, i is DirectoryInfo, i.LastWriteTimeUtc, i is FileInfo f ? f.Length : 0)).ToList();
        return items.Where(i => i.IsFolder).OrderBy(i => i.Name, NaturalComparer.Instance)
            .Concat(items.Where(i => !i.IsFolder).OrderByDescending(i => i.ModifiedUtc)).ToList();
    }

    private void Up()
    {
        if (_folder is not null && Directory.GetParent(_folder) is { } parent) Show(parent.FullName);
    }

    private void Open(Entry item)
    {
        if (item.IsFolder) Show(item.Path);
        else Ui.Open(item.Path);
    }

    private static Entry? Item(object source)
    {
        for (var d = source as DependencyObject; d is not null; d = VisualTreeHelper.GetParent(d))
            if (d is ListBoxItem { DataContext: Entry e }) return e;
        return null;
    }

    private List<string> Picked() => _list.SelectedItems.Cast<Entry>().Select(e => e.Path).ToList();

    /// <summary>Starts dragging the selected items, as a copy, the way File Explorer offers them.</summary>
    private void DragOut(MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || Item(e.OriginalSource) is null) return;
        var moved = e.GetPosition(_list) - _pressed;
        if (Math.Abs(moved.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(moved.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        var paths = Picked();
        if (paths.Count == 0) return;
        var files = new StringCollection();
        files.AddRange(paths.ToArray());
        var data = new DataObject();
        data.SetFileDropList(files);
        DragDrop.DoDragDrop(_list, data, DragDropEffects.Copy);
    }

    private void CopyToClipboard()
    {
        var paths = Picked();
        if (paths.Count == 0) return;
        var files = new StringCollection();
        files.AddRange(paths.ToArray());
        var data = new DataObject();
        data.SetFileDropList(files);
        data.SetData("Preferred DropEffect", new MemoryStream(BitConverter.GetBytes(5))); // copy, never cut
        Clipboard.SetDataObject(data, true);
    }

    private void FillMenu()
    {
        var menu = _list.ContextMenu!;
        menu.Items.Clear();
        var paths = Picked();
        if (paths.Count == 0) return;
        var target = _target();
        Ui.Entry(menu, target is null ? "Copy into the selected folder (select a folder on the map first)"
            : $"Copy into \"{Path.GetFileName(target)}\"", () => _copyHere(paths), "", target is not null);
        Ui.Line(menu);
        if (paths.Count == 1)
        {
            var one = paths[0];
            Ui.Entry(menu, Directory.Exists(one) ? "Open folder here" : "Open", () => Open(_list.SelectedItems.Cast<Entry>().First()));
            Ui.Entry(menu, "Show in Windows Explorer", () => Ui.ShowInExplorer(one));
        }
        Ui.Entry(menu, "Copy", CopyToClipboard, "Ctrl+C");
        Ui.Entry(menu, paths.Count == 1 ? "Copy path" : "Copy paths", () => Ui.Copy(string.Join(Environment.NewLine, paths)));
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHGetKnownFolderPath(in Guid id, uint flags, IntPtr token, out IntPtr path);

    private static string? KnownFolder(Guid id)
    {
        if (!OperatingSystem.IsWindows()) return null;
        if (SHGetKnownFolderPath(id, 0, IntPtr.Zero, out var p) != 0) return null;
        try { return Marshal.PtrToStringUni(p); }
        finally { Marshal.FreeCoTaskMem(p); }
    }
}
