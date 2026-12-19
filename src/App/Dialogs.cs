using Microsoft.Win32;

namespace ProjectFileTracker.Desktop;

/// <summary>A simple input window. If saving fails, the message is shown and the window stays open.</summary>
public sealed class FormDialog : Window
{
    private readonly StackPanel _fields = new() { Margin = new Thickness(20, 20, 20, 0) };

    public FormDialog(string title, double width = 480)
    {
        Ui.Dress(this);
        Title = title;
        Width = width;
        SizeToContent = SizeToContent.Height;
        MaxHeight = Math.Min(860, SystemParameters.WorkArea.Height);
        ResizeMode = ResizeMode.CanResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        if (Application.Current.MainWindow is { IsLoaded: true } main) Owner = main;
    }

    /// <summary>Any control, under a label.</summary>
    public T AddControl<T>(string label, T control) where T : FrameworkElement => Field(label, control);

    private T Field<T>(string label, T control) where T : FrameworkElement
    {
        _fields.Children.Add(Ui.Text(label, true));
        control.Margin = new Thickness(0, 0, 0, 12);
        _fields.Children.Add(control);
        return control;
    }

    public TextBlock AddHint(string text)
    {
        var hint = Ui.Muted(text);
        hint.Margin = new Thickness(0, -4, 0, 12);
        _fields.Children.Add(hint);
        return hint;
    }

    public void AddButton(string text, Action click)
    {
        var button = Ui.Button(text, click);
        button.HorizontalAlignment = HorizontalAlignment.Left;
        _fields.Children.Add(button);
    }

    public TextBox AddText(string label, string value = "", bool multiline = false)
    {
        var box = new TextBox { Text = value };
        if (multiline)
        {
            box.AcceptsReturn = true;
            box.TextWrapping = TextWrapping.Wrap;
            box.Height = 84;
            box.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        }
        return Field(label, box);
    }

    public TextBox AddFolderPath(string label, string value = "")
    {
        var box = new TextBox { Text = value };
        var browse = Ui.Button("Browse…", () =>
        {
            var pick = new OpenFolderDialog();
            if (pick.ShowDialog() == true) box.Text = pick.FolderName;
        });
        browse.Margin = new Thickness(8, 0, 0, 0);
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
        var box = new CheckBox { Content = text, IsChecked = value, Margin = new Thickness(0, 0, 0, 12) };
        _fields.Children.Add(box);
        return box;
    }

    public DatePicker AddDate(string label, DateOnly? value) =>
        Field(label, new DatePicker { SelectedDate = value?.ToDateTime(TimeOnly.MinValue) });

    public ListBox AddMultiChoice<T>(string label, IEnumerable<Choice<T>> choices, IReadOnlyCollection<T> selected)
    {
        var list = new ListBox { SelectionMode = SelectionMode.Multiple, Height = 130 };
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
        var ok = new Button { Content = okText, IsDefault = true, Style = Ui.Look("Primary"), MinWidth = 96, Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 88 };
        ok.Click += (_, _) =>
        {
            try { save(); DialogResult = true; }
            catch (Exception e) { Ui.Error(e); }
        };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(20, 8, 20, 20) };
        if (otherText is not null)
        {
            var other = new Button { Content = otherText, MinWidth = 96, Margin = new Thickness(0, 0, 8, 0) };
            other.Click += (_, _) => { OtherChosen = true; DialogResult = false; };
            buttons.Children.Add(other);
        }
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        // The buttons stay at the bottom; only the fields scroll when the screen is short.
        var layout = new DockPanel();
        Ui.Dock(layout, buttons, System.Windows.Controls.Dock.Bottom);
        layout.Children.Add(new ScrollViewer { Content = _fields, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Content = layout;
        return ShowDialog() == true;
    }
}
