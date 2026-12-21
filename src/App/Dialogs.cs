using System.Windows.Input;
using System.Windows.Media.Effects;
using Microsoft.Win32;

namespace ProjectFileTracker.Desktop;

/// <summary>
/// The frame of every window the app opens over the main window: a raised squircle (radius 22, 22 inside) floating
/// on a soft shadow, with its title and a close button on top. The title row moves the window; a grip in the corner
/// resizes it when it can be resized. The window itself is see-through, so only the squircle shows.
/// </summary>
public static class DialogFrame
{
    /// <summary>Room around the squircle for its shadow.</summary>
    public const double Room = 22;
    public const double Radius = 22;

    private const string Cross = "\uE711";

    /// <summary>
    /// Puts <paramref name="body"/> in the frame. The title row follows the window's title. Call it after
    /// <see cref="Ui.Dress"/>, which it builds on.
    /// </summary>
    public static void Apply(Window window, UIElement body, bool resizable)
    {
        window.WindowStyle = WindowStyle.None;
        window.AllowsTransparency = true;
        window.Background = Brushes.Transparent;
        window.ResizeMode = ResizeMode.NoResize;

        var title = PanelParts.Label("", 15, "Ink", 600);
        title.SetBinding(TextBlock.TextProperty, new Binding(nameof(Window.Title)) { Source = window });
        var close = Ui.IconButton(Cross, "Close", window.Close);
        close.Margin = new Thickness(12, -6, -8, 0);
        close.VerticalAlignment = VerticalAlignment.Top;
        close.IsCancel = false;
        var head = new DockPanel { Background = Brushes.Transparent, Margin = new Thickness(0, 0, 0, 16) };
        DockPanel.SetDock(close, Dock.Right);
        head.Children.Add(close);
        head.Children.Add(title);
        // The title row moves the window, as a title bar does.
        head.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ButtonState != MouseButtonState.Pressed || e.ClickCount > 1) return;
            try { window.DragMove(); }
            catch (InvalidOperationException) { } // the button was let go already
        };

        var layout = new DockPanel();
        DockPanel.SetDock(head, Dock.Top);
        layout.Children.Add(head);
        layout.Children.Add(body);

        var card = new SquircleBorder
        {
            Background = Ui.Colour("Raised"), BorderBrush = Ui.Colour("Line"), BorderThickness = 1, CornerRadius = new CornerRadius(Radius),
            Padding = new Thickness(Radius), Child = layout
        };
        var stack = new Grid { Margin = new Thickness(Room, Room - 6, Room, Room + 6) };
        // The shadow sits on a layer of its own behind the card, so that the text keeps its sharp edges.
        if (Shadow() is { } shadow)
            stack.Children.Add(new SquircleBorder { Background = Ui.Colour("Raised"), CornerRadius = new CornerRadius(Radius), Effect = shadow });
        stack.Children.Add(card);
        if (resizable) stack.Children.Add(Grip(window));
        window.Content = stack;
    }

    /// <summary>The one stronger shadow of things that float, from the theme; none when the theme has none.</summary>
    private static Effect? Shadow()
    {
        if (Application.Current.TryFindResource("FloatShadow") is not DropShadowEffect found) return null;
        var shadow = found.IsFrozen ? found.Clone() : found;
        shadow.BlurRadius = 30;
        shadow.ShadowDepth = 8;
        shadow.Opacity = Themes.Dark ? 0.5 : 0.2;
        return shadow;
    }

    /// <summary>Three dots in the bottom right corner. Dragging them resizes the window.</summary>
    private static FrameworkElement Grip(Window window)
    {
        var dots = new Grid
        {
            Width = 18, Height = 18, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 7, 7), Background = Brushes.Transparent, Cursor = Cursors.SizeNWSE, ToolTip = "Drag to resize"
        };
        foreach (var (x, y) in new[] { (12.0, 4.0), (8.0, 8.0), (12.0, 8.0), (4.0, 12.0), (8.0, 12.0), (12.0, 12.0) })
            dots.Children.Add(new SquircleBorder
            {
                Width = 2.4, Height = 2.4, CornerRadius = new CornerRadius(0.9), Background = Ui.Colour("Faint"),
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(x, y, 0, 0)
            });
        Point? start = null;
        Size from = default;
        dots.MouseLeftButtonDown += (_, e) =>
        {
            start = e.GetPosition(window);
            from = new Size(window.ActualWidth, window.ActualHeight);
            window.SizeToContent = SizeToContent.Manual;
            dots.CaptureMouse();
            e.Handled = true;
        };
        dots.MouseMove += (_, e) =>
        {
            if (start is not { } s || e.LeftButton != MouseButtonState.Pressed) return;
            var p = e.GetPosition(window);
            window.Width = Math.Max(window.MinWidth > 0 ? window.MinWidth : 360, from.Width + p.X - s.X);
            window.Height = Math.Max(window.MinHeight > 0 ? window.MinHeight : 240, from.Height + p.Y - s.Y);
        };
        dots.MouseLeftButtonUp += (_, _) =>
        {
            start = null;
            dots.ReleaseMouseCapture();
        };
        return dots;
    }

    /// <summary>The width a window needs for a squircle of this width, with the room for its shadow.</summary>
    public static double Outer(double width) => width + 2 * Room;

    /// <summary>A label over a field: 12.5, medium, in the second text colour.</summary>
    public static TextBlock FieldLabel(string text)
    {
        var label = PanelParts.Label(text, 12.5, "Muted", 500);
        label.TextWrapping = TextWrapping.Wrap;
        label.TextTrimming = TextTrimming.None;
        label.Margin = new Thickness(0, 0, 0, 6);
        return label;
    }

    /// <summary>Fields, lists and date boxes are 38 high, with the text in the middle.</summary>
    public static T Tall<T>(T control) where T : Control
    {
        control.MinHeight = 38;
        control.VerticalContentAlignment = VerticalAlignment.Center;
        return control;
    }

    /// <summary>The buttons at the foot of a window, at the right: the main one, then Cancel.</summary>
    public static StackPanel Buttons(params Button[] buttons)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        for (var i = 0; i < buttons.Length; i++)
        {
            buttons[i].Margin = new Thickness(i == 0 ? 0 : 8, 0, 0, 0);
            row.Children.Add(buttons[i]);
        }
        return row;
    }
}

/// <summary>A simple input window. If saving fails, the message is shown and the window stays open.</summary>
public sealed class FormDialog : Window
{
    private readonly StackPanel _fields = new() { Margin = new Thickness(0, 0, 4, 0) };

    public FormDialog(string title, double width = 480)
    {
        Ui.Dress(this);
        Title = title;
        Width = DialogFrame.Outer(width);
        SizeToContent = SizeToContent.Height;
        MaxHeight = Math.Min(860, SystemParameters.WorkArea.Height);
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        if (Application.Current.MainWindow is { IsLoaded: true } main) Owner = main;
    }

    /// <summary>Any control, under a label.</summary>
    public T AddControl<T>(string label, T control) where T : FrameworkElement => Field(label, control);

    private T Field<T>(string label, T control) where T : FrameworkElement
    {
        _fields.Children.Add(DialogFrame.FieldLabel(label));
        control.Margin = new Thickness(0, 0, 0, 14);
        if (control is TextBox { AcceptsReturn: false } or ComboBox or DatePicker) DialogFrame.Tall((Control)(FrameworkElement)control);
        _fields.Children.Add(control);
        return control;
    }

    public TextBlock AddHint(string text)
    {
        var hint = Ui.Muted(text, 12.5);
        hint.LineHeight = 18;
        hint.Margin = new Thickness(0, -6, 0, 14);
        if (_fields.Children.Count == 0) hint.Margin = new Thickness(0, 0, 0, 16);
        _fields.Children.Add(hint);
        return hint;
    }

    public void AddButton(string text, Action click)
    {
        var button = Ui.Button(text, click);
        button.HorizontalAlignment = HorizontalAlignment.Left;
        button.Margin = new Thickness(0, 0, 0, 10);
        _fields.Children.Add(button);
    }

    public TextBox AddText(string label, string value = "", bool multiline = false)
    {
        var box = new TextBox { Text = value };
        if (multiline)
        {
            box.AcceptsReturn = true;
            box.TextWrapping = TextWrapping.Wrap;
            box.Height = 88;
            box.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        }
        return Field(label, box);
    }

    /// <summary>A folder path, in mono, with a Browse button that opens the Windows folder picker.</summary>
    public TextBox AddFolderPath(string label, string value = "")
    {
        var box = DialogFrame.Tall(new TextBox { Text = value, FontFamily = Ui.Font("MonoFont"), FontSize = 12 });
        var browse = Ui.Button("Browse…", () =>
        {
            var pick = new OpenFolderDialog();
            if (pick.ShowDialog() == true) box.Text = pick.FolderName;
        });
        browse.Margin = new Thickness(8, 0, 0, 0);
        browse.VerticalAlignment = VerticalAlignment.Center;
        var row = new DockPanel();
        Ui.Dock(row, browse, System.Windows.Controls.Dock.Right);
        row.Children.Add(box);
        Field(label, row);
        return box;
    }

    public ComboBox AddChoice<T>(string label, IEnumerable<Choice<T>> choices, T selected)
    {
        var box = new ComboBox();
        foreach (var c in choices) box.Items.Add(c);
        box.SelectedItem = box.Items.Cast<Choice<T>>().FirstOrDefault(c => EqualityComparer<T>.Default.Equals(c.Value, selected));
        return Field(label, box);
    }

    public ComboBox AddEditableChoice(string label, IEnumerable<string> suggestions, string value)
    {
        var box = new ComboBox { IsEditable = true };
        foreach (var s in suggestions) box.Items.Add(s);
        box.Text = value;
        return Field(label, box);
    }

    public CheckBox AddCheck(string text, bool value)
    {
        var box = new CheckBox { Content = text, IsChecked = value, Margin = new Thickness(0, 2, 0, 14) };
        _fields.Children.Add(box);
        return box;
    }

    public DatePicker AddDate(string label, DateOnly? value) =>
        Field(label, new DatePicker { SelectedDate = value?.ToDateTime(TimeOnly.MinValue) });

    public ListBox AddMultiChoice<T>(string label, IEnumerable<Choice<T>> choices, IReadOnlyCollection<T> selected)
    {
        var list = new ListBox { SelectionMode = SelectionMode.Multiple, Height = 136 };
        foreach (var c in choices)
        {
            list.Items.Add(c);
            if (selected.Contains(c.Value)) list.SelectedItems.Add(c);
        }
        return Field(label, list);
    }

    public static T Value<T>(ComboBox box) =>
        box.SelectedItem is Choice<T> c ? c.Value : throw new ArgumentException("Choose a value from each list.");

    /// <summary>Whether the window was closed with the button given to <see cref="Run"/> as <c>otherText</c>.</summary>
    public bool OtherChosen { get; private set; }

    /// <param name="otherText">An optional third button, left of the others. It closes the window; see <see cref="OtherChosen"/>.</param>
    public bool Run(Action save, string okText = "Save", string? otherText = null)
    {
        var ok = new Button { Content = okText, IsDefault = true, Style = Ui.Look("Primary"), MinWidth = 96 };
        var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 88 };
        ok.Click += (_, _) =>
        {
            try { save(); DialogResult = true; }
            catch (Exception e) { Ui.Error(e); }
        };
        var all = new List<Button>();
        if (otherText is not null)
        {
            var other = new Button { Content = otherText, MinWidth = 96 };
            other.Click += (_, _) => { OtherChosen = true; DialogResult = false; };
            all.Add(other);
        }
        all.Add(ok);
        all.Add(cancel);
        var buttons = DialogFrame.Buttons(all.ToArray());
        // The buttons stay at the bottom; only the fields scroll when the screen is short.
        var layout = new DockPanel();
        Ui.Dock(layout, buttons, System.Windows.Controls.Dock.Bottom);
        layout.Children.Add(new ScrollViewer { Content = _fields, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false });
        DialogFrame.Apply(this, layout, true);
        return ShowDialog() == true;
    }
}
