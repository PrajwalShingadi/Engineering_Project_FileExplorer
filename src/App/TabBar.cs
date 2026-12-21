using System.Windows.Input;
using System.Windows.Media.Animation;

namespace ProjectFileTracker.Desktop;

/// <summary>
/// The tabs in the middle of the top bar: a sunk capsule with one tab per screen (a symbol, the name and a count in
/// mono), the chosen one standing on a raised capsule that slides to it. Left and Right move between the tabs while
/// the bar has the focus; the window adds Ctrl+1 to Ctrl+7. When the bar is short of room, or the window is narrower
/// than 1240 px, only the chosen tab keeps its name; the others keep their symbol, with the name in the tip.
/// </summary>
public sealed class TabBar : FrameworkElement
{
    private const double Pad = 4, Gap = 2, Tall = 38;

    public static readonly DependencyProperty KnobXProperty = DependencyProperty.Register(nameof(KnobX), typeof(double), typeof(TabBar),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsArrange));
    public static readonly DependencyProperty KnobWidthProperty = DependencyProperty.Register(nameof(KnobWidth), typeof(double), typeof(TabBar),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsArrange));

    /// <summary>Where the raised capsule is, while it slides.</summary>
    public double KnobX { get => (double)GetValue(KnobXProperty); set => SetValue(KnobXProperty, value); }
    public double KnobWidth { get => (double)GetValue(KnobWidthProperty); set => SetValue(KnobWidthProperty, value); }

    private readonly VisualCollection _children;
    private readonly LiftedBorder _knob = new() { Capsule = true, Lift = 2, IsHitTestVisible = false };
    private readonly List<(RadioButton Button, Parts Parts, string Title)> _items = new();
    private readonly string _group;
    private int _selected = -1;
    private bool _compact, _compactNow, _slide;
    private Rect _knobAt = Rect.Empty;

    /// <summary>The user chose a tab, with the mouse or the keys. Also raised when the open tab is chosen again.</summary>
    public event Action<int>? Picked;

    public TabBar()
    {
        _children = new VisualCollection(this) { _knob };
        _knob.Background = Ui.Colour("Knob");
        _group = "Tabs" + GetHashCode();
        Height = Tall + 2 * Pad;
        Focusable = false;
        KeyboardNavigation.SetDirectionalNavigation(this, KeyboardNavigationMode.None);
        System.Windows.Automation.AutomationProperties.SetName(this, "Screens");
    }

    /// <summary>Adds a tab and returns its number, from 0.</summary>
    public int Add(string glyph, string title)
    {
        var index = _items.Count;
        var parts = new Parts(glyph, title);
        var button = new RadioButton
        {
            Content = parts, Style = Ui.Look("TabBarItem"), GroupName = _group, Height = Tall, ToolTip = $"{title} (Ctrl+{index + 1})"
        };
        System.Windows.Automation.AutomationProperties.SetName(button, title);
        button.IsTabStop = index == 0 && _selected < 0;
        button.Click += (_, _) => Ui.Try(() => Pick(index));
        _items.Add((button, parts, title));
        _children.Add(button);
        InvalidateMeasure();
        return index;
    }

    public int Count => _items.Count;

    /// <summary>The chosen tab, or -1 for none (while search results are shown). Setting it does not raise <see cref="Picked"/>.</summary>
    public int SelectedIndex
    {
        get => _selected;
        set
        {
            if (value < -1 || value >= _items.Count) value = -1;
            if (value == _selected) return;
            // The capsule slides from tab to tab; it does not fly in from nowhere.
            _slide = _selected >= 0 && value >= 0;
            _selected = value;
            for (var i = 0; i < _items.Count; i++)
            {
                var (button, parts, _) = _items[i];
                button.IsChecked = i == value;
                parts.Chosen = i == value;
                // Tab stops once in the bar, on the chosen tab; the arrow keys do the rest.
                button.IsTabStop = value < 0 ? i == 0 : i == value;
            }
            if (_compactNow) ShowLabels();
            InvalidateMeasure();
            InvalidateArrange();
        }
    }

    /// <summary>Only the chosen tab keeps its name, whatever the room. The window sets it below 1240 px.</summary>
    public bool Compact
    {
        get => _compact;
        set
        {
            if (_compact == value) return;
            _compact = value;
            InvalidateMeasure();
        }
    }

    /// <summary>The width with every name shown, and with only the chosen one, as last measured.</summary>
    public double FullWidth { get; private set; }
    public double CompactWidth { get; private set; }

    /// <summary>
    /// The count beside a tab, such as open tasks; empty for none. A count that needs a look (an overdue task, a
    /// project behind plan) is orange, and stays in sight when the names give way.
    /// </summary>
    public void SetCount(int index, string text, bool hot)
    {
        var parts = _items[index].Parts;
        parts.SetCount(text, hot);
        var title = _items[index].Title;
        _items[index].Button.ToolTip = text.Length == 0 ? $"{title} (Ctrl+{index + 1})" : $"{title}: {text} (Ctrl+{index + 1})";
        Dirty(parts);
    }

    private void Pick(int index)
    {
        SelectedIndex = index;
        Picked?.Invoke(index);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || Keyboard.Modifiers != ModifierKeys.None) return;
        var at = _items.FindIndex(i => i.Button.IsKeyboardFocusWithin);
        if (at < 0) return;
        var to = e.Key switch
        {
            Key.Left => at - 1, Key.Right => at + 1, Key.Home => 0, Key.End => _items.Count - 1, _ => int.MinValue
        };
        if (to == int.MinValue) return;
        e.Handled = true;
        if (to < 0 || to >= _items.Count || to == at) return;
        _items[to].Button.Focus();
        Ui.Try(() => Pick(to));
    }

    // ---- layout ----

    protected override int VisualChildrenCount => _children.Count;
    protected override Visual GetVisualChild(int index) => _children[index];

    private void ShowLabels()
    {
        for (var i = 0; i < _items.Count; i++)
        {
            var parts = _items[i].Parts;
            var show = !_compactNow || i == _selected;
            if (parts.ShowLabel == show) continue;
            parts.ShowLabel = show;
            Dirty(parts);
        }
    }

    /// <summary>A tab's parts changed size: it and everything up to the bar measure again.</summary>
    private void Dirty(Parts parts)
    {
        for (DependencyObject? d = parts; d is not null && d != this; d = VisualTreeHelper.GetParent(d))
            if (d is UIElement u) u.InvalidateMeasure();
        InvalidateMeasure();
    }

    protected override Size MeasureOverride(Size available)
    {
        var free = new Size(double.PositiveInfinity, Tall);
        foreach (var (button, _, _) in _items) button.Measure(free);
        _knob.Measure(free);
        double full = 2 * Pad + Gap * Math.Max(0, _items.Count - 1), compact = full;
        for (var i = 0; i < _items.Count; i++)
        {
            var parts = _items[i].Parts;
            full += parts.FullWidth;
            compact += i == _selected ? parts.FullWidth : parts.CompactWidth;
        }
        FullWidth = full;
        CompactWidth = compact;
        var narrow = _compact || full > available.Width + 0.5;
        if (narrow != _compactNow)
        {
            _compactNow = narrow;
            ShowLabels();
            foreach (var (button, _, _) in _items) button.Measure(free);
        }
        var width = 2 * Pad + Gap * Math.Max(0, _items.Count - 1) + _items.Sum(i => i.Button.DesiredSize.Width);
        return new Size(width, Tall + 2 * Pad);
    }

    protected override Size ArrangeOverride(Size size)
    {
        var x = Pad;
        var chosen = Rect.Empty;
        for (var i = 0; i < _items.Count; i++)
        {
            var button = _items[i].Button;
            var rect = new Rect(x, Pad, button.DesiredSize.Width, Tall);
            button.Arrange(rect);
            if (i == _selected) chosen = rect;
            x += rect.Width + Gap;
        }

        if (chosen.IsEmpty)
        {
            _knob.Visibility = Visibility.Hidden;
            _knobAt = Rect.Empty;
            _knob.Arrange(new Rect(0, Pad, 0, Tall));
        }
        else
        {
            if (chosen != _knobAt)
            {
                var slide = _slide && !_knobAt.IsEmpty && SystemParameters.ClientAreaAnimation && IsVisible;
                _knobAt = chosen;
                if (slide)
                {
                    BeginAnimation(KnobXProperty, Move(chosen.X));
                    BeginAnimation(KnobWidthProperty, Move(chosen.Width));
                }
                else
                {
                    BeginAnimation(KnobXProperty, null);
                    BeginAnimation(KnobWidthProperty, null);
                    KnobX = chosen.X;
                    KnobWidth = chosen.Width;
                }
            }
            _knob.Visibility = Visibility.Visible;
            _knob.Arrange(new Rect(KnobX, Pad, Math.Max(0, KnobWidth), Tall));
        }
        _slide = false;
        return size;
    }

    private static DoubleAnimation Move(double to) => new(to, TimeSpan.FromMilliseconds(180)) { EasingFunction = new EaseOut() };

    /// <summary>The groove: the track colour, a little shadow along its top edge as if pressed in, and a hairline.</summary>
    protected override void OnRender(DrawingContext dc)
    {
        if (ActualWidth <= 0 || ActualHeight <= 0) return;
        var rect = new Rect(0, 0, ActualWidth, ActualHeight);
        var shape = Squircle.Capsule(rect);
        dc.DrawGeometry(Ui.Colour("Track"), null, shape);
        dc.PushClip(shape);
        var shadow = Ui.Colour("Shadow");
        foreach (var (down, width, opacity) in new[] { (2.0, 4.0, 0.22), (1.0, 2.0, 0.45) })
        {
            dc.PushOpacity(opacity);
            dc.DrawGeometry(null, new Pen(shadow, width), Squircle.Capsule(new Rect(0, down, rect.Width, rect.Height)));
            dc.Pop();
        }
        dc.Pop();
        dc.DrawGeometry(null, new Pen(Ui.Colour("LineSoft"), 1), Squircle.Capsule(new Rect(0.5, 0.5, rect.Width - 1, rect.Height - 1)));
    }

    /// <summary>The ease of the plan's motion, cubic-bezier(0.2, 0, 0, 1): quick at first, settling softly.</summary>
    private sealed class EaseOut : IEasingFunction
    {
        public double Ease(double t)
        {
            static double X(double s) => 3 * (1 - s) * (1 - s) * s * 0.2 + s * s * s;
            static double Y(double s) => 3 * (1 - s) * s * s + s * s * s;
            double lo = 0, hi = 1, mid = t;
            for (var i = 0; i < 24; i++)
            {
                mid = (lo + hi) / 2;
                if (X(mid) < t) lo = mid;
                else hi = mid;
            }
            return Y(mid);
        }
    }

    /// <summary>One tab: the symbol, the name (left out when the bar is short of room) and the count.</summary>
    private sealed class Parts : Panel
    {
        private const double Before = 13, After = 15, Space = 7, Narrow = 14;
        private readonly TextBlock _icon, _label, _count;
        private bool _hot, _showLabel = true;

        /// <summary>
        /// Whether the name is shown. A name left out is hidden, not removed, so that it is still measured and the
        /// bar knows how wide the tab would be with it.
        /// </summary>
        public bool ShowLabel
        {
            get => _showLabel;
            set
            {
                _showLabel = value;
                _label.Visibility = value ? Visibility.Visible : Visibility.Hidden;
                ShowCount();
            }
        }

        public double FullWidth { get; private set; }
        public double CompactWidth { get; private set; }

        public Parts(string glyph, string title)
        {
            _icon = new TextBlock
            {
                Text = glyph, FontFamily = Ui.Font("IconFont"), FontSize = 16, FontWeight = FontWeights.Normal, Width = 18,
                TextAlignment = TextAlignment.Center
            };
            _label = new TextBlock { Text = title };
            _count = new TextBlock { FontFamily = Ui.Font("MonoFont"), FontSize = 11, FontWeight = FontWeights.Normal, Visibility = Visibility.Collapsed };
            Children.Add(_icon);
            Children.Add(_label);
            Children.Add(_count);
            SetCount("", false);
        }

        /// <summary>The chosen tab's symbol is the one touch of orange in the bar.</summary>
        public bool Chosen
        {
            set
            {
                if (value) _icon.Foreground = Ui.Colour("Accent");
                else _icon.ClearValue(TextBlock.ForegroundProperty);
            }
        }

        public void SetCount(string text, bool hot)
        {
            _hot = hot && text.Length > 0;
            _count.Text = text;
            _count.Foreground = Ui.Colour(_hot ? "LateInk" : "Faint");
            ShowCount();
        }

        /// <summary>No count takes no room; a quiet count gives way with the name; one that needs a look stays.</summary>
        private void ShowCount() => _count.Visibility = _count.Text.Length == 0 ? Visibility.Collapsed
            : _showLabel || _hot ? Visibility.Visible : Visibility.Hidden;

        protected override Size MeasureOverride(Size available)
        {
            var free = new Size(double.PositiveInfinity, double.PositiveInfinity);
            foreach (UIElement child in Children) child.Measure(free);
            var icon = _icon.DesiredSize.Width;
            var count = _count.Visibility == Visibility.Collapsed ? 0 : _count.DesiredSize.Width;
            FullWidth = Before + icon + Space + _label.DesiredSize.Width + (count > 0 ? Space + count : 0) + After;
            CompactWidth = Narrow + icon + (_hot ? 6 + count : 0) + Narrow;
            var height = Math.Max(_icon.DesiredSize.Height, _label.DesiredSize.Height);
            return new Size(ShowLabel ? FullWidth : CompactWidth, double.IsInfinity(available.Height) ? height : Math.Max(height, available.Height));
        }

        protected override Size ArrangeOverride(Size size)
        {
            Rect At(UIElement e, double x) => new(x, Math.Round((size.Height - e.DesiredSize.Height) / 2), e.DesiredSize.Width, e.DesiredSize.Height);
            var x = ShowLabel ? Before : Narrow;
            _icon.Arrange(At(_icon, x));
            x += _icon.DesiredSize.Width;
            if (ShowLabel)
            {
                x += Space;
                _label.Arrange(At(_label, x));
                x += _label.DesiredSize.Width;
            }
            else _label.Arrange(At(_label, x)); // hidden
            if (_count.Visibility == Visibility.Visible)
            {
                x += ShowLabel ? Space : 6;
                // Mono sits a little lower than the name beside it, so its baseline is lifted to match.
                var r = At(_count, x);
                _count.Arrange(new Rect(r.X, r.Y + 0.5, r.Width, r.Height));
            }
            else _count.Arrange(At(_count, x));
            return size;
        }
    }
}
