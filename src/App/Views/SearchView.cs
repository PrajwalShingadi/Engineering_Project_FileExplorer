using System.Windows.Input;

namespace ProjectFileTracker.Desktop;

/// <summary>Results of a search through names and notes.</summary>
public sealed class SearchView : DockPanel
{
    private sealed class Row(SearchHit hit, string code, Brush hue)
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
        public string Code => code;
        public Brush Hue => hue;
        public string Where => Hit.Where;
        public string Match => Hit.Match;
    }

    private readonly Session _session;
    private readonly Action<SearchHit> _reveal;
    private readonly DataGrid _grid = Ui.EmptyTable();
    private readonly TextBlock _summary = PanelParts.Title("");
    private readonly ContentControl _count = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };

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
        _grid.Columns.Add(new DataGridTemplateColumn
        {
            Header = "Project", CellTemplate = ProjectCell(), SortMemberPath = "Project", Width = new DataGridLength(190), MinWidth = 120
        });
        // Where an item lives is a path, so it is in mono.
        var where = Ui.Column("Where", "Where", 200, "CellMuted");
        where.MinWidth = 110;
        where.ElementStyle = new Style(typeof(TextBlock), Ui.Look("CellMuted"))
        {
            Setters = { new Setter(TextBlock.FontFamilyProperty, Ui.Font("MonoFont")), new Setter(TextBlock.FontSizeProperty, 11.5) }
        };
        _grid.Columns.Add(where);
        var found = Ui.Column("Found in", "Match", 0, "CellMuted");
        found.CellStyle = new Style(typeof(DataGridCell), Ui.Look(typeof(DataGridCell)))
        {
            Setters = { new Setter(FrameworkElement.ToolTipProperty, new Binding("Match")) }
        };
        _grid.Columns.Add(found);
        _grid.Background = Brushes.Transparent;
        _grid.BorderThickness = new Thickness(0);

        var hint = PanelParts.Label("Double-click a result to go to it. Press Esc in the search box to close.", 12, "Faint");
        hint.Margin = new Thickness(0, 6, 0, 0);
        var top = new StackPanel { Margin = new Thickness(22, 18, 22, 12) };
        top.Children.Add(PanelParts.Head(_summary, new UIElement[] { _count }));
        top.Children.Add(hint);
        var list = new DockPanel();
        Ui.Dock(list, top, System.Windows.Controls.Dock.Top);
        Ui.Dock(list, PanelParts.Hairline(), System.Windows.Controls.Dock.Top);
        _grid.Margin = new Thickness(10, 4, 10, 10);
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

    /// <summary>The project of a result: its hue and code, then its name.</summary>
    private static DataTemplate ProjectCell()
    {
        var panel = new FrameworkElementFactory(typeof(DockPanel));
        panel.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        panel.SetBinding(FrameworkElement.ToolTipProperty, new Binding("Project"));
        var swatch = new FrameworkElementFactory(typeof(SquircleBorder));
        swatch.SetValue(FrameworkElement.WidthProperty, 9.0);
        swatch.SetValue(FrameworkElement.HeightProperty, 9.0);
        swatch.SetValue(SquircleBorder.CornerRadiusProperty, new CornerRadius(3.3));
        swatch.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        swatch.SetBinding(SquircleBorder.BackgroundProperty, new Binding("Hue"));
        swatch.SetValue(DockPanel.DockProperty, System.Windows.Controls.Dock.Left);
        panel.AppendChild(swatch);
        var code = new FrameworkElementFactory(typeof(TextBlock));
        code.SetBinding(TextBlock.TextProperty, new Binding("Code"));
        code.SetValue(TextBlock.FontFamilyProperty, Ui.Font("MonoFont"));
        code.SetValue(TextBlock.FontSizeProperty, 11.5);
        code.SetValue(TextBlock.FontWeightProperty, FontWeights.Medium);
        code.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        code.SetValue(FrameworkElement.MarginProperty, new Thickness(6, 0, 8, 0));
        code.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        code.SetValue(DockPanel.DockProperty, System.Windows.Controls.Dock.Left);
        panel.AppendChild(code);
        var name = new FrameworkElementFactory(typeof(TextBlock));
        name.SetBinding(TextBlock.TextProperty, new Binding("Project"));
        name.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        name.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
        name.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        panel.AppendChild(name);
        return new DataTemplate { VisualTree = panel };
    }

    public void Find(string query, long? projectId)
    {
        var selected = (_grid.SelectedItem as Row)?.Hit;
        var result = _session.Tracker.Search.Search(query, projectId);
        var projects = PanelParts.Projects(_session.Tracker);
        var rows = result.Hits.Select(h => projects.TryGetValue(h.ProjectId, out var p)
            ? new Row(h, p.Code, Ui.Colour(p.Hue)) : new Row(h, "–", Ui.Colour("Faint"))).ToList();
        _grid.ItemsSource = rows;
        _grid.SelectedItem = rows.FirstOrDefault(r => selected is not null && r.Hit.Type == selected.Type && r.Hit.Id == selected.Id);
        _summary.Text = result.More
            ? $"First {rows.Count} results for \"{query}\""
            : $"{rows.Count} result{(rows.Count == 1 ? "" : "s")} for \"{query}\"";
        _count.Content = result.More ? PanelParts.Chip("Type more to narrow them", "WarnInk", "Soon") : null;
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
