using System.Globalization;

namespace ProjectFileTracker.Desktop;

/// <summary>File and folder pictures, drawn by the app so that it needs no image files.</summary>
public static class Icons
{
    private static readonly Dictionary<KindInfo, ImageSource> Made = new();

    public static ImageSource For(KindInfo kind)
    {
        if (!Made.TryGetValue(kind, out var image)) Made[kind] = image = kind.Kind == ItemKind.Folder ? Folder() : Sheet(Colour(kind.Kind), kind.Tag);
        return image;
    }

    public static Image Picture(KindInfo kind, double width, double height) => new() { Source = For(kind), Width = width, Height = height };

    private static string Colour(ItemKind kind) => kind switch
    {
        ItemKind.Mail => "#2F80ED",
        ItemKind.Pdf => "#D64545",
        ItemKind.Word => "#3563E9",
        ItemKind.Excel => "#1E8E5A",
        ItemKind.PowerPoint => "#D97706",
        ItemKind.Drawing => "#7A52CC",
        ItemKind.Image => "#0E9AA7",
        ItemKind.Archive => "#8A6D3B",
        ItemKind.Media => "#C2417C",
        ItemKind.Text => "#667085",
        _ => "#98A1B3"
    };

    private static Brush Fill(string colour) => new SolidColorBrush((Color)ColorConverter.ConvertFromString(colour));

    /// <summary>
    /// A folder in slate blue, the same in both themes: a back with its tab, and a front with a lighter lip along the
    /// top, so that it reads as solid at 16 points.
    /// </summary>
    private static ImageSource Folder()
    {
        var group = new DrawingGroup();
        group.Children.Add(new GeometryDrawing(Fill("#3F6690"), null,
            Geometry.Parse("M1,3 A2,2 0 0 1 3,1 L7.2,1 L9.4,3.2 L17,3.2 A2,2 0 0 1 19,5.2 L19,8 L1,8 Z")));
        group.Children.Add(new GeometryDrawing(Fill("#5B88B9"), null, new RectangleGeometry(new Rect(1, 5.2, 18, 12.6), 1.8, 1.8)));
        group.Children.Add(new GeometryDrawing(Fill("#7FA6D1"), null, new RectangleGeometry(new Rect(1, 5.2, 18, 1.6), 0.8, 0.8)));
        return Finish(group);
    }

    /// <summary>A sheet with its top corner folded over, in the colour of its kind, with the kind's tag on it.</summary>
    private static ImageSource Sheet(string colour, string tag)
    {
        var group = new DrawingGroup();
        group.Children.Add(new GeometryDrawing(Fill(colour), null,
            Geometry.Parse("M3,0 L16,0 L24,8 L24,25 A3,3 0 0 1 21,28 L3,28 A3,3 0 0 1 0,25 L0,3 A3,3 0 0 1 3,0 Z")));
        // The folded corner, a lighter shade of the sheet.
        group.Children.Add(new GeometryDrawing(new SolidColorBrush(Color.FromArgb(0x70, 0xFF, 0xFF, 0xFF)), null,
            Geometry.Parse("M16,0 L16,6 A2,2 0 0 0 18,8 L24,8 Z")));
        if (tag.Length > 0)
        {
            var text = new FormattedText(tag, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface(Ui.Font("DisplayFont"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal),
                tag.Length > 3 ? 8 : 9, Brushes.White, 1.0);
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
