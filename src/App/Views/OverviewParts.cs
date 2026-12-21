using System.Windows.Documents;
using System.Windows.Input;

namespace ProjectFileTracker.Desktop;

/// <summary>
/// A row of cards that share the width by weight, 14 px apart, each line as tall as its tallest card. When the row is
/// narrower than its cards' least widths, it breaks into lines, and each line shares its width the same way.
/// </summary>
public sealed class CardRow : Panel
{
    private readonly List<(double Weight, double Min)> _sizes = new();

    public double Gap { get; set; } = 14;

    /// <summary>Adds a card that takes <paramref name="weight"/> of the width and never less than <paramref name="min"/>.</summary>
    public CardRow Add(UIElement card, double weight = 1, double min = 0)
    {
        _sizes.Add((weight, min));
        Children.Add(card);
        return this;
    }

    private (double Weight, double Min) SizeOf(int i) => i < _sizes.Count ? _sizes[i] : (1, 0);

    /// <summary>The cards of each line, as indexes, for a width.</summary>
    private List<List<int>> Lines(double width)
    {
        var lines = new List<List<int>>();
        var line = new List<int>();
        double used = 0;
        for (var i = 0; i < Children.Count; i++)
        {
            if (Children[i].Visibility == Visibility.Collapsed) continue;
            var min = SizeOf(i).Min;
            if (line.Count > 0 && used + Gap + min > width)
            {
                lines.Add(line);
                line = new List<int>();
                used = 0;
            }
            used += (line.Count > 0 ? Gap : 0) + min;
            line.Add(i);
        }
        if (line.Count > 0) lines.Add(line);
        return lines;
    }

    /// <summary>The widths of a line's cards: by weight, but none under its least width.</summary>
    private double[] Widths(List<int> line, double width)
    {
        var room = Math.Max(0, width - Gap * (line.Count - 1));
        var widths = new double[line.Count];
        var fixedAt = new bool[line.Count];
        while (true)
        {
            var free = room - Enumerable.Range(0, line.Count).Where(k => fixedAt[k]).Sum(k => widths[k]);
            var weights = Enumerable.Range(0, line.Count).Where(k => !fixedAt[k]).Sum(k => SizeOf(line[k]).Weight);
            var changed = false;
            for (var k = 0; k < line.Count; k++)
            {
                if (fixedAt[k]) continue;
                var (weight, min) = SizeOf(line[k]);
                widths[k] = weights > 0 ? free * weight / weights : 0;
                if (widths[k] < min)
                {
                    widths[k] = min;
                    fixedAt[k] = changed = true;
                }
            }
            if (!changed) return widths;
        }
    }

    private double WidthFor(Size available) => double.IsInfinity(available.Width)
        ? Enumerable.Range(0, Children.Count).Sum(i => Math.Max(SizeOf(i).Min, 300)) + Gap * Math.Max(0, Children.Count - 1)
        : available.Width;

    protected override Size MeasureOverride(Size available)
    {
        var width = WidthFor(available);
        double height = 0;
        var lines = Lines(width);
        foreach (var line in lines)
        {
            var widths = Widths(line, width);
            double tallest = 0;
            for (var k = 0; k < line.Count; k++)
            {
                Children[line[k]].Measure(new Size(widths[k], double.PositiveInfinity));
                tallest = Math.Max(tallest, Children[line[k]].DesiredSize.Height);
            }
            height += tallest;
        }
        height += Gap * Math.Max(0, lines.Count - 1);
        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size final)
    {
        double y = 0;
        foreach (var line in Lines(final.Width))
        {
            var widths = Widths(line, final.Width);
            var tallest = line.Max(i => Children[i].DesiredSize.Height);
            double x = 0;
            for (var k = 0; k < line.Count; k++)
            {
                Children[line[k]].Arrange(new Rect(x, y, widths[k], tallest));
                x += widths[k] + Gap;
            }
            y += tallest + Gap;
        }
        for (var i = 0; i < Children.Count; i++)
            if (Children[i].Visibility == Visibility.Collapsed) Children[i].Arrange(new Rect());
        return final;
    }
}

/// <summary>
/// A list that scrolls inside a card: it asks for no more than <see cref="Cap"/> of height, so a long list does not make
/// its row of cards taller, and shows as much as the row gives it.
/// </summary>
public sealed class FillScroll : ScrollViewer
{
    public double Cap { get; set; } = 240;

    public FillScroll()
    {
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
        Focusable = false;
    }

    protected override Size MeasureOverride(Size constraint)
    {
        var size = base.MeasureOverride(new Size(constraint.Width, double.PositiveInfinity));
        return new Size(size.Width, Math.Min(size.Height, Math.Min(Cap, constraint.Height)));
    }
}

/// <summary>The small parts the Overview is built from: text, tiles, fact rows, legends and empty states.</summary>
internal static class Parts
{
    public static TextBlock Label(string text, double size, string key, int weight = 400, bool mono = false) => new()
    {
        Text = text, FontSize = size, Foreground = Ui.Colour(key), FontWeight = FontWeight.FromOpenTypeWeight(weight),
        FontFamily = Ui.Font(mono ? "MonoFont" : "UiFont"), TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center
    };

    /// <summary>A big figure with a smaller unit after it: "14 h 30 min" and " this week · 36% of 40 h", or "38" and "%".</summary>
    public static TextBlock Figure(string big, string small, double bigSize = 30, double smallSize = 16)
    {
        var text = new TextBlock { FontFamily = Ui.Font("UiFont"), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        Typography.SetNumeralAlignment(text, FontNumeralAlignment.Tabular);
        text.Inlines.Add(new Run(big) { FontSize = bigSize, FontWeight = FontWeight.FromOpenTypeWeight(650), Foreground = Ui.Colour("Ink") });
        if (small.Length > 0)
            text.Inlines.Add(new Run(small) { FontSize = smallSize, FontWeight = FontWeights.Medium, Foreground = Ui.Colour("Muted") });
        return text;
    }

    /// <summary>
    /// A tile, read like an instrument (docs/ui_plan.md, section 5): title and subtitle, the dot read-out, a chart, and a
    /// foot with a label on the left and the value on the right in its state colour. A click on the tile opens what it
    /// counts; a click on a mark of its chart opens that mark.
    /// </summary>
    public static SquircleBorder Tile(string title, string sub, DotFigure figure, UIElement chart, string footLeft, string footRight,
        string footKey, Action? click, double chartHeight = 92)
    {
        var stack = new StackPanel();
        stack.Children.Add(Label(title, 14, "Ink", 600));
        var s = Label(sub, 12, "Faint");
        s.Margin = new Thickness(0, 1, 0, 0);
        s.ToolTip = sub;
        stack.Children.Add(s);
        figure.Caption = title;
        figure.HorizontalAlignment = HorizontalAlignment.Left;
        // A figure too wide for a narrow tile is drawn smaller, never cut.
        var fit = new Viewbox { Child = figure, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom };
        stack.Children.Add(new Grid { Height = 58, Margin = new Thickness(0, 16, 0, 0), Children = { fit } });
        if (chart is FrameworkElement fe) fe.VerticalAlignment = VerticalAlignment.Bottom;
        stack.Children.Add(new Grid { Height = chartHeight, Margin = new Thickness(0, 14, 0, 0), Children = { chart } });
        var foot = new DockPanel { Margin = new Thickness(0, 14, 0, 0) };
        var right = Label(footRight, 12, footKey, 600);
        right.Margin = new Thickness(8, 0, 0, 0);
        DockPanel.SetDock(right, Dock.Right);
        foot.Children.Add(right);
        var left = Label(footLeft, 12, "Muted");
        left.ToolTip = footLeft;
        foot.Children.Add(left);
        stack.Children.Add(foot);
        var card = Ui.Card(stack, 0);
        card.Padding = new Thickness(20, 18, 20, 16);
        if (click is not null) Clickable(card, click, "Click to open");
        return card;
    }

    /// <summary>An element that opens something: a hand cursor, a tip and a click.</summary>
    public static void Clickable(FrameworkElement element, Action click, string? tip = null)
    {
        element.Cursor = Cursors.Hand;
        if (tip is not null && element.ToolTip is null) element.ToolTip = tip;
        element.MouseLeftButtonUp += (_, e) =>
        {
            if (e.Handled) return;
            e.Handled = true;
            Ui.Try(click);
        };
    }

    /// <summary>
    /// A row inside a card, from edge to edge, with a hairline above it (none above the first) and a hover colour when it
    /// opens something.
    /// </summary>
    public static Border Row(UIElement content, bool first, Action? click, Thickness padding, string? tip = null)
    {
        var row = new Border
        {
            Child = content, Padding = padding, Background = Brushes.Transparent, BorderBrush = Ui.Colour("LineSoft"),
            BorderThickness = new Thickness(0, first ? 0 : 1, 0, 0)
        };
        if (click is null) return row;
        row.MouseEnter += (_, _) => row.Background = Ui.Colour("Hover");
        row.MouseLeave += (_, _) => row.Background = Brushes.Transparent;
        Clickable(row, click, tip ?? "Click to open");
        return row;
    }

    /// <summary>A name on the left and a value on the right, over a hairline (the facts of a project card).</summary>
    public static Border Fact(string name, string value, string key, bool mono = false)
    {
        var row = new DockPanel { Margin = new Thickness(0, 5, 0, 5) };
        var v = Label(value, 12, key, 500, mono);
        v.Margin = new Thickness(10, 0, 0, 0);
        v.ToolTip = value;
        DockPanel.SetDock(v, Dock.Right);
        row.Children.Add(v);
        row.Children.Add(Label(name, 12, "Muted"));
        return new Border { BorderBrush = Ui.Colour("LineSoft"), BorderThickness = new Thickness(0, 1, 0, 0), Child = row };
    }

    /// <summary>A small squircle swatch for a legend: filled in a colour, or an outline.</summary>
    public static SquircleBorder Swatch(string key, bool outline = false, double size = 9) => new()
    {
        Width = size, Height = size, CornerRadius = new CornerRadius(size * 0.38), Margin = new Thickness(0, 0, 6, 0),
        VerticalAlignment = VerticalAlignment.Center,
        Background = outline ? Ui.Colour("Surface") : Ui.Colour(key), BorderBrush = outline ? Ui.Colour(key) : null, BorderThickness = outline ? 1.5 : 0
    };

    /// <summary>A legend: swatches or line samples with their words, side by side.</summary>
    public static StackPanel Legend(params (UIElement Mark, string Word)[] items)
    {
        var legend = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        foreach (var (mark, word) in items)
        {
            legend.Children.Add(mark);
            var l = Label(word, 12, "Muted");
            l.Margin = new Thickness(0, 0, 14, 0);
            legend.Children.Add(l);
        }
        return legend;
    }

    public static UIElement LegendLine(string key, bool dashed) => new System.Windows.Shapes.Line
    {
        X1 = 0, X2 = 16, Y1 = 0, Y2 = 0, Stroke = Ui.Colour(key), StrokeThickness = 2, Margin = new Thickness(0, 0, 6, 0),
        StrokeDashArray = dashed ? new DoubleCollection { 2, 1.5 } : null, VerticalAlignment = VerticalAlignment.Center
    };

    /// <summary>A card's title row with a title, an optional legend after it, and something on the right.</summary>
    public static SquircleBorder Card(string title, UIElement? legend, UIElement? right, UIElement content, Thickness inset)
    {
        var head = new DockPanel { Margin = new Thickness(22, 18, 22, 0), MinHeight = 30, LastChildFill = false };
        if (right is not null)
        {
            if (right is FrameworkElement r) r.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(right, Dock.Right);
            head.Children.Add(right);
        }
        var t = Label(title, 15, "Ink", 600);
        t.FontFamily = Ui.Font("DisplayFont");
        DockPanel.SetDock(t, Dock.Left);
        head.Children.Add(t);
        if (legend is not null)
        {
            DockPanel.SetDock(legend, Dock.Left);
            head.Children.Add(legend);
        }
        if (content is FrameworkElement c) c.Margin = inset;
        var body = new DockPanel();
        DockPanel.SetDock(head, Dock.Top);
        body.Children.Add(head);
        body.Children.Add(content);
        return Ui.Card(body, 0);
    }

    /// <summary>A faint note for the right of a title row, such as "4 items".</summary>
    public static TextBlock Note(string text) => Label(text, 12, "Faint");

    /// <summary>An empty state: an icon, one sentence and, if given, one action.</summary>
    public static StackPanel Empty(string glyph, string sentence, string? action = null, Action? click = null)
    {
        var stack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 18, 12, 18) };
        stack.Children.Add(new TextBlock
        {
            Text = glyph, FontFamily = Ui.Font("IconFont"), FontSize = 20, Foreground = Ui.Colour("Faint"), HorizontalAlignment = HorizontalAlignment.Center
        });
        stack.Children.Add(new TextBlock
        {
            Text = sentence, FontSize = 12.5, Foreground = Ui.Colour("Muted"), TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center,
            Margin = new Thickness(0, 8, 0, 0), MaxWidth = 300, HorizontalAlignment = HorizontalAlignment.Center
        });
        if (action is not null && click is not null)
        {
            var button = Ui.CapsuleButton(action, click, small: true);
            button.Margin = new Thickness(0, 10, 0, 0);
            button.HorizontalAlignment = HorizontalAlignment.Center;
            stack.Children.Add(button);
        }
        return stack;
    }

    /// <summary>A small empty note inside a tile's chart area.</summary>
    public static TextBlock TileEmpty(string sentence) => new()
    {
        Text = sentence, FontSize = 12, Foreground = Ui.Colour("Faint"), TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Bottom,
        Margin = new Thickness(0, 0, 0, 4)
    };

    /// <summary>The day a figure is for, as charts take it.</summary>
    public static DateTime At(DateOnly d) => d.ToDateTime(TimeOnly.MinValue);

    /// <summary>"Mon 14 – Sun 20 Dec", or with both months when the week spans two.</summary>
    public static string Week(DateOnly from, DateOnly to) =>
        from.ToString(from.Month == to.Month ? "ddd d" : "ddd d MMM", ChartText.Words) + " \u2013 " + to.ToString("ddd d MMM", ChartText.Words);

    /// <summary>"14:30": hours and minutes, as the time tile reads.</summary>
    public static string Clock(int minutes) => $"{minutes / 60}:{minutes % 60:00}";

    /// <summary>The planned percent on a day, straight between the corners of the planned line.</summary>
    public static double? PlannedAt(IReadOnlyList<ProjectFileTracker.Core.Services.PlanPoint> curve, DateOnly day)
    {
        if (curve.Count == 0) return null;
        if (day <= curve[0].Date) return curve[0].Percent;
        for (var i = 1; i < curve.Count; i++)
        {
            if (day > curve[i].Date) continue;
            var (a, b) = (curve[i - 1], curve[i]);
            var span = b.Date.DayNumber - a.Date.DayNumber;
            return span <= 0 ? b.Percent : a.Percent + (b.Percent - a.Percent) * (day.DayNumber - a.Date.DayNumber) / span;
        }
        return curve[^1].Percent;
    }

    /// <summary>A milestone's state on the charts, one to one from the schedule's.</summary>
    public static MilestoneMark Mark(MilestoneState state) => state switch
    {
        MilestoneState.Reached => MilestoneMark.Reached,
        MilestoneState.Late => MilestoneMark.Late,
        MilestoneState.DueSoon => MilestoneMark.DueSoon,
        _ => MilestoneMark.Coming
    };

    /// <summary>A milestone as the charts draw it, or null when it has no date to stand on.</summary>
    public static ChartMilestone? Milestone(Milestone m, DateOnly today, string? prefix = null)
    {
        var date = m.ReachedDate ?? m.TargetDate;
        if (date is not { } d) return null;
        var state = Mark(ChartService.State(m, today));
        var name = prefix is null ? m.Name : $"{prefix} · {m.Name}";
        var words = name.Split(' ');
        return new ChartMilestone(m.Id, name, At(d), state, prefix is null && words.Length > 1 ? words[0] : null);
    }

    /// <summary>Where a milestone stands, in words for a tile's foot: "3 days late", "Due today", "Due 4 Jan".</summary>
    public static (string Text, string Key) When(Milestone m, DateOnly today)
    {
        if (m.ReachedDate is { } r) return ("Reached " + ChartText.Day(At(r)), "Ok");
        if (m.TargetDate is not { } d) return ("No target date", "Muted");
        var days = d.DayNumber - today.DayNumber;
        return days switch
        {
            < -1 => ($"{-days} days late", "LateInk"),
            -1 => ("1 day late", "LateInk"),
            0 => ("Due today", "WarnInk"),
            1 => ("Due tomorrow", "WarnInk"),
            <= 14 => ($"Due in {days} days", "WarnInk"),
            _ => ("Due " + ChartText.Day(At(d)), "Ink")
        };
    }

    /// <summary>The status chip of a "needs attention" item, from its words.</summary>
    public static SquircleBorder AttentionChip(AttentionItem item)
    {
        var why = item.Why;
        var state = why.Contains("late") ? "late"
            : why.StartsWith("Due today") || why.StartsWith("Due tomorrow") || why.StartsWith("In ") || why.StartsWith("Details") ? "soon"
            : why.StartsWith("All its tasks") ? "ok" : "plain";
        var text = why.StartsWith("Milestone late: target was ") ? "Late, target " + why["Milestone late: target was ".Length..]
            : why.StartsWith("All its tasks") ? "Ready to mark reached" : why;
        var chip = Ui.StatusChip(text, state);
        chip.ToolTip = why;
        chip.Margin = new Thickness(10, 0, 0, 0);
        return chip;
    }

    public static string Kind(TargetType type) => type switch
    {
        TargetType.Task => "Task", TargetType.Milestone => "Milestone", TargetType.Email => "Mail", TargetType.File => "File",
        TargetType.Folder => "Folder", TargetType.DatedEvent => "Date", _ => "Project"
    };
}
