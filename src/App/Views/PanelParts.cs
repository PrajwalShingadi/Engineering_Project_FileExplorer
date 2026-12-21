using System.Windows.Input;

namespace ProjectFileTracker.Desktop;

/// <summary>
/// The small parts of the Instrument look that the Timesheet, Timeline, Emails, Search and the dialogs share
/// (docs/ui_plan.md, section 5): card title rows, outline status chips with a dot, project tags, hairline rows,
/// timeline nodes and squircle markers. Every corner is a <see cref="SquircleBorder"/>, and every colour is a key in
/// Theme.xaml.
/// </summary>
public static class PanelParts
{
    /// <summary>Text in the app's sans or mono face. Weights follow OpenType: 400 regular, 500 medium, 600 semibold.</summary>
    public static TextBlock Label(string text, double size = 13, string key = "Ink", int weight = 400, bool mono = false) => new()
    {
        Text = text, FontSize = size, Foreground = Ui.Colour(key), FontWeight = FontWeight.FromOpenTypeWeight(weight),
        FontFamily = Ui.Font(mono ? "MonoFont" : "UiFont"), TextTrimming = TextTrimming.CharacterEllipsis,
        VerticalAlignment = VerticalAlignment.Center
    };

    /// <summary>Figures that line up and change while you look: mono, tabular.</summary>
    public static TextBlock Mono(string text, double size = 12, string key = "Muted", int weight = 400)
    {
        var t = Label(text, size, key, weight, true);
        System.Windows.Documents.Typography.SetNumeralAlignment(t, FontNumeralAlignment.Tabular);
        return t;
    }

    /// <summary>The title of a card: 15, semibold.</summary>
    public static TextBlock Title(string text) => Label(text, 15, "Ink", 600);

    /// <summary>
    /// A card's title row: the title on the left, then anything that belongs to it (a legend, a count), and the
    /// card's own controls on the right.
    /// </summary>
    public static DockPanel Head(UIElement title, IEnumerable<UIElement>? left = null, IEnumerable<UIElement>? right = null)
    {
        var head = new DockPanel { LastChildFill = false };
        foreach (var r in (right ?? Array.Empty<UIElement>()).Reverse())
        {
            DockPanel.SetDock(r, Dock.Right);
            head.Children.Add(r);
        }
        DockPanel.SetDock(title, Dock.Left);
        head.Children.Add(title);
        foreach (var l in left ?? Array.Empty<UIElement>())
        {
            DockPanel.SetDock(l, Dock.Left);
            head.Children.Add(l);
        }
        return head;
    }

    /// <summary>A small squircle square in a colour: a legend key, a project hue, a dot on a line.</summary>
    public static SquircleBorder Swatch(string key, double size = 9) => new()
    {
        Width = size, Height = size, CornerRadius = new CornerRadius(size * 0.36), Background = Ui.Colour(key),
        VerticalAlignment = VerticalAlignment.Center
    };

    /// <summary>A glyph from the Windows icon font.</summary>
    public static TextBlock Glyph(string glyph, double size = 14, string key = "Muted") => new()
    {
        Text = glyph, FontFamily = Ui.Font("IconFont"), FontSize = size, Foreground = Ui.Colour(key), FontWeight = FontWeights.Normal,
        VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center
    };

    /// <summary>
    /// A status chip: an outline capsule, 26 high, with a 7 point squircle dot and a word ("Details not filled in").
    /// The outline is the word's colour, faded, so the chip reads by its word first and its colour second.
    /// </summary>
    /// <param name="ink">The key of the word, such as WarnInk.</param>
    /// <param name="dot">The key of the dot, such as Soon; no dot when null.</param>
    public static FrameworkElement Chip(string text, string ink = "Muted", string? dot = null, string? tip = null)
    {
        var words = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (dot is not null)
        {
            var d = Swatch(dot, 7);
            d.Margin = new Thickness(0, 0, 7, 0);
            words.Children.Add(d);
        }
        var label = Label(text, 12, ink, 500);
        words.Children.Add(label);
        var chip = new Grid
        {
            MinHeight = 26, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left, ToolTip = tip,
            SnapsToDevicePixels = true
        };
        chip.Children.Add(new SquircleBorder { Capsule = true, BorderBrush = Ui.Colour(ink), BorderThickness = 1, Opacity = 0.42 });
        chip.Children.Add(new SquircleBorder { Capsule = true, Padding = new Thickness(dot is null ? 11 : 10, 3, 11, 4), Child = words });
        return chip;
    }

    /// <summary>A chip in mono on a soft fill, for facts such as "72 files" or a path.</summary>
    public static SquircleBorder Fact(string text, string? tip = null) => new()
    {
        Capsule = true, Background = Ui.Colour("Sunk"), BorderBrush = Ui.Colour("LineSoft"), BorderThickness = 1,
        Padding = new Thickness(10, 3, 10, 4), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left,
        ToolTip = tip, Child = Mono(text, 11.5, "Muted")
    };

    /// <summary>
    /// Which project a row belongs to: the project's hue as a small squircle and its two-letter code in mono
    /// ("● SS"). General work has a dash in grey.
    /// </summary>
    public static StackPanel ProjectTag(string code, string hueKey, string? name)
    {
        var tag = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, ToolTip = name };
        tag.Children.Add(Swatch(hueKey, 9));
        var c = Mono(code, 11.5, "Muted", 500);
        c.Margin = new Thickness(6, 0, 0, 0);
        tag.Children.Add(c);
        return tag;
    }

    /// <summary>A hairline across a card, between rows.</summary>
    public static Border Hairline(string key = "LineSoft") => new() { Height = 1, Background = Ui.Colour(key), SnapsToDevicePixels = true };

    /// <summary>
    /// A node of a timeline: a 31 point squircle with an icon. The newest is filled in ink with the icon in the card's
    /// colour; the others are outlined with a hairline.
    /// </summary>
    public static SquircleBorder Node(string glyph, bool filled, double size = 31) => new()
    {
        Width = size, Height = size, CornerRadius = new CornerRadius(size * 0.32), VerticalAlignment = VerticalAlignment.Top,
        Background = Ui.Colour(filled ? "Ink" : "Surface"), BorderBrush = filled ? null : Ui.Colour("Line"), BorderThickness = filled ? 0 : 1,
        Child = Glyph(glyph, size * 0.42, filled ? "Surface" : "Muted")
    };

    /// <summary>An inner panel: sunk, radius 14.</summary>
    public static SquircleBorder Inset(UIElement child, Thickness padding) => new()
    {
        Background = Ui.Colour("Sunk"), BorderBrush = Ui.Colour("LineSoft"), BorderThickness = 1, CornerRadius = new CornerRadius(14),
        Padding = padding, Child = child
    };

    /// <summary>
    /// Something that can be clicked: a squircle that lights up under the mouse, with a hand cursor. The click comes
    /// on release, as with a button. <paramref name="rest"/> is the colour key it has when the mouse is elsewhere
    /// (none when empty), such as Chosen for the chosen row.
    /// </summary>
    public static HoverSquircle Hover(UIElement child, Action? click, string? tip = null, double radius = 10, string rest = "")
    {
        var holder = new HoverSquircle { Child = child, CornerRadius = new CornerRadius(radius), ToolTip = tip, Rest = rest };
        if (click is null) return holder;
        holder.Cursor = Cursors.Hand;
        holder.MouseLeftButtonUp += (_, e) => { e.Handled = true; Ui.Try(click); };
        return holder;
    }

    /// <summary>The words for a count with a unit, in mono: "12 entries".</summary>
    public static TextBlock Count(int n, string one, string many) => Mono(Glance.Count(n, one, many), 12, "Faint");

    /// <summary>An empty state: an icon, one sentence and, if given, one action.</summary>
    public static StackPanel Empty(string glyph, string sentence, Button? action = null)
    {
        var panel = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(24) };
        var icon = new SquircleBorder
        {
            Width = 44, Height = 44, CornerRadius = new CornerRadius(15), Background = Ui.Colour("Sunk"), BorderBrush = Ui.Colour("LineSoft"),
            BorderThickness = 1, HorizontalAlignment = HorizontalAlignment.Center, Child = Glyph(glyph, 18, "Faint")
        };
        panel.Children.Add(icon);
        var words = Label(sentence, 13, "Muted");
        words.TextWrapping = TextWrapping.Wrap;
        words.TextAlignment = TextAlignment.Center;
        words.MaxWidth = 420;
        words.Margin = new Thickness(0, 12, 0, 0);
        panel.Children.Add(words);
        if (action is not null)
        {
            action.HorizontalAlignment = HorizontalAlignment.Center;
            action.Margin = new Thickness(0, 14, 0, 0);
            panel.Children.Add(action);
        }
        return panel;
    }

    /// <summary>The project codes and hues of every project, by id, worked out once for a screen.</summary>
    public static Dictionary<long, (string Name, string Code, string Hue)> Projects(Tracker tracker) =>
        tracker.Projects.List().Select((p, i) => (p, i)).ToDictionary(x => x.p.Id, x => (x.p.Name, ProjectHues.Code(x.p.Name), ProjectHues.Key(x.i)));

    /// <summary>The tag of a project, or of general work when <paramref name="projectId"/> is null.</summary>
    public static StackPanel TagFor(Dictionary<long, (string Name, string Code, string Hue)> projects, long? projectId)
    {
        if (projectId is { } id && projects.TryGetValue(id, out var p)) return ProjectTag(p.Code, p.Hue, p.Name);
        return ProjectTag("–", "Faint", projectId is null ? "General" : "Removed project");
    }
}

/// <summary>
/// A squircle that lights up in the Hover colour under the mouse and goes back to its resting colour after: none, or
/// a key such as Chosen.
/// </summary>
public sealed class HoverSquircle : SquircleBorder
{
    private string _rest = "";

    public HoverSquircle()
    {
        Background = Brushes.Transparent;
        MouseEnter += (_, _) => Background = Ui.Colour("Hover");
        MouseLeave += (_, _) => Paint();
    }

    /// <summary>The colour key when the mouse is elsewhere; empty for none.</summary>
    public string Rest
    {
        get => _rest;
        set
        {
            _rest = value;
            Paint();
        }
    }

    private void Paint() => Background = _rest.Length > 0 ? Ui.Colour(_rest) : Brushes.Transparent;
}
