using System.Windows.Controls.Primitives;

namespace ProjectFileTracker.Desktop;

/// <summary>The bar of tools across the top, like the one in File Explorer.</summary>
public sealed class ToolStrip : Border
{
    private const string Plus = "", Down = "", CutSign = "", CopySign = "", PasteSign = "",
        RenameSign = "", DeleteSign = "", PaneSign = "";

    public Button New { get; }
    public Button Cut { get; }
    public Button Copy { get; }
    public Button Paste { get; }
    public Button Rename { get; }
    public Button Delete { get; }
    public ToggleButton Details { get; }
    public ToggleButton Places { get; }

    /// <param name="end">Shown at the right end: the running timer.</param>
    public ToolStrip(Action newMenu, Action cut, Action copy, Action paste, Action rename, Action delete, Action<bool> details, Action<bool> places,
        UIElement end)
    {
        New = Ui.Button("", newMenu, "Quiet");
        New.Content = Words(Plus, "New", Down);
        New.Foreground = Ui.Colour("Ink");
        New.MinHeight = 34;
        New.Margin = new Thickness(0);
        Cut = Tool(CutSign, "Cut (Ctrl+X)", cut);
        Copy = Tool(CopySign, "Copy (Ctrl+C)", copy);
        Paste = Tool(PasteSign, "Paste (Ctrl+V)", paste);
        Rename = Tool(RenameSign, "Rename (F2)", rename);
        Delete = Tool(DeleteSign, "Delete to the Recycle Bin (Delete)", delete);
        Details = new ToggleButton
        {
            Content = Words(PaneSign, "Details"), IsChecked = true, Style = Ui.Look("ToolToggle"),
            ToolTip = "Show or hide the details and notes (Alt+Shift+P)"
        };
        Details.Click += (_, _) => Ui.Try(() => details(Details.IsChecked == true));
        Places = new ToggleButton
        {
            Content = Words("\uE8B7", "Places"), IsChecked = false, Style = Ui.Look("ToolToggle"), Margin = new Thickness(0, 0, 6, 0),
            ToolTip = "Show or hide Desktop, Downloads, Documents and the drives (Alt+Shift+L). Shown when the window is wide enough."
        };
        ToolTipService.SetShowOnDisabled(Places, true);
        Places.Click += (_, _) => Ui.Try(() => places(Places.IsChecked == true));

        var left = new StackPanel { Orientation = Orientation.Horizontal };
        left.Children.Add(New);
        left.Children.Add(Divider());
        foreach (var button in new[] { Cut, Copy, Paste, Rename, Delete })
        {
            button.Margin = new Thickness(0, 0, 4, 0);
            left.Children.Add(button);
        }
        var bar = new DockPanel();
        Ui.Dock(bar, end, System.Windows.Controls.Dock.Right);
        Ui.Dock(bar, Details, System.Windows.Controls.Dock.Right);
        Ui.Dock(bar, Places, System.Windows.Controls.Dock.Right);
        bar.Children.Add(left);
        Child = bar;
        Background = Ui.Colour("Surface");
        BorderBrush = Ui.Colour("Line");
        BorderThickness = new Thickness(0, 0, 0, 1);
        Padding = new Thickness(12, 6, 12, 6);
    }

    public void Show(ToolState state)
    {
        Cut.IsEnabled = state.Cut;
        Copy.IsEnabled = state.Copy;
        Paste.IsEnabled = state.Paste;
        Rename.IsEnabled = state.Rename;
        Delete.IsEnabled = state.Delete;
    }

    private static Button Tool(string sign, string hint, Action click)
    {
        var button = Ui.IconButton(sign, hint, click);
        button.FontSize = 16;
        button.Width = 38;
        ToolTipService.SetShowOnDisabled(button, true);
        System.Windows.Automation.AutomationProperties.SetName(button, hint);
        return button;
    }

    private static Border Divider() => new() { Width = 1, Height = 22, Background = Ui.Colour("Line"), Margin = new Thickness(8, 0, 8, 0) };

    private static StackPanel Words(string sign, string text, string? after = null)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        TextBlock Sign(string glyph, double size, double left, double right) => new()
        {
            Text = glyph, FontFamily = Ui.Font("IconFont"), FontSize = size, VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(left, 0, right, 0)
        };
        panel.Children.Add(Sign(sign, 15, 0, 8));
        panel.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
        if (after is not null) panel.Children.Add(Sign(after, 9, 8, 0));
        return panel;
    }
}
