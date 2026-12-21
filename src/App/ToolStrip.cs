using System.Windows.Controls.Primitives;

namespace ProjectFileTracker.Desktop;

/// <summary>
/// The file tools of the map, like the ones in File Explorer: New, cut, copy, paste, rename and delete, then Places
/// and Details. They sit on the right of the project bar while the map is shown.
/// </summary>
public sealed class ToolStrip : StackPanel
{
    private const string Plus = "\uE710", Down = "\uE70D", CutSign = "\uE8C6", CopySign = "\uE8C8", PasteSign = "\uE77F",
        RenameSign = "\uE8AC", DeleteSign = "\uE74D", PaneSign = "\uE8A0", PlacesSign = "\uE8B7";

    public Button New { get; }
    public Button Cut { get; }
    public Button Copy { get; }
    public Button Paste { get; }
    public Button Rename { get; }
    public Button Delete { get; }
    public ToggleButton Details { get; }
    public ToggleButton Places { get; }

    public ToolStrip(Action newMenu, Action cut, Action copy, Action paste, Action rename, Action delete, Action<bool> details, Action<bool> places)
    {
        Orientation = Orientation.Horizontal;
        VerticalAlignment = VerticalAlignment.Center;

        New = Ui.Button("", newMenu, "Secondary");
        New.Content = Words(Plus, "New", Down);
        New.MinHeight = 38;
        New.Height = 38;
        New.Padding = new Thickness(14, 0, 13, 0);
        New.Margin = new Thickness(0, 0, 8, 0);
        New.ToolTip = "New folder, document or project";
        System.Windows.Automation.AutomationProperties.SetName(New, "New");
        Cut = Tool(CutSign, "Cut (Ctrl+X)", cut);
        Copy = Tool(CopySign, "Copy (Ctrl+C)", copy);
        Paste = Tool(PasteSign, "Paste (Ctrl+V)", paste);
        Rename = Tool(RenameSign, "Rename (F2)", rename);
        Delete = Tool(DeleteSign, "Delete to the Recycle Bin (Delete)", delete);
        Places = new ToggleButton
        {
            Content = Words(PlacesSign, "Places"), IsChecked = false, Style = Ui.Look("ToolToggle"), Margin = new Thickness(0, 0, 4, 0),
            ToolTip = "Show or hide Desktop, Downloads, Documents and the drives (Alt+Shift+L). Shown when the window is wide enough."
        };
        ToolTipService.SetShowOnDisabled(Places, true);
        Places.Click += (_, _) => Ui.Try(() => places(Places.IsChecked == true));
        Details = new ToggleButton
        {
            Content = Words(PaneSign, "Details"), IsChecked = true, Style = Ui.Look("ToolToggle"),
            ToolTip = "Show or hide the details and notes (Alt+Shift+P)"
        };
        Details.Click += (_, _) => Ui.Try(() => details(Details.IsChecked == true));

        Children.Add(New);
        foreach (var button in new[] { Cut, Copy, Paste, Rename, Delete })
        {
            button.Margin = new Thickness(0, 0, 2, 0);
            Children.Add(button);
        }
        Children.Add(Divider());
        Children.Add(Places);
        Children.Add(Details);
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
        ToolTipService.SetShowOnDisabled(button, true);
        System.Windows.Automation.AutomationProperties.SetName(button, hint);
        return button;
    }

    /// <summary>A short hairline between the file tools and the panels.</summary>
    private static Border Divider() => new()
    {
        Width = 1, Height = 20, Background = Ui.Colour("Line"), Margin = new Thickness(8, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center
    };

    private static StackPanel Words(string sign, string text, string? after = null)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        TextBlock Sign(string glyph, double size, double left, double right) => new()
        {
            Text = glyph, FontFamily = Ui.Font("IconFont"), FontSize = size, FontWeight = FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(left, 1, right, 0)
        };
        panel.Children.Add(Sign(sign, 14, 0, 8));
        panel.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
        if (after is not null) panel.Children.Add(Sign(after, 9, 9, 0));
        return panel;
    }
}
