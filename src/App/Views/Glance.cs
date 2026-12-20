using System.Windows.Controls.Primitives;

namespace ProjectFileTracker.Desktop;

/// <summary>Small pieces shared by the Overview, Tasks and Progress tabs: number tiles, status chips and slim bars.</summary>
public static class Glance
{
    public static Brush LateInk => Ui.Colour("LateInk");

    /// <summary>The colours of a status or state: (text and bar, background).</summary>
    public static (Brush Ink, Brush Soft) Colours(string state) => state switch
    {
        "Done" or "Reached" or "Ready to mark reached" or "On track" => (Ui.Colour("SentInk"), Ui.Colour("SentSoft")),
        "In progress" or "Under way" => (Ui.Colour("Accent"), Ui.Colour("AccentSoft")),
        "Overdue" or "Late" or "Behind" => (LateInk, Ui.Colour("LateSoft")),
        "Today" or "Due soon" or "Next 7 days" or "Waiting on others" => (Ui.Colour("WarnInk"), Ui.Colour("WarnSoft")),
        _ => (Ui.Colour("Muted"), Ui.Colour("LineSoft"))
    };

    /// <summary>A rounded label, such as a status.</summary>
    public static Border Chip(string text, string? state = null, double size = 11)
    {
        var (ink, soft) = Colours(state ?? text);
        return new Border
        {
            Background = soft, CornerRadius = new CornerRadius(8), Padding = new Thickness(7, 1, 7, 2), Margin = new Thickness(0, 0, 6, 0),
            VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left,
            Child = new TextBlock { Text = text, FontSize = size, FontWeight = FontWeights.SemiBold, Foreground = ink }
        };
    }

    /// <summary>A slim bar filled to a percentage, with an optional mark where it should be by today.</summary>
    public static Grid Bar(double percent, Brush fill, double height = 6, double? planned = null)
    {
        var share = Math.Clamp(percent / 100, 0, 1);
        var bar = new Grid { Height = height, Margin = new Thickness(0, 4, 0, 4), ClipToBounds = false };
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(share, GridUnitType.Star) });
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1 - share, GridUnitType.Star) });
        var track = new Border { Background = Ui.Colour("LineSoft"), CornerRadius = new CornerRadius(height / 2) };
        Grid.SetColumnSpan(track, 2);
        bar.Children.Add(track);
        bar.Children.Add(new Border { Background = fill, CornerRadius = new CornerRadius(height / 2) });
        if (planned is { } p)
        {
            // A thin dark line across the bar: where progress was planned to be by today.
            var mark = new Grid { Margin = new Thickness(0, -3, 0, -3) };
            var at = Math.Clamp(p / 100, 0, 1);
            mark.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(at, GridUnitType.Star) });
            mark.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2) });
            mark.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1 - at, GridUnitType.Star) });
            var line = new Border { Background = Ui.Colour("Ink"), ToolTip = $"Planned by today: {p:0.#}%" };
            Grid.SetColumn(line, 1);
            mark.Children.Add(line);
            Grid.SetColumnSpan(mark, 2);
            bar.Children.Add(mark);
        }
        return bar;
    }

    /// <summary>
    /// A tile: what it counts on top, the number large under it, and a line of detail. Clicking it does
    /// <paramref name="click"/>, if given. The children are, in order: label, number, detail.
    /// </summary>
    public static Border Tile(string value, string label, string? detail = null, Brush? ink = null, Action? click = null)
    {
        var words = new StackPanel();
        words.Children.Add(new TextBlock
        {
            Text = label, FontSize = 12, FontWeight = FontWeights.Medium, Foreground = Ui.Colour("Muted"), TextTrimming = TextTrimming.CharacterEllipsis
        });
        var number = new TextBlock
        {
            Text = value, FontSize = 24, FontWeight = FontWeights.SemiBold, Foreground = ink ?? Ui.Colour("Ink"), Margin = new Thickness(0, 1, 0, 1),
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        System.Windows.Documents.Typography.SetNumeralAlignment(number, FontNumeralAlignment.Tabular);
        words.Children.Add(number);
        if (!string.IsNullOrEmpty(detail))
            words.Children.Add(new TextBlock { Text = detail, FontSize = 11.5, Foreground = Ui.Colour("Muted"), TextWrapping = TextWrapping.Wrap });
        var tile = Ui.Card(words, 14);
        tile.Margin = new Thickness(0, 0, 12, 12);
        if (click is not null)
        {
            // A tile that opens something shows its edge under the mouse, like a button.
            tile.Cursor = System.Windows.Input.Cursors.Hand;
            tile.MouseEnter += (_, _) => tile.BorderBrush = Ui.Colour("Faint");
            tile.MouseLeave += (_, _) => tile.BorderBrush = Ui.Colour("Line");
            tile.MouseLeftButtonUp += (_, _) => Ui.Try(click);
        }
        return tile;
    }

    /// <summary>A row of equal tiles that wraps onto two rows in a narrow window.</summary>
    public static UniformGrid Tiles(int columns, params UIElement[] tiles)
    {
        var grid = new UniformGrid { Columns = columns };
        foreach (var t in tiles) grid.Children.Add(t);
        return grid;
    }

    /// <summary>A heading inside a card.</summary>
    public static TextBlock Heading(string text) => new()
    {
        Text = text, FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = Ui.Colour("Ink"), Margin = new Thickness(0, 0, 0, 8)
    };

    /// <summary>"1 task" or "3 tasks".</summary>
    public static string Count(int n, string one, string many) => n == 1 ? $"1 {one}" : $"{n} {many}";
}
