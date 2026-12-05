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

    private static ImageSource Folder()
    {
        var group = new DrawingGroup();
        group.Children.Add(new GeometryDrawing(Fill("#E7A92F"), null,
            Geometry.Parse("M1,3 A2,2 0 0 1 3,1 L7,1 L9,3.4 L17,3.4 A2,2 0 0 1 19,5.4 L19,8 L1,8 Z")));
        group.Children.Add(new GeometryDrawing(Fill("#FFC94D"), null, new RectangleGeometry(new Rect(1, 5.5, 18, 12), 2, 2)));
        return Finish(group);
    }

    private static ImageSource Sheet(string colour, string tag)
    {
        var group = new DrawingGroup();
        group.Children.Add(new GeometryDrawing(Fill(colour), null, new RectangleGeometry(new Rect(0, 0, 24, 28), 5, 5)));
        if (tag.Length > 0)
        {
            var text = new FormattedText(tag, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal),
                tag.Length > 3 ? 7 : 8, Brushes.White, 1.0);
            group.Children.Add(new GeometryDrawing(Brushes.White, null,
                text.BuildGeometry(new Point((24 - text.Width) / 2, (28 - text.Height) / 2))));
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
