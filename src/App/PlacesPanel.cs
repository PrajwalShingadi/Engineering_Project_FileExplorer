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
    /// <param name="Used">For a drive: the share of it in use, 0 to 1; otherwise null.</param>
    public sealed record Place(string Name, string Path, string Sign, string? Detail = null, double? Used = null);

    /// <summary>One file or folder in the list.</summary>
    public sealed record Entry(string Path, string Name, bool IsFolder, DateTime ModifiedUtc, long Size)
    {
        public string Info => IsFolder ? "Folder" : $"{Time.Show(ModifiedUtc)}  ·  {Ui.Size(Size)}";
        public ImageSource Icon => Icons.For(IsFolder ? FileKinds.Folder : FileKinds.Of(Name));
    }

    private readonly StackPanel _places = new();
    private readonly TextBlock _where = new() { FontSize = 12, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _up;
    private readonly ListBox _list = new() { SelectionMode = SelectionMode.Extended, BorderThickness = new Thickness(0), Background = Brushes.Transparent };
    private readonly TextBlock _empty = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(4, 8, 4, 0) };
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
        Margin = new Thickness(12, 14, 10, 10);
        _empty.Foreground = Ui.Colour("Muted");

        var title = Ui.Text("Places", true, 14);
        title.Margin = new Thickness(0, 0, 0, 2);
        var hint = Ui.Muted("Drag a file onto a folder of the map to copy it there.", 11);
        hint.TextWrapping = TextWrapping.Wrap;
        hint.Margin = new Thickness(0, 0, 0, 8);
        var top = new StackPanel();
        top.Children.Add(title);
        top.Children.Add(hint);
        top.Children.Add(_places);
        Dock(this, top, System.Windows.Controls.Dock.Top);

        _up = Ui.Button("↑", Up, "Quiet");
        _up.ToolTip = "Up one folder";
        _up.MinWidth = 30;
        _up.Margin = new Thickness(0, 0, 6, 0);
        var bar = new DockPanel { Margin = new Thickness(0, 10, 0, 4) };
        Dock(bar, _up, System.Windows.Controls.Dock.Left);
        bar.Children.Add(_where);
        Dock(this, bar, System.Windows.Controls.Dock.Top);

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

    private static DataTemplate Template()
    {
        var name = new FrameworkElementFactory(typeof(TextBlock));
        name.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding(nameof(Entry.Name)));
        name.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
        name.SetValue(TextBlock.FontSizeProperty, 12.5);
        var info = new FrameworkElementFactory(typeof(TextBlock));
        info.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding(nameof(Entry.Info)));
        info.SetValue(TextBlock.FontSizeProperty, 10.5);
        info.SetValue(TextBlock.ForegroundProperty, Ui.Colour("Faint"));
        var icon = new FrameworkElementFactory(typeof(Image));
        icon.SetBinding(Image.SourceProperty, new System.Windows.Data.Binding(nameof(Entry.Icon)));
        icon.SetValue(WidthProperty, 18.0);
        icon.SetValue(HeightProperty, 20.0);
        icon.SetValue(MarginProperty, new Thickness(0, 1, 8, 0));
        icon.SetValue(VerticalAlignmentProperty, VerticalAlignment.Top);
        var words = new FrameworkElementFactory(typeof(StackPanel));
        words.AppendChild(name);
        words.AppendChild(info);
        var row = new FrameworkElementFactory(typeof(DockPanel));
        row.SetValue(MarginProperty, new Thickness(0, 2, 0, 2));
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
        Add("Desktop", Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "▭");
        Add("Downloads", KnownFolder(new Guid("374DE290-123F-4565-9164-39C4925E467B")), "↓");
        Add("Documents", Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "▤");
        Add("Pictures", Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "▨");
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
            list.Add(new Place($"{label} ({letter})", drive.RootDirectory.FullName, "◫", detail, used));
        }
        return list;
    }

    private Button PlaceButton(Place place)
    {
        var content = new DockPanel { HorizontalAlignment = HorizontalAlignment.Stretch };
        var sign = new TextBlock { Text = place.Sign, Width = 20, Foreground = Ui.Colour("Accent"), FontSize = 13, VerticalAlignment = VerticalAlignment.Top };
        Dock(content, sign, System.Windows.Controls.Dock.Left);
        var words = new StackPanel();
        words.Children.Add(new TextBlock { Text = place.Name, TextTrimming = TextTrimming.CharacterEllipsis });
        if (place.Used is { } used)
        {
            // How full the drive is, as File Explorer shows it; red when nearly full.
            var bar = new Grid { Height = 5, Margin = new Thickness(0, 3, 0, 2) };
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Clamp(used, 0, 1), GridUnitType.Star) });
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1 - Math.Clamp(used, 0, 1), GridUnitType.Star) });
            bar.Children.Add(new Border { Background = Ui.Colour("LineSoft"), CornerRadius = new CornerRadius(2) });
            Grid.SetColumnSpan(bar.Children[0], 2);
            var fill = new Border { Background = used > 0.9 ? new SolidColorBrush(Color.FromRgb(0xDC, 0x26, 0x26)) : Ui.Colour("Accent"), CornerRadius = new CornerRadius(2) };
            bar.Children.Add(fill);
            words.Children.Add(bar);
        }
        if (place.Detail is not null) words.Children.Add(Ui.Muted(place.Detail, 11));
        content.Children.Add(words);
        var button = Ui.Button("", () => Show(place.Path), "Quiet");
        button.Content = content;
        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        button.HorizontalAlignment = HorizontalAlignment.Stretch;
        button.Margin = new Thickness(-8, 0, 0, 2);
        button.Padding = new Thickness(8, 3, 8, 3);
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
            b.Background = b == best ? Ui.Colour("AccentSoft") : Brushes.Transparent;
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
