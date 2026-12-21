namespace ProjectFileTracker.Desktop;

/// <summary>Tick the template folders to create. Unticked folders, and the files in them, are left out.</summary>
public sealed class TemplateFoldersDialog : Window
{
    private readonly TemplatePlan _plan;
    private readonly FolderSelection _selection;
    private readonly Dictionary<string, CheckBox> _boxes = new(PathUtil.Comparer);
    private readonly List<TreeViewItem> _items = new();
    private readonly TextBlock _count = PanelParts.Label("", 12.5, "Muted");
    private readonly CheckBox _remember = new() { Content = "Use this choice for future projects too", Margin = new Thickness(0, 4, 0, 4) };

    public List<string> Skipped => _selection.Skipped();
    public bool Remember => _remember.IsChecked == true;

    public TemplateFoldersDialog(TemplatePlan plan, IEnumerable<string> skip, Window? owner, bool offerRemember)
    {
        _plan = plan;
        _selection = new FolderSelection(plan, skip);
        Ui.Dress(this);
        Title = "Template folders";
        Width = DialogFrame.Outer(660);
        Height = Math.Min(DialogFrame.Outer(720), SystemParameters.WorkArea.Height);
        MinWidth = 460;
        MinHeight = 420;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Owner = owner;

        var panel = new DockPanel();
        var intro = Ui.Muted("Untick the folders you do not need. Folders marked (mail) are always created.", 12.5);
        intro.Margin = new Thickness(0, 0, 0, 14);
        Ui.Dock(panel, intro, Dock.Top);
        var tools = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        foreach (var (text, act) in new (string, Action)[]
                 {
                     ("Tick all", () => SetAll(true)), ("Untick all", () => SetAll(false)),
                     ("Expand all", () => Expand(true)), ("Collapse all", () => Expand(false))
                 })
            tools.Children.Add(Ui.Button(text, act));
        Ui.Dock(panel, tools, Dock.Top);

        var ok = new Button { Content = "OK", IsDefault = true, Style = Ui.Look("Primary"), MinWidth = 96 };
        ok.Click += (_, _) => DialogResult = true;
        var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 88 };
        var bottom = new StackPanel { Margin = new Thickness(0, 14, 0, 0) };
        _count.Margin = new Thickness(0, 0, 0, 4);
        bottom.Children.Add(_count);
        if (offerRemember) bottom.Children.Add(_remember);
        bottom.Children.Add(DialogFrame.Buttons(ok, cancel));
        Ui.Dock(panel, bottom, Dock.Bottom);

        panel.Children.Add(PanelParts.Inset(Tree(), new Thickness(10, 8, 10, 8)));
        DialogFrame.Apply(this, panel, true);
        UpdateTicks();
    }

    private TreeView Tree()
    {
        var tree = new TreeView { Background = Brushes.Transparent, BorderThickness = new Thickness(0) };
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
