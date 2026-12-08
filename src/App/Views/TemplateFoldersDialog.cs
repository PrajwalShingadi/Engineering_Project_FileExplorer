namespace ProjectFileTracker.Desktop;

/// <summary>Tick the template folders to create. Unticked folders, and the files in them, are left out.</summary>
public sealed class TemplateFoldersDialog : Window
{
    private readonly TemplatePlan _plan;
    private readonly FolderSelection _selection;
    private readonly Dictionary<string, CheckBox> _boxes = new(PathUtil.Comparer);
    private readonly List<TreeViewItem> _items = new();
    private readonly TextBlock _count = Ui.Text();
    private readonly CheckBox _remember = new() { Content = "Use this choice for future projects too", Margin = new Thickness(0, 4, 0, 4) };

    public List<string> Skipped => _selection.Skipped();
    public bool Remember => _remember.IsChecked == true;

    public TemplateFoldersDialog(TemplatePlan plan, IEnumerable<string> skip, Window? owner, bool offerRemember)
    {
        _plan = plan;
        _selection = new FolderSelection(plan, skip);
        Ui.Dress(this);
        Title = "Template folders";
        Width = 660;
        Height = Math.Min(720, SystemParameters.WorkArea.Height);
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Owner = owner;

        var panel = new DockPanel { Margin = new Thickness(18) };
        Ui.Dock(panel, Ui.Text("Untick the folders you do not need. Folders marked (mail) are always created."), Dock.Top);
        Ui.Dock(panel, Ui.Bar(
            Ui.Button("Tick all", () => SetAll(true)),
            Ui.Button("Untick all", () => SetAll(false)),
            Ui.Button("Expand all", () => Expand(true)),
            Ui.Button("Collapse all", () => Expand(false))), Dock.Top);

        var ok = new Button { Content = "OK", IsDefault = true, Style = Ui.Look("Primary"), MinWidth = 96, Margin = new Thickness(0, 0, 8, 0) };
        ok.Click += (_, _) => DialogResult = true;
        var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 88 };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        var bottom = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        bottom.Children.Add(_count);
        if (offerRemember) bottom.Children.Add(_remember);
        bottom.Children.Add(buttons);
        Ui.Dock(panel, bottom, Dock.Bottom);

        panel.Children.Add(Ui.Card(Tree(), 10));
        Content = panel;
        UpdateTicks();
    }

    private TreeView Tree()
    {
        var tree = new TreeView();
        var nodes = new Dictionary<string, TreeViewItem>(PathUtil.Comparer);
        var mail = _plan.MailFolder();
        foreach (var folder in _plan.Folders) // parents come first
        {
            var label = Path.GetFileName(folder);
            if (mail is not null && PathUtil.Same(folder, mail)) label += "  (mail)";
            var box = new CheckBox { Content = new TextBlock { Text = label }, IsEnabled = !_selection.IsLocked(folder) };
            box.Click += (_, _) =>
            {
                _selection.Set(folder, box.IsChecked == true);
                UpdateTicks();
            };
            var item = new TreeViewItem { Header = box };
            _boxes[folder] = box;
            _items.Add(item);
            nodes[folder] = item;
            if (nodes.TryGetValue(PathUtil.Parent(folder), out var parent)) parent.Items.Add(item);
            else tree.Items.Add(item);
        }
        // Open the branches where something has been switched off, so the choice is visible.
        foreach (var skipped in _selection.Skipped())
            for (var p = PathUtil.Parent(skipped); p.Length > 0; p = PathUtil.Parent(p))
                if (nodes.TryGetValue(p, out var item)) item.IsExpanded = true;
        return tree;
    }

    private void UpdateTicks()
    {
        foreach (var (folder, box) in _boxes) box.IsChecked = _selection.IsOn(folder);
        _count.Text = $"{_selection.CountOn} of {_plan.Folders.Count} folders will be created.";
    }

    private void SetAll(bool on)
    {
        foreach (var folder in _plan.Folders.Where(f => PathUtil.Parent(f).Length == 0)) _selection.Set(folder, on);
        UpdateTicks();
    }

    private void Expand(bool open)
    {
        foreach (var item in _items) item.IsExpanded = open;
    }
}
