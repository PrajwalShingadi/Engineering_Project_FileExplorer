using System.Globalization;

namespace ProjectFileTracker.Desktop;

/// <summary>
/// File, folder and drive pictures, drawn by the app so that it needs no image files. Folders and drives take their
/// colours from the theme (the drawn folder of the Overview, docs/ui_plan.md section 5). Files keep one colour per
/// kind, the same in both themes, as a file's kind is read at a glance by its colour.
/// </summary>
public static class Icons
{
    // The kind colours: a fixed set, kept here and nowhere else.
    private const string MailColour = "#2F80ED", PdfColour = "#D64545", WordColour = "#3563E9", ExcelColour = "#1E8E5A",
        PowerPointColour = "#D97706", DrawingColour = "#7A52CC", ImageColour = "#0E9AA7", ArchiveColour = "#8A6D3B",
        MediaColour = "#C2417C", TextColour = "#667085", OtherColour = "#98A1B3";

    private static readonly Dictionary<KindInfo, ImageSource> Made = new();
    private static readonly Dictionary<(string What, bool Dark), ImageSource> Themed = new();

    public static ImageSource For(KindInfo kind)
    {
        if (kind.Kind == ItemKind.Folder) return Folder(true);
        if (!Made.TryGetValue(kind, out var image)) Made[kind] = image = Sheet(Colour(kind.Kind), kind.Tag);
        return image;
    }

    public static Image Picture(KindInfo kind, double width, double height) => new() { Source = For(kind), Width = width, Height = height };

    private static string Colour(ItemKind kind) => kind switch
    {
        ItemKind.Mail => MailColour,
        ItemKind.Pdf => PdfColour,
        ItemKind.Word => WordColour,
        ItemKind.Excel => ExcelColour,
        ItemKind.PowerPoint => PowerPointColour,
        ItemKind.Drawing => DrawingColour,
        ItemKind.Image => ImageColour,
        ItemKind.Archive => ArchiveColour,
        ItemKind.Media => MediaColour,
        ItemKind.Text => TextColour,
        _ => OtherColour
    };

    private static Brush Fill(string colour)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(colour));
        brush.Freeze();
        return brush;
    }

    /// <summary>A frozen copy of a theme colour, so that a frozen picture can hold it.</summary>
    private static Brush Theme(string key, double alpha = 1)
    {
        var c = ((SolidColorBrush)Ui.Colour(key)).Color;
        var brush = new SolidColorBrush(Color.FromArgb((byte)Math.Round(c.A * alpha), c.R, c.G, c.B));
        brush.Freeze();
        return brush;
    }

    private static Geometry Frozen(Geometry g)
    {
        if (g.CanFreeze) g.Freeze();
        return g;
    }

    // The drawn folder, on a 78 × 60 grid (the same as Charts/FolderIcon): a back plate with its tab, a sheet of paper
    // when it holds files, a front plate shading from top to foot, and a thin highlight along its top edge.
    private static readonly Geometry FolderBack = Frozen(Geometry.Parse(
        "M6 8c0-3.3 2.7-6 6-6h14.5c2 0 3.3.6 4.6 2l3 3.2c1.1 1.2 2.3 1.8 4 1.8H66c3.3 0 6 2.7 6 6v34c0 3.3-2.7 6-6 6H12c-3.3 0-6-2.7-6-6z"));
    private static readonly Geometry FolderFront = Squircle.Shape(new Rect(2, 14.5, 74, 43.5), 6.5);
    private static readonly Geometry FolderSheet = Squircle.Shape(new Rect(12, 9, 52, 30), 4);

    /// <summary>
    /// The drawn folder in the theme's colours. With files, a sheet of paper shows; an empty folder is drawn faded,
    /// without it. Made again for the other theme.
    /// </summary>
    public static ImageSource Folder(bool hasFiles)
    {
        var id = (hasFiles ? "folder" : "empty", Themes.Dark);
        if (Themed.TryGetValue(id, out var made)) return made;
        var group = new DrawingGroup();
        // The full grid, so that every folder picture has the same size and lines up.
        group.Children.Add(new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0, 0, 78, 60))));
        var inside = new DrawingGroup { Opacity = hasFiles ? 1 : 0.45 };
        inside.Children.Add(new GeometryDrawing(Theme("FolderBack"), null, FolderBack));
        if (hasFiles)
        {
            inside.Children.Add(new GeometryDrawing(Theme("Paper"), null, FolderSheet));
            var line = new Pen(Theme("PaperLine"), 2.4) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            line.Freeze();
            inside.Children.Add(new GeometryDrawing(null, line, Frozen(new LineGeometry(new Point(18, 17), new Point(46, 17)))));
        }
        var front = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        var top = ((SolidColorBrush)Ui.Colour("FolderTop")).Color;
        var bottom = ((SolidColorBrush)Ui.Colour("FolderBottom")).Color;
        front.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(top.A * 0.96), top.R, top.G, top.B), 0));
        front.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(bottom.A * 0.98), bottom.R, bottom.G, bottom.B), 1));
        front.Freeze();
        inside.Children.Add(new GeometryDrawing(front, null, FolderFront));
        var lip = new DrawingGroup { ClipGeometry = FolderFront };
        var highlight = new Pen(Theme("Paper", Themes.Dark ? 0.14 : 0.9), 1.6);
        highlight.Freeze();
        lip.Children.Add(new GeometryDrawing(null, highlight, Frozen(new LineGeometry(new Point(2, 15.3), new Point(76, 15.3)))));
        inside.Children.Add(lip);
        group.Children.Add(inside);
        return Themed[id] = Finish(group);
    }

    /// <summary>A drive: a squircle body with a slot and a small lamp, in the theme's folder colours.</summary>
    public static ImageSource Drive()
    {
        var id = ("drive", Themes.Dark);
        if (Themed.TryGetValue(id, out var made)) return made;
        var group = new DrawingGroup();
        group.Children.Add(new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0, 0, 78, 60))));
        var body = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        body.GradientStops.Add(new GradientStop(((SolidColorBrush)Ui.Colour("FolderTop")).Color, 0));
        body.GradientStops.Add(new GradientStop(((SolidColorBrush)Ui.Colour("FolderBack")).Color, 1));
        body.Freeze();
        group.Children.Add(new GeometryDrawing(body, null, Squircle.Shape(new Rect(4, 14, 70, 36), 10)));
        var slot = new Pen(Theme("PaperLine"), 3) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        slot.Freeze();
        group.Children.Add(new GeometryDrawing(null, slot, Frozen(new LineGeometry(new Point(16, 32), new Point(44, 32)))));
        group.Children.Add(new GeometryDrawing(Theme("Ok"), null, Squircle.Shape(new Rect(56, 28, 8, 8), 2.9)));
        return Themed[id] = Finish(group);
    }

    /// <summary>A sheet with its top corner folded over, in the colour of its kind, with the kind's tag on it.</summary>
    private static ImageSource Sheet(string colour, string tag)
    {
        var group = new DrawingGroup();
        group.Children.Add(new GeometryDrawing(Fill(colour), null,
            Geometry.Parse("M4,0 L16,0 L24,8 L24,24 C24,26.4 22.4,28 20,28 L4,28 C1.6,28 0,26.4 0,24 L0,4 C0,1.6 1.6,0 4,0 Z")));
        // The folded corner, a lighter shade of the sheet.
        group.Children.Add(new GeometryDrawing(new SolidColorBrush(Color.FromArgb(0x70, 0xFF, 0xFF, 0xFF)), null,
            Geometry.Parse("M16,0 L16,5.5 C16,6.9 17.1,8 18.5,8 L24,8 Z")));
        if (tag.Length > 0)
        {
            var text = new FormattedText(tag, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface(Ui.Font("UiFont"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal),
                tag.Length > 3 ? 7.5 : 8.5, Brushes.White, 1.0);
            group.Children.Add(new GeometryDrawing(Brushes.White, null,
                text.BuildGeometry(new Point((24 - text.Width) / 2, 26 - text.Height))));
        }
        return Finish(group);
    }

    private static ImageSource Finish(Drawing drawing)
    {
        var image = new DrawingImage(drawing);
        image.Freeze();
        return image;
    }
}
