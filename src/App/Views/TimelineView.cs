using System.Text.RegularExpressions;
using System.Windows.Input;

namespace ProjectFileTracker.Desktop;

/// <summary>
/// What happened, newest first: of the selected project, or with All projects in the box, of every project and of
/// general tasks. The history of one item is shown wherever it belongs. Each entry is a node on a line, as in the
/// Overview's "Latest" card: a squircle with the icon of its kind, the newest filled. A change the app only noticed
/// says "Detected at", never when it happened.
/// </summary>
public sealed class TimelineView : DockPanel, IProjectView, IAllProjects
{
    private const int Page = 150;
    private const double NodeSize = 31, RowTop = 9;

    private readonly Session _session;
    private readonly ComboBox _kind = DialogFrame.Tall(new ComboBox { Width = 190, Margin = new Thickness(0, 0, 8, 8) });
    private readonly DatePicker _from = DialogFrame.Tall(new DatePicker { Width = 138, Margin = new Thickness(0, 0, 8, 8) });
    private readonly DatePicker _to = DialogFrame.Tall(new DatePicker { Width = 138, Margin = new Thickness(0, 0, 12, 8) });
    private readonly TextBox _search = DialogFrame.Tall(new TextBox());
    private readonly TextBlock _itemText = PanelParts.Label("", 12, "Ink", 500);
    private readonly SquircleBorder _itemChip;
    private readonly TextBlock _count = PanelParts.Mono("", 11.5, "Faint");
    private readonly StackPanel _list = new() { Margin = new Thickness(12, 4, 16, 12) };
    private readonly ScrollViewer _scroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = true, FocusVisualStyle = null };
    private readonly Button _more;
    private readonly UIElement _listCard;
    private readonly FrameworkElement _detailCard;

    // The entry chosen, on the side.
    private readonly ContentControl _detailKind = new();
    private readonly TextBlock _detailTitle = PanelParts.Label("", 15, "Ink", 600);
    private readonly Grid _facts = new() { Margin = new Thickness(0, 12, 0, 0) };
    private readonly TextBox _detail = Ui.ReadOnly();
    private readonly TextBlock _detailEmpty = PanelParts.Label("Click an entry to see all it says.", 12.5, "Muted");

    private (TargetType Type, long Id, string Name)? _item;
    private Project? _project;
    private bool _everything;
    private bool _loading;
    private int _shown = Page;
    private long? _selected;
    private List<TimelineEntry> _entries = new();
    private Dictionary<long, (string Name, string Code, string Hue)> _projects = new();
    private readonly Dictionary<long, HoverSquircle> _rows = new();

    public TimelineView(Session session)
    {
        _session = session;
        Margin = new Thickness(14);
        _kind.Items.Add(new Choice<EventKind?>(null, "All kinds"));
        foreach (var k in Enum.GetValues<EventKind>()) _kind.Items.Add(new Choice<EventKind?>(k, Words(k)));
        _kind.SelectedIndex = 0;

        // The filters: kind, dates, words; and, when one item's history is shown, which item.
        var search = Ui.Hinted(_search, "Search");
        search.Width = 190;
        search.Margin = new Thickness(0, 0, 8, 8);
        var clear = Ui.Button("Clear filters", Clear, "Quiet");
        clear.Margin = new Thickness(0, 0, 8, 8);
        clear.VerticalAlignment = VerticalAlignment.Center;
        _itemChip = new SquircleBorder
        {
            Capsule = true, Background = Ui.Colour("Sunk"), BorderBrush = Ui.Colour("Line"), BorderThickness = 1, Padding = new Thickness(12, 5, 12, 6),
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 8), Visibility = Visibility.Collapsed, Child = _itemText
        };
        var filters = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        foreach (var e in new UIElement[] { _kind, Label("From"), _from, Label("To"), _to, search, clear, _itemChip }) filters.Children.Add(e);
        Ui.Dock(this, filters, System.Windows.Controls.Dock.Top);

        // The line of entries.
        _more = Ui.Button("Show more", () => { _shown += Page; Show(); });
        _more.HorizontalAlignment = HorizontalAlignment.Left;
        _more.Margin = new Thickness(NodeSize + 26, 10, 0, 4);
        var inner = new StackPanel();
        inner.Children.Add(_list);
        inner.Children.Add(_more);
        _scroll.Content = inner;
        var head = PanelParts.Head(PanelParts.Title("Timeline"), right: new UIElement[] { _count });
        head.Margin = new Thickness(22, 18, 22, 8);
        var body = new DockPanel();
        Ui.Dock(body, head, System.Windows.Controls.Dock.Top);
        body.Children.Add(_scroll);
        _listCard = Ui.Card(body, 0);

        // The chosen entry: its kind, the item, when, and everything it says.
        _detailTitle.TextWrapping = TextWrapping.Wrap;
        _detailTitle.TextTrimming = TextTrimming.None;
        _detailTitle.Margin = new Thickness(0, 10, 0, 0);
        _detailEmpty.TextWrapping = TextWrapping.Wrap;
        _facts.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) });
        _facts.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _detail.Margin = new Thickness(0, 12, 0, 0);
        _detail.FontSize = 12.5;
        _detail.MaxHeight = 400;
        var about = new StackPanel();
        about.Children.Add(PanelParts.Head(PanelParts.Title("Entry")));
        about.Children.Add(_detailEmpty);
        about.Children.Add(_detailKind);
        about.Children.Add(_detailTitle);
        about.Children.Add(_facts);
        about.Children.Add(_detail);
        _detailCard = (FrameworkElement)Ui.Card(new ScrollViewer { Content = about, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false }, 22);
        Ui.Dock(this, _detailCard, System.Windows.Controls.Dock.Right);
        Children.Add(_listCard);
        Fit(true);
        // Wide: the entry sits on the right. Narrow: under the line.
        SizeChanged += (_, e) => { if (e.WidthChanged) Fit(e.NewSize.Width >= 920); };

        _kind.SelectionChanged += (_, _) => Again();
        _from.SelectedDateChanged += (_, _) => Again();
        _to.SelectedDateChanged += (_, _) => Again();
        _search.TextChanged += (_, _) => Again();
        _scroll.PreviewKeyDown += (_, e) =>
        {
            if (e.Key is not (Key.Up or Key.Down)) return;
            e.Handled = true;
            Ui.Try(() => Step(e.Key == Key.Down ? 1 : -1));
        };
        ShowDetail(null);
    }

    private void Fit(bool wide)
    {
        DockPanel.SetDock(_detailCard, wide ? System.Windows.Controls.Dock.Right : System.Windows.Controls.Dock.Bottom);
        _detailCard.Width = wide ? 340 : double.NaN;
        _detailCard.Height = wide ? double.NaN : 190;
        _detailCard.Margin = wide ? new Thickness(14, 0, 0, 0) : new Thickness(0, 14, 0, 0);
    }

    private static TextBlock Label(string text)
    {
        var t = PanelParts.Label(text, 12.5, "Muted");
        t.Margin = new Thickness(2, 0, 8, 8);
        return t;
    }

    private static string Words(EventKind kind)
    {
        var spaced = Regex.Replace(kind.ToString(), "(?<=[a-z])(?=[A-Z])", " ").ToLowerInvariant();
        return char.ToUpperInvariant(spaced[0]) + spaced[1..];
    }

    /// <summary>The icon of a kind of entry, from the Windows icon font.</summary>
    private static string Icon(EventKind kind) => kind switch
    {
        EventKind.ProjectCreated => "\uE710",
        EventKind.ProjectRemoved => "\uE738",
        EventKind.ProjectFolderLocated => "\uE707",
        EventKind.FolderAdded or EventKind.FolderRenamed or EventKind.FolderMoved or EventKind.FolderMissing or EventKind.FolderFound => "\uE8B7",
        EventKind.FileAdded or EventKind.FileRenamed or EventKind.FileMoved or EventKind.FileModified or EventKind.FileMissing or EventKind.FileFound => "\uE8A5",
        EventKind.MatchPrompted or EventKind.MatchConfirmed or EventKind.MatchRejected => "\uE71B",
        EventKind.NoteAdded or EventKind.NoteCorrected => "\uE70B",
        EventKind.SectionAdded or EventKind.EmailAdded or EventKind.EmailUpdated or EventKind.MailFolderChosen => "\uE715",
        EventKind.TaskCompleted => "\uE73E",
        EventKind.TaskStarted => "\uE768",
        EventKind.TaskDeleted or EventKind.TimeDeleted => "\uE74D",
        EventKind.TaskCreated or EventKind.TaskEdited => "\uE73A",
        EventKind.TimeLogged => "\uE823",
        EventKind.MilestoneAdded or EventKind.MilestoneEdited or EventKind.MilestoneReached => "\uE7C1",
        EventKind.DateEntered or EventKind.DateCorrected => "\uE787",
        _ => "\uE7BA"
    };

    private void Again()
    {
        if (_loading) return;
        _shown = Page;
        if (_everything) Ui.Try(ReloadAll);
        else if (_project is not null) Ui.Try(() => Reload(_project));
    }

    private void Clear()
    {
        _loading = true;
        _item = null;
        _kind.SelectedIndex = 0;
        _from.SelectedDate = _to.SelectedDate = null;
        _search.Text = "";
        _loading = false;
        Again();
    }

    public void ShowItem(TargetType type, long id, string name)
    {
        _item = (type, id, name);
        Again();
    }

    public void Reload(Project project)
    {
        if (_everything || (_project is not null && _project.Id != project.Id)) _item = null;
        _everything = false;
        _project = project;
        Show();
    }

    public void ReloadAll()
    {
        if (!_everything) _item = null;
        _everything = true;
        Show();
    }

    private void Show()
    {
        var t = _session.Tracker;
        _itemText.Text = _item is { } i ? "Showing only: " + i.Name : "";
        _itemChip.Visibility = _item is null ? Visibility.Collapsed : Visibility.Visible;
        // One item's history is found wherever it is: a general task has no project.
        var everything = _everything || _item is not null;
        _projects = PanelParts.Projects(t);
        _entries = t.Timeline.List(_project?.Id, _item?.Type, _item?.Id, (_kind.SelectedItem as Choice<EventKind?>)?.Value,
            Ui.Date(_from), Ui.Date(_to), _search.Text, everything);
        if (_entries.All(e => e.Id != _selected)) _selected = null;
        _count.Text = Glance.Count(_entries.Count, "entry", "entries") + "  ·  newest first";

        _list.Children.Clear();
        _rows.Clear();
        var shown = _entries.Take(_shown).ToList();
        for (var k = 0; k < shown.Count; k++) _list.Children.Add(Entry(shown[k], k == 0, k == shown.Count - 1));
        if (shown.Count == 0)
            _list.Children.Add(PanelParts.Empty("\uE81C", _item is null && _kind.SelectedIndex <= 0 && _from.SelectedDate is null && _to.SelectedDate is null && _search.Text.Length == 0
                ? "Nothing on the timeline yet. What you and the app record shows here, newest first."
                : "No entries match the filters. Clear them to see everything."));
        var left = _entries.Count - shown.Count;
        _more.Visibility = left > 0 ? Visibility.Visible : Visibility.Collapsed;
        _more.Content = $"Show {Math.Min(left, Page)} more of {left}";
        ShowDetail(_entries.FirstOrDefault(e => e.Id == _selected));
    }

    /// <summary>
    /// One entry: its node on the line, what kind it is and when, the item, and the first line of what it says.
    /// The line runs through every row, from the middle of the first node to the middle of the last.
    /// </summary>
    private HoverSquircle Entry(TimelineEntry e, bool newest, bool last)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(NodeSize) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var line = new Border { Width = 1, Background = Ui.Colour("Line"), HorizontalAlignment = HorizontalAlignment.Center, SnapsToDevicePixels = true };
        if (newest && last) line.Visibility = Visibility.Collapsed;
        else if (newest) line.Margin = new Thickness(0, RowTop + NodeSize / 2, 0, 0);
        else if (last)
        {
            line.VerticalAlignment = VerticalAlignment.Top;
            line.Height = RowTop + NodeSize / 2;
        }
        grid.Children.Add(line);
        var node = PanelParts.Node(Icon(e.Kind), newest, NodeSize);
        node.Margin = new Thickness(0, RowTop, 0, 0);
        node.ToolTip = Words(e.Kind);
        grid.Children.Add(node);

        // What kind and when, on one line: the kind on the left, the time on the right.
        var when = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
        when.Inlines.Add(new System.Windows.Documents.Run(e.LabelText + "  ") { Foreground = Ui.Colour("Faint"), FontSize = 11.5 });
        when.Inlines.Add(new System.Windows.Documents.Run(e.TimeText) { Foreground = Ui.Colour("Faint"), FontSize = 11.5, FontFamily = Ui.Font("MonoFont") });
        var top = new DockPanel();
        DockPanel.SetDock(when, System.Windows.Controls.Dock.Right);
        top.Children.Add(when);
        if (_everything)
        {
            var tag = PanelParts.TagFor(_projects, e.ProjectId);
            tag.Margin = new Thickness(0, 0, 10, 0);
            DockPanel.SetDock(tag, System.Windows.Controls.Dock.Left);
            top.Children.Add(tag);
        }
        top.Children.Add(PanelParts.Label(Words(e.Kind), 12.5, "Faint"));

        var words = new StackPanel { Margin = new Thickness(14, RowTop - 1, 4, RowTop + 3) };
        words.Children.Add(top);
        var title = PanelParts.Label(e.ItemName.Length > 0 ? e.ItemName : Words(e.Kind), 13.5, "Ink", 500);
        title.Margin = new Thickness(0, 2, 0, 0);
        words.Children.Add(title);
        if (e.Summary.Length > 0 && e.Summary != e.ItemName)
        {
            var summary = PanelParts.Label(e.Summary, 12.5, "Muted");
            summary.Margin = new Thickness(0, 2, 0, 0);
            words.Children.Add(summary);
        }
        Grid.SetColumn(words, 1);
        grid.Children.Add(words);

        var id = e.Id;
        var row = PanelParts.Hover(grid, () => Choose(id), null, 14, id == _selected ? "Chosen" : "");
        row.Padding = new Thickness(10, 0, 10, 0);
        _rows[id] = row;
        return row;
    }

    private void Choose(long id)
    {
        if (_selected is { } old && _rows.TryGetValue(old, out var before)) Light(before, false);
        _selected = id;
        if (_rows.TryGetValue(id, out var row))
        {
            Light(row, true);
            row.BringIntoView();
        }
        _scroll.Focus();
        ShowDetail(_entries.FirstOrDefault(e => e.Id == id));
    }

    private static void Light(HoverSquircle row, bool chosen) => row.Rest = chosen ? "Chosen" : "";

    /// <summary>Up and down move the choice along the line.</summary>
    private void Step(int by)
    {
        var shown = _entries.Take(_shown).ToList();
        if (shown.Count == 0) return;
        var at = shown.FindIndex(e => e.Id == _selected);
        var next = at < 0 ? 0 : Math.Clamp(at + by, 0, shown.Count - 1);
        Choose(shown[next].Id);
    }

    private void ShowDetail(TimelineEntry? e)
    {
        _facts.Children.Clear();
        _facts.RowDefinitions.Clear();
        var none = e is null;
        _detailEmpty.Visibility = none ? Visibility.Visible : Visibility.Collapsed;
        foreach (var part in new UIElement[] { _detailKind, _detailTitle, _facts, _detail })
            part.Visibility = none ? Visibility.Collapsed : Visibility.Visible;
        if (e is null) { _detail.Text = ""; return; }

        var kind = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) };
        var node = PanelParts.Node(Icon(e.Kind), false, 26);
        node.Margin = new Thickness(0, 0, 10, 0);
        kind.Children.Add(node);
        kind.Children.Add(PanelParts.Label(Words(e.Kind), 12.5, "Muted", 500));
        _detailKind.Content = kind;
        _detailTitle.Text = e.ItemName.Length > 0 ? e.ItemName : Words(e.Kind);
        Fact(e.LabelText, PanelParts.Mono(e.TimeText, 12, "Ink"));
        if (e.TimeLabel != TimeLabel.RecordedAt) Fact("Recorded at", PanelParts.Mono(Time.Show(e.RecordedAtUtc), 12, "Muted"));
        if (_everything || _item is not null)
        {
            var project = new StackPanel { Orientation = Orientation.Horizontal };
            project.Children.Add(PanelParts.TagFor(_projects, e.ProjectId));
            var name = e.ProjectId is { } p ? _projects.TryGetValue(p, out var found) ? found.Name : "Removed project" : "General";
            var words = PanelParts.Label(name, 12.5, "Ink");
            words.Margin = new Thickness(8, 0, 0, 0);
            project.Children.Add(words);
            Fact("Project", project);
        }
        _detail.Text = e.Summary + (e.Details.Length > 0 ? (e.Summary.Length > 0 ? "\n\n" : "") + e.Details : "");
        _detail.Visibility = _detail.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Fact(string name, FrameworkElement value)
    {
        var row = _facts.RowDefinitions.Count;
        _facts.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var label = PanelParts.Label(name, 12, "Faint");
        label.Margin = new Thickness(0, 4, 8, 4);
        value.Margin = new Thickness(0, 4, 0, 4);
        value.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetRow(label, row);
        Grid.SetRow(value, row);
        Grid.SetColumn(value, 1);
        _facts.Children.Add(label);
        _facts.Children.Add(value);
    }
}
