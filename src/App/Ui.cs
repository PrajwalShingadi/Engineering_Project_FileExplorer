using System.Diagnostics;

namespace ProjectFileTracker.Desktop;

/// <summary>What every screen needs.</summary>
public sealed record Session(Tracker Tracker, Action Refresh, Action<TargetType, long, string> ShowHistory);

public interface IProjectView
{
    void Reload(Project project);
}

/// <summary>An entry in a drop-down list.</summary>
public sealed record Choice<T>(T Value, string Text)
{
    public override string ToString() => Text;
}

public static class Ui
{
    public const string AppName = "Project File Tracker";

    public static void Error(Exception e) => MessageBox.Show(e.Message, AppName, MessageBoxButton.OK, MessageBoxImage.Warning);
    public static void Info(string text) => MessageBox.Show(text, AppName, MessageBoxButton.OK, MessageBoxImage.Information);

    public static bool Ask(string text) =>
        MessageBox.Show(text, AppName, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;

    public static void Try(Action action)
    {
        try { action(); }
        catch (Exception e) { Error(e); }
    }

    public static Button Button(string text, Action click)
    {
        var b = new Button { Content = text, Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 6, 6) };
        b.Click += (_, _) => Try(click);
        return b;
    }

    public static TextBlock Text(string text = "", bool bold = false, double size = 0)
    {
        var t = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) };
        if (bold) t.FontWeight = FontWeights.SemiBold;
        if (size > 0) t.FontSize = size;
        return t;
    }

    /// <summary>Text the user can select and copy.</summary>
    public static TextBox ReadOnly() => new()
    {
        IsReadOnly = true, TextWrapping = TextWrapping.Wrap, BorderThickness = new Thickness(0), Background = Brushes.Transparent,
        Margin = new Thickness(0, 0, 0, 6), MaxHeight = 220, VerticalScrollBarVisibility = ScrollBarVisibility.Auto
    };

    public static WrapPanel Bar(params UIElement[] items)
    {
        var bar = new WrapPanel { Margin = new Thickness(0, 0, 0, 4) };
        foreach (var i in items) bar.Children.Add(i);
        return bar;
    }

    public static T Dock<T>(DockPanel panel, T element, Dock side) where T : UIElement
    {
        DockPanel.SetDock(element, side);
        panel.Children.Add(element);
        return element;
    }

    /// <summary>Two resizable areas side by side.</summary>
    public static Grid Split(UIElement left, UIElement right, double leftWeight = 2, double rightWeight = 1)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(leftWeight, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(rightWeight, GridUnitType.Star) });
        var splitter = new GridSplitter { Width = 6, HorizontalAlignment = HorizontalAlignment.Stretch, Background = Brushes.Transparent };
        Grid.SetColumn(left, 0);
        Grid.SetColumn(splitter, 1);
        Grid.SetColumn(right, 2);
        grid.Children.Add(left);
        grid.Children.Add(splitter);
        grid.Children.Add(right);
        return grid;
    }

    /// <summary>A read-only table. Each column is (heading, property name, width; 0 means fill).</summary>
    public static DataGrid Table(params (string Header, string Property, double Width)[] columns)
    {
        var grid = new DataGrid
        {
            AutoGenerateColumns = false, IsReadOnly = true, SelectionMode = DataGridSelectionMode.Single,
            HeadersVisibility = DataGridHeadersVisibility.Column, GridLinesVisibility = DataGridGridLinesVisibility.Horizontal,
            CanUserAddRows = false
        };
        foreach (var (header, property, width) in columns)
            grid.Columns.Add(new DataGridTextColumn
            {
                Header = header,
                Binding = new Binding(property) { Mode = BindingMode.OneWay },
                Width = width > 0 ? new DataGridLength(width) : new DataGridLength(1, DataGridLengthUnitType.Star),
                MinWidth = 60
            });
        return grid;
    }

    public static DateOnly? Date(DatePicker picker) => picker.SelectedDate is { } d ? DateOnly.FromDateTime(d) : null;

    public static void Open(string path)
    {
        if (!File.Exists(path) && !Directory.Exists(path)) throw new FileNotFoundException("This item is not on disk any more:\n" + path);
        Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
    }

    public static void ShowInExplorer(string path)
    {
        if (!File.Exists(path) && !Directory.Exists(path)) throw new FileNotFoundException("This item is not on disk any more:\n" + path);
        Process.Start("explorer.exe", $"/select,\"{path}\"");
    }

    public static string Size(long bytes) =>
        bytes < 1024 ? $"{bytes} B" : bytes < 1024 * 1024 ? $"{bytes / 1024.0:0.#} KB"
        : bytes < 1024L * 1024 * 1024 ? $"{bytes / (1024.0 * 1024):0.#} MB" : $"{bytes / (1024.0 * 1024 * 1024):0.##} GB";
}
