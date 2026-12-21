namespace ProjectFileTracker.Desktop;

/// <summary>
/// A drawn folder (Overview and map nodes): a back plate with its tab, a sheet of paper with two lines when the folder
/// holds files, a translucent front plate shading from top to foot, and a thin highlight along its top edge. An empty
/// folder has no sheet and is drawn faded. Drawn on a 78 × 60 grid and scaled evenly to any size.
/// </summary>
public sealed class FolderIcon : ChartElement
{
    private const double GridWidth = 78, GridHeight = 60;
    private static readonly Geometry Back = Frozen(Geometry.Parse(
        "M6 8c0-3.3 2.7-6 6-6h14.5c2 0 3.3.6 4.6 2l3 3.2c1.1 1.2 2.3 1.8 4 1.8H66c3.3 0 6 2.7 6 6v34c0 3.3-2.7 6-6 6H12c-3.3 0-6-2.7-6-6z"));
    private static readonly Geometry Front = Squircle.Shape(new Rect(2, 20, 74, 38), 6.5);
    private static readonly Geometry Sheet = Squircle.Shape(new Rect(12, 7, 52, 30), 4);
    private bool _hasFiles = true;

    public FolderIcon()
    {
        IsHitTestVisible = false;
    }

    /// <summary>The folder holds files: the sheet shows. An empty folder is drawn faded, without it.</summary>
    public bool HasFiles { get => _hasFiles; set { _hasFiles = value; Changed(); } }

    private static Geometry Frozen(Geometry g)
    {
        if (g.CanFreeze) g.Freeze();
        return g;
    }

    protected override Size MeasureOverride(Size available) => new(GridWidth, GridHeight);

    protected override void Build(Size size) { }

    protected override void Draw(DrawingContext dc, Size size)
    {
        var scale = Math.Min(size.Width / GridWidth, size.Height / GridHeight);
        dc.PushTransform(new TranslateTransform((size.Width - GridWidth * scale) / 2, (size.Height - GridHeight * scale) / 2));
        dc.PushTransform(new ScaleTransform(scale, scale));
        if (!_hasFiles) dc.PushOpacity(0.45);

        dc.DrawGeometry(Paint("FolderBack"), null, Back);
        if (_hasFiles)
        {
            dc.DrawGeometry(Paint("Paper"), null, Sheet);
            var line = Stroke("PaperLine", 1.6, round: true);
            dc.DrawLine(line, new Point(18, 13), new Point(44, 13));
            dc.DrawLine(line, new Point(18, 17.5), new Point(52, 17.5));
        }
        dc.DrawGeometry(Gradient(true, ("FolderTop", 0.96, 0), ("FolderBottom", 0.98, 1)), null, Front);
        // The highlight follows the top edge, cut to the plate so that its ends round off with the corners.
        dc.PushClip(Front);
        dc.DrawLine(Stroke("Paper", 1, Themes.Dark ? 0.12 : 0.9), new Point(2, 20.5), new Point(76, 20.5));
        dc.Pop();

        if (!_hasFiles) dc.Pop();
        dc.Pop();
        dc.Pop();
    }

    protected override Hit? HitAt(Point point) => null;

    protected override string Summary() => _hasFiles ? "Folder with files" : "Empty folder";
}
