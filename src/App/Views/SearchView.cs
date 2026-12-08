using System.Windows.Input;

namespace ProjectFileTracker.Desktop;

/// <summary>Results of a search through names and notes.</summary>
public sealed class SearchView : DockPanel
{
    private sealed class Row(SearchHit hit)
    {
        public SearchHit Hit { get; } = hit;
        public ImageSource Icon => Icons.For(Hit.Kind ?? new KindInfo(ItemKind.Other, "", Hit.Type switch
        {
            TargetType.Task => "TASK",
            TargetType.Milestone => "GOAL",
            _ => "DATE"
        }));
        public string Name => Hit.Name;
        public double Fade => Hit.Missing ? 0.45 : 1;
        public string Chip => Hit.Missing ? "Missing" : "";
        public Visibility ChipVisibility => Hit.Missing ? Visibility.Visible : Visibility.Collapsed;
        public string Tip => Hit.FullPath ?? Hit.Name;
        public string Project => Hit.ProjectName;
        public string Where => Hit.Where;
        public string Match => Hit.Match;
    }

    private readonly Session _session;
    private readonly Action<SearchHit> _reveal;
    private readonly DataGrid _grid = Ui.EmptyTable();
    private readonly TextBlock _summary = Ui.Text("", true, 15);

    public SearchView(Session session, Action<SearchHit> reveal)
    {
        _session = session;
        _reveal = reveal;
        Margin = new Thickness(14);

        _grid.Columns.Add(new DataGridTemplateColumn
        {
            Header = "Name", CellTemplate = Ui.Template("NameCell"), SortMemberPath = "Name",
            Width = new DataGridLength(2, DataGridLengthUnitType.Star), MinWidth = 200
        });
        var project = Ui.Column("Project", "Project", 180, "CellMuted");
        var where = Ui.Column("Where", "Where", 190, "CellMuted");
        project.MinWidth = where.MinWidth = 110;
        _grid.Columns.Add(project);
        _grid.Columns.Add(where);
        var found = Ui.Column("Found in", "Match", 0, "CellMuted");
        found.CellStyle = new Style(typeof(DataGridCell), Ui.Look(typeof(DataGridCell)))
        {
            Setters = { new Setter(FrameworkElement.ToolTipProperty, new Binding("Match")) }
        };
        _grid.Columns.Add(found);

        var top = new StackPanel { Margin = new Thickness(14, 14, 14, 6) };
        top.Children.Add(_summary);
        top.Children.Add(Ui.Muted("Double-click a result to go to it. Press Esc in the search box to close."));
        var list = new DockPanel();
        Ui.Dock(list, top, System.Windows.Controls.Dock.Top);
        list.Children.Add(_grid);
        Children.Add(Ui.Card(list, 0));

        _grid.MouseDoubleClick += (_, e) =>
        {
            if (Ui.Within<DataGridRow>(e.OriginalSource) is not null) Ui.Try(Reveal);
        };
        _grid.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            Ui.Try(Reveal);
        };
    }

    public void Find(string query, long? projectId)
    {
        var selected = (_grid.SelectedItem as Row)?.Hit;
        var result = _session.Tracker.Search.Search(query, projectId);
        var rows = result.Hits.Select(h => new Row(h)).ToList();
        _grid.ItemsSource = rows;
        _grid.SelectedItem = rows.FirstOrDefault(r => selected is not null && r.Hit.Type == selected.Type && r.Hit.Id == selected.Id);
        _summary.Text = result.More
            ? $"First {rows.Count} results for \"{query}\". Type more to narrow them."
            : $"{rows.Count} result{(rows.Count == 1 ? "" : "s")} for \"{query}\"";
    }

    public void FocusResults()
    {
        if (_grid.Items.Count == 0) return;
        if (_grid.SelectedItem is null) _grid.SelectedIndex = 0;
        _grid.Focus();
    }

    private void Reveal()
    {
        if (_grid.SelectedItem is Row r) _reveal(r.Hit);
    }
}
