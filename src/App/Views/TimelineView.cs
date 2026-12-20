using System.Text.RegularExpressions;

namespace ProjectFileTracker.Desktop;

/// <summary>
/// What happened, newest first: of the selected project, or with All projects in the box, of every project and of
/// general tasks. The history of one item is shown wherever it belongs.
/// </summary>
public sealed class TimelineView : DockPanel, IProjectView, IAllProjects
{
    private sealed record Row(long Id, string Time, string Label, string Kind, string Project, string Item, string Summary, string Details);

    private readonly Session _session;
    private readonly ComboBox _kind = new() { Width = 180, Margin = new Thickness(0, 0, 8, 8) };
    private readonly DatePicker _from = new() { Width = 130, Margin = new Thickness(0, 0, 8, 8) };
    private readonly DatePicker _to = new() { Width = 130, Margin = new Thickness(0, 0, 8, 8) };
    private readonly TextBox _search = new() { Width = 170, Margin = new Thickness(0, 0, 8, 8) };
    private readonly TextBlock _itemText = new() { Margin = new Thickness(6, 7, 0, 8), FontWeight = FontWeights.SemiBold };
    private readonly DataGrid _grid = Ui.Table(("Time", "Time", 136), ("Time label", "Label", 96), ("Kind", "Kind", 130),
        ("Project", "Project", 130), ("Item", "Item", 200), ("Summary", "Summary", 0));
    private readonly TextBox _detail = Ui.ReadOnly();
    private (TargetType Type, long Id, string Name)? _item;
    private Project? _project;
    private bool _everything;
    private bool _loading;

    public TimelineView(Session session)
    {
        _session = session;
        Margin = new Thickness(14);
        _kind.Items.Add(new Choice<EventKind?>(null, "All kinds"));
        foreach (var k in Enum.GetValues<EventKind>()) _kind.Items.Add(new Choice<EventKind?>(k, Words(k)));
        _kind.SelectedIndex = 0;
        Ui.Dock(this, Ui.Bar(_kind, Label("From"), _from, Label("To"), _to, Label("Search"), _search,
            Ui.Button("Clear filters", Clear, "Quiet"), _itemText), System.Windows.Controls.Dock.Top);
        _detail.Margin = new Thickness(0);
        var detail = Ui.Card(_detail, 12);
        detail.Height = 118;
        detail.Margin = new Thickness(0, 12, 0, 0);
        Ui.Dock(this, detail, System.Windows.Controls.Dock.Bottom);
        Children.Add(Ui.Card(_grid, 8));

        _kind.SelectionChanged += (_, _) => Again();
        _from.SelectedDateChanged += (_, _) => Again();
        _to.SelectedDateChanged += (_, _) => Again();
        _search.TextChanged += (_, _) => Again();
        _grid.SelectionChanged += (_, _) =>
            _detail.Text = _grid.SelectedItem is Row r ? $"{r.Label} {r.Time}\n{r.Item}: {r.Summary}\n{r.Details}" : "";
    }

    private static TextBlock Label(string text) => new() { Text = text, Margin = new Thickness(0, 0, 6, 8), VerticalAlignment = VerticalAlignment.Center };

    private static string Words(EventKind kind)
    {
        var spaced = Regex.Replace(kind.ToString(), "(?<=[a-z])(?=[A-Z])", " ").ToLowerInvariant();
        return char.ToUpperInvariant(spaced[0]) + spaced[1..];
    }

    private void Again()
    {
        if (_loading) return;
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
        var selected = (_grid.SelectedItem as Row)?.Id;
        _itemText.Text = _item is { } i ? "Showing only: " + i.Name : "";
        // One item's history is found wherever it is: a general task has no project.
        var everything = _everything || _item is not null;
        var names = t.Projects.List().ToDictionary(p => p.Id, p => p.Name);
        var rows = t.Timeline.List(_project?.Id, _item?.Type, _item?.Id, (_kind.SelectedItem as Choice<EventKind?>)?.Value,
                Ui.Date(_from), Ui.Date(_to), _search.Text, everything)
            .Select(e => new Row(e.Id, e.TimeText, e.LabelText, Words(e.Kind),
                e.ProjectId is { } p ? names.GetValueOrDefault(p, "Removed project") : "General", e.ItemName, e.Summary, e.Details)).ToList();
        _grid.Columns[3].Visibility = _everything ? Visibility.Visible : Visibility.Collapsed;
        _grid.ItemsSource = rows;
        _grid.SelectedItem = rows.FirstOrDefault(r => r.Id == selected);
    }
}
