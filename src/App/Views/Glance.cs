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
        "In progress" or "Under way" => (Ui.Colour("ReceivedInk"), Ui.Colour("ReceivedSoft")),
        "Overdue" or "Late" or "Behind" => (LateInk, Ui.Colour("LateSoft")),
        _ when Soon(state) => (Ui.Colour("WarnInk"), Ui.Colour("WarnSoft")),
        _ => (Ui.Colour("Muted"), Ui.Colour("LineSoft"))
    };

    private static bool Soon(string state) => state is "Today" or "Due soon" or "Next 7 days" or "Waiting on others";

    /// <summary>
    /// The colour of a bar in a state. Amber for due soon is brighter than its words, which must stay dark enough
    /// to read; the other states use their ink.
    /// </summary>
    public static Brush Fill(string state) => Soon(state) ? Ui.Colour("WarnFill") : Colours(state).Ink;

    /// <summary>A rounded label, such as a status.</summary>
    public static Border Chip(string text, string? state = null, double size = 11)
    {
        var (ink, soft) = Colours(state ?? text);
        return new Border
        {
            Background = soft, CornerRadius = new CornerRadius(4), Padding = new Thickness(6, 1, 6, 2), Margin = new Thickness(0, 0, 6, 0),
            VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left,
            // In the mono font, like the tag on a valve and the badges on the map. Its i and l stay apart at this size.
            Child = new TextBlock { Text = text, FontFamily = Ui.Font("MonoFont"), FontSize = size - 0.5, FontWeight = FontWeights.Medium, Foreground = ink }
        };
    }

    /// <summary>
    /// A slim bar filled to a percentage, with an optional mark where it should be by today. Square-ended, like a length
    /// of pipe filling up.
    /// </summary>
    public static Grid Bar(double percent, Brush fill, double height = 6, double? planned = null)
    {
        var share = Math.Clamp(percent / 100, 0, 1);
        var bar = new Grid { Height = height, Margin = new Thickness(0, 4, 0, 4), ClipToBounds = false };
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(share, GridUnitType.Star) });
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1 - share, GridUnitType.Star) });
        var track = new Border { Background = Ui.Colour("LineSoft"), CornerRadius = new CornerRadius(2) };
        Grid.SetColumnSpan(track, 2);
        bar.Children.Add(track);
        bar.Children.Add(new Border { Background = fill, CornerRadius = new CornerRadius(2) });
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
    /// A tile, read like a gauge: what it counts on top, the figure large under it, and a line of detail. A figure that
    /// is bad news (<paramref name="ink"/>) also lights a band along the top of its tile, like an alarm lamp. Tiles sit
    /// side by side in one card (<see cref="Strip"/>), with a hairline between them. Clicking a tile does
    /// <paramref name="click"/>, if given. The words are, in order: label, number, detail.
    /// </summary>
    public static Border Tile(string value, string label, string? detail = null, Brush? ink = null, Action? click = null)
    {
        var words = new StackPanel { Margin = new Thickness(18, 12, 16, 15) };
        words.Children.Add(new TextBlock
        {
            Text = label, FontFamily = Ui.Font("DisplayFont"), FontSize = 14, FontWeight = FontWeights.Medium, Foreground = Ui.Colour("Muted"),
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        var number = new TextBlock
        {
            Text = value, FontFamily = Ui.Font("FigureFont"), FontSize = 38, FontWeight = FontWeights.SemiBold, Foreground = ink ?? Ui.Colour("Ink"),
            Margin = new Thickness(0, -1, 0, 1), TextTrimming = TextTrimming.CharacterEllipsis
        };
        System.Windows.Documents.Typography.SetNumeralAlignment(number, FontNumeralAlignment.Tabular);
        words.Children.Add(number);
        if (!string.IsNullOrEmpty(detail))
            words.Children.Add(new TextBlock { Text = detail, FontSize = 11.5, Foreground = Ui.Colour("Muted"), TextWrapping = TextWrapping.Wrap });
        var band = new Border { Height = 3, Background = ink ?? Brushes.Transparent };
        var body = new DockPanel();
        DockPanel.SetDock(band, Dock.Top);
        body.Children.Add(band);
        body.Children.Add(words);
        var tile = new Border { Child = body, Background = Brushes.Transparent, BorderBrush = Ui.Colour("Line"), Tag = band };
        if (click is not null)
        {
            // A tile that opens something lights up under the mouse, like a button.
            tile.Cursor = System.Windows.Input.Cursors.Hand;
            tile.MouseEnter += (_, _) => tile.Background = Ui.Colour("Hover");
            tile.MouseLeave += (_, _) => tile.Background = Brushes.Transparent;
            tile.MouseLeftButtonUp += (_, _) => Ui.Try(click);
        }
        return tile;
    }

    /// <summary>The words of a tile: label, figure, detail.</summary>
    public static StackPanel Words(Border tile) => (StackPanel)((DockPanel)tile.Child).Children[1];

    /// <summary>The figure of a tile.</summary>
    public static TextBlock Figure(Border tile) => (TextBlock)Words(tile).Children[1];

    /// <summary>Tiles side by side in one card, with a hairline between them.</summary>
    public static Border Strip(Grid holder, IReadOnlyList<Border> tiles)
    {
        holder.Children.Clear();
        holder.ColumnDefinitions.Clear();
        for (var i = 0; i < tiles.Count; i++)
        {
            holder.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var tile = tiles[i];
            Grid.SetColumn(tile, i);
            tile.Margin = new Thickness(0);
            tile.BorderThickness = new Thickness(i == 0 ? 0 : 1, 0, 0, 0);
            // The corners of the card, so that a lit tile or its band does not poke out of them.
            double first = i == 0 ? 7 : 0, last = i == tiles.Count - 1 ? 7 : 0;
            tile.CornerRadius = new CornerRadius(first, last, last, first);
            if (tile.Tag is Border band) band.CornerRadius = new CornerRadius(first, last, 0, 0);
            holder.Children.Add(tile);
        }
        return (Border)holder.Parent;
    }

    /// <summary>A heading inside a card.</summary>
    public static TextBlock Heading(string text) => new()
    {
        Text = text, FontFamily = Ui.Font("DisplayFont"), FontSize = 16, FontWeight = FontWeights.SemiBold, Foreground = Ui.Colour("Ink"),
        Margin = new Thickness(0, 0, 0, 10)
    };

    /// <summary>"1 task" or "3 tasks".</summary>
    public static string Count(int n, string one, string many) => n == 1 ? $"1 {one}" : $"{n} {many}";
}
