using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace ProjectFileTracker.Desktop;

/// <summary>
/// The first card on every tab. It says which project is shown ("Project · 1 of 5" over its name, or "Portfolio" over
/// All projects), and its chevron opens the list of projects, with All projects at the top. Under the name are the
/// project's facts as mono capsules and, when something needs a look, an amber notice with its action. On the right
/// are the open tab's own actions: on the map, the file tools.
/// </summary>
/// <remarks>
/// On the Overview it has its fuller form (<see cref="Full"/>): caption, a large name, the facts and the notice. On
/// the other tabs it is one compact row of about 64 px: caption and name, the notice beside them, the actions on the
/// right; the facts are then in the name's tip.
/// </remarks>
public sealed class ProjectBar : LiftedBorder
{
    private readonly TextBlock _caption = new()
    {
        FontSize = 11.5, Margin = new Thickness(1, 0, 0, 3), TextTrimming = TextTrimming.CharacterEllipsis
    };
    private readonly TextBlock _title = new() { TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, Cursor = Cursors.Hand };
    private readonly Button _chevron;
    private readonly Grid _name = new() { HorizontalAlignment = HorizontalAlignment.Left };
    private readonly WrapPanel _facts = new() { Margin = new Thickness(0, 12, 0, 0) };
    private readonly ContentControl _notice = new() { Focusable = false, IsTabStop = false, Visibility = Visibility.Collapsed };
    private readonly ContentControl _actions = new() { Focusable = false, IsTabStop = false, VerticalAlignment = VerticalAlignment.Center };
    private readonly StackPanel _words = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly Grid _grid = new();
    private List<Choice<long>> _choices = new();
    private string[] _factTexts = Array.Empty<string>();
    private bool _full = true;

    /// <summary>The user chose another project in the list: its id, or 0 for All projects.</summary>
    public event Action<long>? Chosen;

    /// <summary>What the list offers: All projects (id 0) first, then each project.</summary>
    public IReadOnlyList<Choice<long>> Projects => _choices;

    /// <summary>The project shown, or 0 for All projects.</summary>
    public long Shown { get; private set; }

    public ProjectBar()
    {
        Background = Ui.Colour("Surface");
        BorderBrush = Ui.Colour("LineSoft");
        BorderThickness = 1;
        CornerRadius = new CornerRadius(22);
        Lift = 1;
        _caption.FontFamily = Ui.Font("MonoFont");
        _caption.Foreground = Ui.Colour("Faint");
        _title.FontFamily = Ui.Font("DisplayFont");
        _title.FontWeight = FontWeights.SemiBold;
        _title.Foreground = Ui.Colour("Ink");
        _title.MouseLeftButtonUp += (_, e) => { e.Handled = true; Ui.Try(OpenList); };

        _chevron = Ui.SquircleButton("\uE70D", "Choose the project. All projects shows every project.", OpenList, 30);
        _chevron.Background = Ui.Colour("Sunk");
        _chevron.BorderBrush = Ui.Colour("Line");
        _chevron.FontSize = 11;
        _chevron.Margin = new Thickness(10, 2, 0, 0);
        _chevron.VerticalAlignment = VerticalAlignment.Center;

        // The name takes what room there is and gives way with an ellipsis; the chevron stays right beside it.
        _name.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _name.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(_chevron, 1);
        _name.Children.Add(_title);
        _name.Children.Add(_chevron);

        _words.Children.Add(_caption);
        _words.Children.Add(_name);
        _words.Children.Add(_facts);
        for (var i = 0; i < 3; i++) _grid.ColumnDefinitions.Add(new ColumnDefinition());
        Grid.SetColumn(_actions, 2);
        _grid.Children.Add(_words);
        _grid.Children.Add(_actions);
        Child = _grid;
        Full = false;
    }

    /// <summary>The fuller form, for the Overview; otherwise one compact row.</summary>
    public bool Full
    {
        get => _full;
        set
        {
            if (_full == value) return;
            _full = value;
            // The notice sits under the facts in the fuller form, and beside the name in the row.
            if (_notice.Parent is Panel holder) holder.Children.Remove(_notice);
            if (value)
            {
                _words.Children.Add(_notice);
                _notice.Margin = new Thickness(0, 14, 0, 0);
            }
            else
            {
                Grid.SetColumn(_notice, 1);
                _grid.Children.Add(_notice);
                _notice.Margin = new Thickness(20, 0, 12, 0);
            }
            _notice.VerticalAlignment = VerticalAlignment.Center;
            _notice.HorizontalAlignment = HorizontalAlignment.Left;
            _grid.ColumnDefinitions[0].Width = value ? new GridLength(1, GridUnitType.Star) : GridLength.Auto;
            _grid.ColumnDefinitions[1].Width = value ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
            _grid.ColumnDefinitions[2].Width = GridLength.Auto;
            _actions.Margin = new Thickness(value ? 20 : 0, 0, 0, 0);
            _facts.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
            _title.FontSize = value ? 28 : 19;
            _words.MinHeight = value ? 0 : 42;
            Padding = value ? new Thickness(26, 20, 22, 22) : new Thickness(22, 10, 12, 10);
            MinHeight = value ? 0 : 64;
            ShowTip();
        }
    }

    /// <summary>The list of projects, and which one is shown. Raises nothing.</summary>
    public void SetProjects(IReadOnlyList<Choice<long>> choices, long shown)
    {
        _choices = choices.ToList();
        Shown = shown;
    }

    /// <summary>What is shown: the caption (such as "Project · 1 of 5"), the name, and the facts as mono capsules.</summary>
    public void Show(string caption, string title, IEnumerable<string> facts)
    {
        _caption.Text = caption;
        _title.Text = title;
        System.Windows.Automation.AutomationProperties.SetName(_chevron, "Choose the project. Now shown: " + title);
        _factTexts = facts.Where(f => !string.IsNullOrWhiteSpace(f)).ToArray();
        _facts.Children.Clear();
        foreach (var fact in _factTexts)
        {
            var tag = Ui.MonoTag(fact);
            tag.Margin = new Thickness(0, 0, 8, 6);
            tag.MaxWidth = 560;
            tag.ToolTip = fact;
            _facts.Children.Add(tag);
        }
        ShowTip();
    }

    /// <summary>The amber notice under the name, with an action such as "Review matches"; null takes it away.</summary>
    public void SetNotice(string? text, string? action = null, Action? click = null)
    {
        _notice.Content = text is null ? null : Ui.Notice(text, action, click);
        _notice.Visibility = text is null ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>The open tab's own actions, on the right; null for none.</summary>
    public void SetActions(UIElement? actions)
    {
        if (ReferenceEquals(_actions.Content, actions)) return;
        _actions.Content = actions;
    }

    /// <summary>Shows a project as if it was chosen in the list: 0 for All projects.</summary>
    public void Choose(long id)
    {
        if (id == Shown) return;
        Shown = id;
        Chosen?.Invoke(id);
    }

    /// <summary>Opens the list of projects under the name.</summary>
    public void OpenList()
    {
        if (_choices.Count == 0) return;
        var menu = Ui.Menu();
        for (var i = 0; i < _choices.Count; i++)
        {
            var choice = _choices[i];
            Ui.Entry(menu, choice.Text, () => Choose(choice.Value), choice.Value == Shown ? "\u2713" : "");
            if (i == 0 && _choices.Count > 1) Ui.Line(menu);
        }
        menu.PlacementTarget = _name;
        menu.Placement = PlacementMode.Bottom;
        menu.VerticalOffset = 4;
        _chevron.ContextMenu = menu;
        menu.IsOpen = true;
    }

    /// <summary>
    /// In the row the actions keep their room, and so does a notice (220 px at least); the name gives way, with an
    /// ellipsis, and is never wider than 460 px.
    /// </summary>
    protected override Size MeasureOverride(Size constraint)
    {
        if (_full || double.IsInfinity(constraint.Width)) _words.MaxWidth = double.PositiveInfinity;
        else
        {
            _actions.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var inner = constraint.Width - Padding.Left - Padding.Right - 2 * BorderThickness;
            var notice = _notice.Visibility == Visibility.Visible ? 220 + _notice.Margin.Left + _notice.Margin.Right : 20;
            _words.MaxWidth = Math.Max(140, Math.Min(460, inner - _actions.DesiredSize.Width - notice));
        }
        return base.MeasureOverride(constraint);
    }

    /// <summary>In the compact row the facts are not shown, so the name's tip carries them.</summary>
    private void ShowTip() => _title.ToolTip = _full || _factTexts.Length == 0 ? null : string.Join("  ·  ", _factTexts);
}
