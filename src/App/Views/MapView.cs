using System.Globalization;
using System.Windows.Input;
using ProjectFileTracker.Core.Services;

namespace ProjectFileTracker.Desktop;

/// <summary>
/// Draws the mind map in the Instrument look (docs/ui_plan.md, section 5): every project, folder and file is a small
/// capsule with a hairline, joined to its branches by thin curved lines. The way from the project to what is chosen is
/// drawn in ink. Only what is in sight is drawn, so that large projects stay quick; brushes, pens, text and shapes are
/// made once per theme and kept.
/// </summary>
public sealed class MapCanvas : FrameworkElement
{
    // Everything sits on a 20 px drafting grid: rows are two grid steps tall, columns start on a grid line, and the
    // dot grid under the map runs through the middle of every row.
    private const double Grid = 20, Edge = 20, TopSpace = 20, RowHeight = 40, NodeHeight = 30, ProjectHeight = 34;
    private const double LineSpace = 56, TrunkInset = 24, Bend = 12, TextLimit = 280;
    // Inside a node: where the open and close toggle sits, and where the icon starts with or without it.
    private const double ToggleLeft = 7, ToggleSize = 16, WithToggle = 29, WithoutToggle = 11, PadRight = 13, ChipPadRight = 6;
    private const double LinkWidth = 1.5, PathWidth = 1.75;

    private MapLayout _layout = MapLayout.Arrange(Array.Empty<MapBranch>());
    private double[] _columns = Array.Empty<double>();
    private double[] _widths = Array.Empty<double>();
    private int[] _missing = Array.Empty<int>();
    private Size _size;
    private readonly Dictionary<(string Text, int Style), double> _measured = new();
    private Rect _inSight;
    private int _selected = -1, _hovered = -1, _dropTarget = -1;
    private HashSet<int> _marked = new();
    private bool _showFocus;

    private const int FileText = 0, FolderText = 1, ProjectText = 2, MetaText = 3, ChipText = 4;

    /// <summary>What follows a node's name: a quiet count, a progress bar, or a chip that needs a look.</summary>
    private enum Part { Faint, Muted, Progress, Late, Soon }

    // Made once per theme (and per screen scale for text), cleared on Themes.Changed.
    private readonly Dictionary<string, Brush> _brushes = new();
    private readonly Dictionary<string, Pen> _pens = new();
    private readonly Dictionary<(string Text, int Style, string Key), FormattedText> _texts = new();
    private DrawingBrush? _dots;
    private bool _listening;

    // Shapes at the origin, moved where they are drawn.
    private static readonly Geometry ToggleShape = Squircle.Shape(new Rect(0.5, 0.5, ToggleSize - 1, ToggleSize - 1), ToggleSize * 0.36 - 0.5);
    private static readonly Geometry Opened = Frozen(Geometry.Parse("M4.5,6.5 L8,10 L11.5,6.5"));
    private static readonly Geometry Closed = Frozen(Geometry.Parse("M6.5,4.5 L10,8 L6.5,11.5"));
    private static readonly Geometry Swatch = Squircle.Shape(new Rect(0, 0, 12, 12), 12 * 0.36);
    private static readonly Geometry ChipDot = Squircle.Shape(new Rect(0, 0, 6, 6), 6 * 0.36);

    // The soft shadow under a lifted node: a few widening layers of the theme's Shadow colour, as LiftedBorder does.
    private static readonly (double Down, double Grow, double Opacity)[] Lifted = { (4, 6, 0.07), (3, 3.5, 0.12), (2, 1.5, 0.22), (1, 0, 0.45) };
    private static readonly (double Down, double Grow, double Opacity)[] Resting = { (1, 0, 0.5) };

    public MapCanvas()
    {
        Focusable = true;
        FocusVisualStyle = null;
        Loaded += (_, _) => Listen(true);
        Unloaded += (_, _) => Listen(false);
    }

    public MapLayout Map => _layout;

    /// <summary>The project hue key (Project1 to Project5) of each project on the map, for its swatch.</summary>
    public Dictionary<long, string> Hues { get; set; } = new();

    /// <summary>The part that can be seen, in the map's own measure.</summary>
    public Rect InSight { get => _inSight; set { _inSight = value; InvalidateVisual(); } }
    public int Selected { get => _selected; set { _selected = value; InvalidateVisual(); } }
    public int Hovered { get => _hovered; set { if (_hovered != value) { _hovered = value; InvalidateVisual(); } } }
    /// <summary>The folder that dragged items would go into if dropped now, or -1.</summary>
    public int DropTarget { get => _dropTarget; set { if (_dropTarget != value) { _dropTarget = value; InvalidateVisual(); } } }
    /// <summary>Further nodes drawn as selected, when several are picked with Ctrl or Shift.</summary>
    public HashSet<int> Marked { get => _marked; set { _marked = value; InvalidateVisual(); } }
    /// <summary>The keyboard moved the focus: the chosen node shows the focus ring.</summary>
    public bool ShowFocus { get => _showFocus; set { if (_showFocus != value) { _showFocus = value; InvalidateVisual(); } } }

    public void Show(MapLayout layout)
    {
        _layout = layout;
        _selected = _hovered = _dropTarget = -1;
        _marked = new HashSet<int>();
        // Missing items inside each folder, counted from the bottom of the map up.
        var nodes = layout.Nodes;
        _missing = new int[nodes.Count];
        for (var i = nodes.Count - 1; i >= 0; i--)
        {
            if (nodes[i].Branch.IsProject) _missing[i] += nodes[i].Branch.HiddenMissing;
            if (nodes[i].Parent >= 0) _missing[nodes[i].Parent] += _missing[i] + (nodes[i].Branch.Entry.Missing ? 1 : 0);
        }
        _widths = new double[nodes.Count];
        for (var i = 0; i < nodes.Count; i++) _widths[i] = NodeWidth(i);
        // Columns start on a grid line, after the widest node of the column before and room for the lines.
        var widest = new double[layout.Columns];
        for (var i = 0; i < nodes.Count; i++) widest[nodes[i].Column] = Math.Max(widest[nodes[i].Column], _widths[i]);
        _columns = new double[layout.Columns];
        for (var c = 1; c < layout.Columns; c++) _columns[c] = Math.Ceiling((_columns[c - 1] + widest[c - 1] + LineSpace) / Grid) * Grid;
        var right = 0.0;
        for (var i = 0; i < _widths.Length; i++) right = Math.Max(right, _columns[nodes[i].Column] + _widths[i]);
        _size = new Size(right + 2 * Edge, layout.Rows * RowHeight + 2 * TopSpace);
        InvalidateMeasure();
        InvalidateVisual();
    }

    /// <summary>Where a node is drawn.</summary>
    public Rect Place(int i)
    {
        var node = _layout.Nodes[i];
        var height = node.Branch.IsProject ? ProjectHeight : NodeHeight;
        return new Rect(Edge + _columns[node.Column], TopSpace + node.Row * RowHeight + (RowHeight - height) / 2, _widths[i], height);
    }

    public int NodeAt(Point point)
    {
        var row = (int)Math.Floor((point.Y - TopSpace) / RowHeight);
        var (first, end) = _layout.InRows(row, row);
        for (var i = first; i < end; i++)
            if (Place(i).Contains(point)) return i;
        return -1;
    }

    /// <summary>Whether a point is on the toggle that opens and closes a project or folder.</summary>
    public bool OnArrow(int i, Point point) => _layout.Nodes[i].Branch.CanFold && point.X < Place(i).X + WithToggle - 3;

    public bool IsShortened(int i) => TextWidth(_layout.Nodes[i].Branch.Entry.Name, StyleOf(_layout.Nodes[i].Branch)) >= TextLimit - 1;

    protected override Size MeasureOverride(Size availableSize) => _size;

    // ---- theme ----

    private void Listen(bool on)
    {
        if (on == _listening) return;
        _listening = on;
        if (on)
        {
            Themes.Changed += Restyle;
            Restyle(); // the theme may have changed while the map was away
        }
        else Themes.Changed -= Restyle;
    }

    private void Restyle()
    {
        _brushes.Clear();
        _pens.Clear();
        _texts.Clear();
        _dots = null;
        InvalidateVisual();
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        _texts.Clear();
        InvalidateVisual();
    }

    private static Geometry Frozen(Geometry g)
    {
        if (g.CanFreeze) g.Freeze();
        return g;
    }

    /// <summary>
    /// A frozen copy of a theme colour, optionally see-through. Copies, because freezing a theme brush would stop it
    /// from following the theme.
    /// </summary>
    private Brush Paint(string key, double alpha = 1)
    {
        var id = alpha >= 1 ? key : key + "@" + alpha.ToString(CultureInfo.InvariantCulture);
        if (_brushes.TryGetValue(id, out var brush)) return brush;
        var c = Ui.Colour(key) is SolidColorBrush s ? s.Color : Colors.Transparent;
        brush = new SolidColorBrush(Color.FromArgb((byte)Math.Round(c.A * Math.Clamp(alpha, 0, 1)), c.R, c.G, c.B));
        brush.Freeze();
        return _brushes[id] = brush;
    }

    private Pen Stroke(string key, double thickness, bool dashed = false, bool round = false)
    {
        var id = FormattableString.Invariant($"{key}|{thickness}|{dashed}|{round}");
        if (_pens.TryGetValue(id, out var pen)) return pen;
        pen = new Pen(Paint(key), thickness);
        if (round) pen.StartLineCap = pen.EndLineCap = pen.DashCap = PenLineCap.Round;
        if (round) pen.LineJoin = PenLineJoin.Round;
        if (dashed) pen.DashStyle = new DashStyle(new[] { 3 / thickness, 3 / thickness }, 0);
        pen.Freeze();
        return _pens[id] = pen;
    }

    // ---- measuring ----

    private static int StyleOf(MapBranch b) => b.IsProject ? ProjectText : b.Entry.IsFolder ? FolderText : FileText;

    private static Typeface Face(int style) => new(Ui.Font(style == MetaText ? "MonoFont" : "UiFont"), FontStyles.Normal, style switch
    {
        ProjectText => FontWeights.SemiBold,
        FolderText or ChipText => FontWeights.Medium,
        _ => FontWeights.Normal
    }, FontStretches.Normal);

    private static double SizeOf(int style) => style switch
    {
        ProjectText => 14, FolderText => 13, FileText => 12.5, ChipText => 11, _ => 11
    };

    private FormattedText Make(string text, int style, Brush brush)
    {
        var t = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Face(style), SizeOf(style), brush,
            VisualTreeHelper.GetDpi(this).PixelsPerDip);
        if (style is FileText or FolderText or ProjectText)
        {
            t.MaxTextWidth = TextLimit;
            t.MaxLineCount = 1;
            t.Trimming = TextTrimming.CharacterEllipsis;
        }
        return t;
    }

    /// <summary>Text in a theme colour, kept until the theme or the screen scale changes.</summary>
    private FormattedText Text(string text, int style, string key)
    {
        if (_texts.TryGetValue((text, style, key), out var made)) return made;
        if (_texts.Count > 2500) _texts.Clear();
        return _texts[(text, style, key)] = Make(text, style, Paint(key));
    }

    private double TextWidth(string text, int style)
    {
        if (!_measured.TryGetValue((text, style), out var width))
            _measured[(text, style)] = width = Math.Ceiling(Make(text, style, Brushes.Black).WidthIncludingTrailingWhitespace);
        return width;
    }

    /// <summary>What follows the name: counts in mono, then chips for what needs a look.</summary>
    private List<(string Text, Part Kind)> Parts(int i)
    {
        var b = _layout.Nodes[i].Branch;
        var e = b.Entry;
        var parts = new List<(string, Part)>(3);
        if (b.IsProject) parts.Add(($"{b.Percent:0}%", Part.Progress));
        // Every folder says how many items are inside it, open or closed.
        if (e is { IsFolder: true, Missing: false } && (b.IsProject || e.Id is not null))
            parts.Add((b.Inside == 0 ? "Empty" : b.Inside == 1 ? "1 item" : $"{b.Inside} items", Part.Faint));
        if (e.Notes > 0) parts.Add((e.Notes == 1 ? "1 note" : $"{e.Notes} notes", Part.Muted));
        if (b.IsProject && b.Questions > 0) parts.Add(($"{b.Questions} to confirm", Part.Soon));
        if (e.Missing) parts.Add(("Missing", Part.Late));
        else if (_missing[i] > 0 && e.IsFolder) parts.Add(($"{_missing[i]} missing", Part.Late));
        if (e.Waiting) parts.Add(("Waiting for match", Part.Soon));
        return parts;
    }

    private static bool IsChip(Part kind) => kind is Part.Late or Part.Soon;

    private double PartWidth(string text, Part kind) => kind switch
    {
        Part.Progress => 36 + TextWidth(text, MetaText),
        Part.Late or Part.Soon => 19 + TextWidth(text, ChipText) + 9,
        _ => TextWidth(text, MetaText)
    };

    private static double IconWidth(MapBranch b) => b.IsProject ? 12 : b.Entry.IsFolder ? 18 : 13.7;

    private double NodeWidth(int i)
    {
        var b = _layout.Nodes[i].Branch;
        var x = (b.IsProject || b.Entry.IsFolder ? WithToggle : WithoutToggle) + IconWidth(b) + 8 + TextWidth(b.Entry.Name, StyleOf(b));
        var end = PadRight;
        foreach (var (text, kind) in Parts(i))
        {
            x += (IsChip(kind) ? 8 : 10) + PartWidth(text, kind);
            end = IsChip(kind) ? ChipPadRight : PadRight;
        }
        return Math.Ceiling(x + end);
    }

    // ---- drawing ----

    protected override void OnRender(DrawingContext dc)
    {
        // Filling the whole area lets empty space be dragged; the dots are drawn only where they can be seen.
        var all = new Rect(RenderSize);
        dc.DrawRectangle(Brushes.Transparent, null, all);
        var seen = Rect.Intersect(all, _inSight);
        if (!seen.IsEmpty) dc.DrawRectangle(Dots(), null, seen);
        if (_layout.Nodes.Count == 0) return;
        var from = (int)Math.Floor((_inSight.Top - TopSpace) / RowHeight) - 1;
        var to = (int)Math.Ceiling((_inSight.Bottom - TopSpace) / RowHeight) + 1;
        var (first, end) = _layout.InRows(from, to);

        var pen = Stroke("Wire", LinkWidth, round: true);
        foreach (var i in _layout.Above(first)) Lines(dc, pen, i);
        for (var i = first; i < end; i++) Lines(dc, pen, i);
        Way(dc);
        for (var i = first; i < end; i++) Node(dc, i);
    }

    private static double Middle(Rect r) => r.Y + r.Height / 2;

    /// <summary>A dot on every crossing of the 20 px grid, in the colour of a hairline.</summary>
    private DrawingBrush Dots()
    {
        if (_dots is { } made) return made;
        var tile = new DrawingGroup();
        tile.Children.Add(new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0, 0, Grid, Grid))));
        tile.Children.Add(new GeometryDrawing(Paint("Line"), null, new EllipseGeometry(new Point(Grid / 2, Grid / 2), 1, 1)));
        // The tile is moved by half a step, so that the dots fall on the grid lines themselves.
        var brush = new DrawingBrush(tile)
        {
            TileMode = TileMode.Tile, Viewport = new Rect(-Grid / 2, -Grid / 2, Grid, Grid), ViewportUnits = BrushMappingMode.Absolute,
            Stretch = Stretch.None
        };
        brush.Freeze();
        return _dots = brush;
    }

    /// <summary>
    /// The lines from a node to its branches: straight across to the first one, and a trunk down to the last, which
    /// turns into it with a smooth bend. The branches between peel off the trunk with a bend of their own.
    /// </summary>
    private void Lines(DrawingContext dc, Pen pen, int i)
    {
        var node = _layout.Nodes[i];
        var here = Place(i);
        if (node.Parent >= 0 && i != node.Parent + 1 && i != _layout.Nodes[node.Parent].LastChild)
            dc.DrawGeometry(null, pen, Branch(here.X - TrunkInset, Middle(here), here.X + 1));
        if (node.LastChild < 0) return;
        var child = Place(i + 1);
        var top = Middle(here);
        dc.DrawLine(pen, new Point(here.Right - 1, top), new Point(child.X + 1, top));
        if (node.LastChild == i + 1) return;
        var last = Place(node.LastChild);
        dc.DrawGeometry(null, pen, Run(child.X - TrunkInset, top, Middle(last), last.X + 1));
    }

    private const double Pull = 0.45; // where the control points of a bend sit, as a share of the bend

    /// <summary>From the trunk, a smooth bend into a branch and across to it.</summary>
    private static StreamGeometry Branch(double trunk, double y, double end)
    {
        var shape = new StreamGeometry();
        using (var path = shape.Open())
        {
            path.BeginFigure(new Point(trunk, y - Bend), false, false);
            path.BezierTo(new Point(trunk, y - Bend * Pull), new Point(trunk + Bend * Pull, y), new Point(trunk + Bend, y), true, true);
            path.LineTo(new Point(end, y), true, true);
        }
        shape.Freeze();
        return shape;
    }

    /// <summary>Off the line across, a bend down into the trunk, down to a branch, a bend into it, and across.</summary>
    private static StreamGeometry Run(double trunk, double top, double bottom, double end)
    {
        var shape = new StreamGeometry();
        using (var path = shape.Open())
        {
            path.BeginFigure(new Point(trunk - Bend, top), false, false);
            path.BezierTo(new Point(trunk - Bend * Pull, top), new Point(trunk, top + Bend * Pull), new Point(trunk, top + Bend), true, true);
            path.LineTo(new Point(trunk, bottom - Bend), true, true);
            path.BezierTo(new Point(trunk, bottom - Bend * Pull), new Point(trunk + Bend * Pull, bottom), new Point(trunk + Bend, bottom), true, true);
            path.LineTo(new Point(end, bottom), true, true);
        }
        shape.Freeze();
        return shape;
    }

    /// <summary>
    /// The way from the project to the chosen item, drawn over the other lines in ink, so where an item lives is seen at
    /// a glance. To a missing item it is orange, the colour of what needs a look.
    /// </summary>
    private void Way(DrawingContext dc)
    {
        if (_selected < 0 || _selected >= _layout.Nodes.Count) return;
        var pen = Stroke(_layout.Nodes[_selected].Branch.Entry.Missing ? "Accent" : "Ink", PathWidth, round: true);
        for (var c = _selected; _layout.Nodes[c].Parent >= 0; c = _layout.Nodes[c].Parent)
        {
            var p = _layout.Nodes[c].Parent;
            var from = Place(p);
            var to = Place(c);
            var top = Middle(from);
            if (c == p + 1)
            {
                dc.DrawLine(pen, new Point(from.Right - 1, top), new Point(to.X + 1, top));
                continue;
            }
            var trunk = to.X - TrunkInset;
            dc.DrawLine(pen, new Point(from.Right - 1, top), new Point(trunk - Bend, top));
            dc.DrawGeometry(null, pen, Run(trunk, top, Middle(to), to.X + 1));
        }
    }

    private void Capsule(DrawingContext dc, Brush? fill, Pen? pen, Rect r)
    {
        var inset = pen is null ? 0 : pen.Thickness / 2;
        var inner = new Rect(r.X + inset, r.Y + inset, Math.Max(0, r.Width - 2 * inset), Math.Max(0, r.Height - 2 * inset));
        var radius = inner.Height / 2;
        dc.DrawRoundedRectangle(fill, pen, inner, radius, radius);
    }

    private void Shadow(DrawingContext dc, Rect r, (double Down, double Grow, double Opacity)[] layers)
    {
        foreach (var (down, grow, opacity) in layers)
        {
            var rect = new Rect(r.X - grow, r.Y + down - grow, r.Width + 2 * grow, r.Height + 2 * grow);
            dc.DrawRoundedRectangle(Paint("Shadow", opacity), null, rect, rect.Height / 2, rect.Height / 2);
        }
    }

    private void Node(DrawingContext dc, int i)
    {
        var branch = _layout.Nodes[i].Branch;
        var e = branch.Entry;
        var r = Place(i);
        var y = Middle(r);
        var faded = e.Missing || e.Waiting;

        // The capsule. What is chosen is lifted out of the map with a soft shadow and an ink edge; picked with it,
        // the others are tinted; a drop target is orange, as it is live. Missing items are only an outline.
        if (i == _selected)
        {
            Shadow(dc, r, Lifted);
            Capsule(dc, Paint("Raised"), Stroke(e.Missing ? "Accent" : "Ink", 1.25), r);
        }
        else if (i == _dropTarget) Capsule(dc, Paint("AccentSoft"), Stroke("Accent", 1.5), r);
        else if (_marked.Contains(i)) Capsule(dc, Paint("Chosen"), Stroke("Muted", 1), r);
        else if (i == _hovered) Capsule(dc, Paint("Hover"), Stroke("Wire", 1), r);
        else if (faded) Capsule(dc, Paint("Surface"), Stroke("Faint", 1, dashed: true), r);
        else if (branch.IsProject)
        {
            Shadow(dc, r, Resting);
            Capsule(dc, Paint("Raised"), Stroke("Line", 1), r);
        }
        else Capsule(dc, Paint("Surface"), Stroke("Line", 1), r);
        if (i == _selected && _showFocus && IsKeyboardFocused)
        {
            // The focus ring: 2 px orange, 2 px outside the capsule, following its shape.
            var ring = Rect.Inflate(r, 3, 3);
            dc.DrawRoundedRectangle(null, Stroke("Accent", 2), ring, ring.Height / 2, ring.Height / 2);
        }

        var x = r.X;
        var slot = branch.IsProject || e.IsFolder;
        if (branch.CanFold)
        {
            dc.PushTransform(new TranslateTransform(x + ToggleLeft, y - ToggleSize / 2));
            dc.DrawGeometry(Paint("Sunk"), Stroke("LineSoft", 1), ToggleShape);
            dc.DrawGeometry(null, Stroke("Muted", 1.4, round: true), branch.Open ? Opened : Closed);
            dc.Pop();
        }
        x += slot ? WithToggle : WithoutToggle; // folders with nothing in them keep the room, so that icons line up

        if (faded) dc.PushOpacity(0.5);
        if (branch.IsProject)
        {
            dc.PushTransform(new TranslateTransform(x, y - 6));
            dc.DrawGeometry(Paint(Hues.GetValueOrDefault(branch.ProjectId, "Faint")), null, Swatch);
            dc.Pop();
        }
        else if (e.IsFolder) dc.DrawImage(Icons.Folder(branch.Inside > 0 || e.Missing), new Rect(x, y - 7, 18, 18 * 60 / 78.0));
        else dc.DrawImage(Icons.For(e.Kind), new Rect(x, y - 8, 13.7, 16));
        x += IconWidth(branch) + 8;
        var style = StyleOf(branch);
        var name = Text(e.Name, style, "Ink");
        dc.DrawText(name, new Point(x, y - name.Height / 2));
        x += TextWidth(e.Name, style);

        var parts = Parts(i);
        foreach (var (text, kind) in parts)
        {
            if (IsChip(kind)) continue;
            x += 10;
            if (kind == Part.Progress)
            {
                // A small bar under the figure: done, out of the whole.
                var track = new Rect(x, y - 2, 30, 4);
                dc.DrawRoundedRectangle(Paint("LineSoft"), null, track, 2, 2);
                var done = Math.Clamp(branch.Percent, 0, 100) / 100 * 30;
                if (done > 0) dc.DrawRoundedRectangle(Paint("Ink"), null, new Rect(x, y - 2, Math.Max(4, done), 4), 2, 2);
                x += 36;
            }
            var label = Text(text, MetaText, kind == Part.Faint ? "Faint" : "Muted");
            dc.DrawText(label, new Point(x, y - label.Height / 2));
            x += TextWidth(text, MetaText);
        }
        if (faded) dc.Pop();
        foreach (var (text, kind) in parts)
        {
            if (!IsChip(kind)) continue;
            x += 8;
            // A status chip: an outline capsule with a small squircle dot and a word.
            var late = kind == Part.Late;
            var width = PartWidth(text, kind);
            Capsule(dc, Paint("Surface"), Stroke(late ? "LateRing" : "SoonRing", 1), new Rect(x, y - 10, width, 20));
            dc.PushTransform(new TranslateTransform(x + 8, y - 3));
            dc.DrawGeometry(Paint(late ? "Accent" : "Soon"), null, ChipDot);
            dc.Pop();
            var word = Text(text, ChipText, late ? "LateInk" : "WarnInk");
            dc.DrawText(word, new Point(x + 19, y - word.Height / 2));
            x += width;
        }
    }
}


/// <summary>
/// The main screen: every project as a mind map, with all its folders and files in sight.
/// Ctrl+click and Shift+click pick several files and folders of one project. Details and notes of what is selected are shown in the panel on the right.
/// </summary>
public sealed partial class MapView : Grid
{
    private readonly Session _session;
    private readonly MapCanvas _canvas = new();
    private readonly ScrollViewer _scroll = Ui.ClearCorner(new ScrollViewer
    {
        HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false
    });
    private readonly ScaleTransform _scale = new(1, 1);
    private readonly HashSet<long> _open = new();
    private readonly FoldState _fold = new();
    private MapKey? _selected;                  // the item in focus: details, keys and New act on it
    private readonly HashSet<MapKey> _picked = new(); // everything selected, the focus included
    private MapKey? _anchor;                    // where a Shift range starts
    private bool _showAll;                      // every project on the map, or only the one in focus
    private bool _started;
    private (Point Mouse, double X, double Y)? _drag;
    private const string HintText = "Click a project to open or close it · Double-click to open a file · " +
        "Drag a file or folder onto a folder to move it, Ctrl to copy · Drag empty space to look around · Ctrl+wheel to zoom";
    private readonly TextBlock _hint = new(); // also says, while dragging, where a drop would go

    /// <summary>Something else was selected on the map.</summary>
    public event Action? SelectionChanged;
    /// <summary>The user asked to write a note about the selection.</summary>
    public event Action? NoteRequested;

    public MapView(Session session)
    {
        _session = session;
        Margin = new Thickness(14);
        _canvas.LayoutTransform = _scale;
        _canvas.HorizontalAlignment = HorizontalAlignment.Left;
        _canvas.VerticalAlignment = VerticalAlignment.Top;
        _canvas.ContextMenu = Ui.Menu();
        _scroll.Content = _canvas;
        // The line under the map: how to use it, and while dragging, where a drop would go. A hairline sets it apart.
        var hint = _hint;
        hint.Text = HintText;
        hint.FontSize = 12;
        hint.Foreground = Ui.Colour("Faint");
        hint.TextWrapping = TextWrapping.NoWrap;
        hint.TextTrimming = TextTrimming.CharacterEllipsis;
        hint.VerticalAlignment = VerticalAlignment.Center;
        var foot = new Border
        {
            Child = hint, BorderBrush = Ui.Colour("LineSoft"), BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(22, 0, 22, 0), Height = 40
        };
        var inside = new DockPanel();
        DockPanel.SetDock(foot, Dock.Bottom);
        inside.Children.Add(foot);
        inside.Children.Add(_scroll);
        var card = Ui.Card(inside, 0);
        card.ClipContent = true;
        Children.Add(card);

        _scroll.ScrollChanged += (_, _) => Look();
        _scroll.SizeChanged += (_, _) => Look();
        _scroll.PreviewMouseWheel += (_, e) => Wheel(e);
        _canvas.MouseLeftButtonDown += (_, e) => Ui.Try(() => MouseDownAt(e));
        // The focus ring shows only when the keyboard moved the focus, not after a click.
        _canvas.PreviewMouseDown += (_, _) => _canvas.ShowFocus = false;
        _canvas.GotKeyboardFocus += (_, _) => _canvas.ShowFocus = InputManager.Current.MostRecentInputDevice is KeyboardDevice;
        _canvas.LostKeyboardFocus += (_, _) => _canvas.ShowFocus = false;
        _canvas.MouseMove += (_, e) => MouseMoved(e);
        _canvas.MouseLeftButtonUp += (_, _) => EndDrag();
        _canvas.LostMouseCapture += (_, _) => { _drag = null; _canvas.Cursor = null; StopCarry(); };
        _canvas.MouseLeave += (_, _) => _canvas.Hovered = -1;
        _canvas.MouseRightButtonDown += (_, e) =>
        {
            var i = _canvas.NodeAt(e.GetPosition(_canvas));
            _canvas.Focus();
            if (i < 0) return;
            // Right-clicking one of several picked items keeps them all, as in File Explorer.
            var key = _canvas.Map.Nodes[i].Branch.Key;
            if (_picked.Count > 1 && _picked.Contains(key))
            {
                _selected = key;
                _canvas.Selected = i;
                MarkPicked();
            }
            else Ui.Try(() => Choose(i));
        };
        _canvas.ContextMenuOpening += (_, e) =>
        {
            // From the keyboard the cursor position is -1; from the mouse the click must be on a node.
            if (_canvas.Selected < 0 || (e.CursorLeft >= 0 && _canvas.NodeAt(Mouse.GetPosition(_canvas)) < 0)) e.Handled = true;
            else
            {
                // Where the Windows menu opens if it is chosen: at the mouse, or below the selected item from the keyboard.
                var place = _canvas.Place(_canvas.Selected);
                _menuAt = _canvas.PointToScreen(e.CursorLeft >= 0 ? Mouse.GetPosition(_canvas) : place.BottomLeft + new Vector(24, 0));
                // Shift with the right button, or Shift+F10, opens the Windows menu straight away, as in File Explorer.
                if (Keyboard.Modifiers == ModifierKeys.Shift)
                {
                    e.Handled = true;
                    Ui.Try(WindowsMenu);
                }
                else Ui.Try(FillMenu);
            }
        };
        _canvas.KeyDown += (_, e) => Ui.Try(() =>
        {
            if (CarryKey(e.Key) || Press(e.Key, Keyboard.Modifiers))
            {
                e.Handled = true;
                _canvas.ShowFocus = true;
            }
        });
        _canvas.KeyUp += (_, e) => { if (CarryKey(e.Key)) e.Handled = true; };
        AcceptOutsideDrops();
    }

    public MapBranch? Selected => _canvas.Selected >= 0 ? _canvas.Map.Nodes[_canvas.Selected].Branch : null;

    /// <summary>Everything selected, in map order. Several only when they are files and folders of one project.</summary>
    public List<MapBranch> Picked
    {
        get
        {
            var map = _canvas.Map;
            var picked = _picked.Select(map.IndexOf).Where(i => i >= 0).OrderBy(i => i).Select(i => map.Nodes[i].Branch).ToList();
            return picked.Count > 0 ? picked : Selected is { } one ? new List<MapBranch> { one } : picked;
        }
    }
    public long? ProjectId => _selected?.ProjectId;

    /// <summary>
    /// Whether every project is on the map. When false, only the project in focus is shown, and selecting
    /// something in another project shows that one instead. Call <see cref="Load"/> after changing it.
    /// </summary>
    public bool ShowAll { get => _showAll; set => _showAll = value; }

    // ---- what is shown ----

    /// <summary>Reads the records again, keeping what is open and what is selected.</summary>
    public void Load()
    {
        var t = _session.Tracker;
        var projects = t.Projects.List();
        // Each project keeps its hue by its place in the whole list, as on every other screen.
        _canvas.Hues = projects.Select((p, index) => (p.Id, Key: ProjectHues.Key(index))).ToDictionary(h => h.Id, h => h.Key);
        if (!_started && projects.Count > 0)
        {
            _started = true;
            _open.Add(_selected?.ProjectId ?? projects[0].Id);
        }
        if (!_showAll && projects.Count > 1)
        {
            var only = projects.Where(p => p.Id == _selected?.ProjectId).ToList();
            projects = only.Count > 0 ? only : projects.Take(1).ToList(); // the project in focus was removed
        }
        var branches = projects.Select(p =>
        {
            var branch = t.Browse.Map(p, _open.Contains(p.Id), _fold);
            branch.Percent = t.Milestones.Progress(p.Id).Percent;
            branch.Questions = t.Matches.Pending(p.Id).Select(m => (m.IsFolder, m.MissingId)).Distinct().Count();
            return branch;
        }).ToList();

        var before = Selected?.Entry.FullPath;
        var layout = MapLayout.Arrange(branches);
        _canvas.Show(layout);
        var i = _selected is { } key ? layout.IndexOf(key) : -1;
        // An item that was waiting for a match now has a record: find it where it was.
        if (i < 0 && _selected is { Path.Length: > 0 } && before is not null)
            i = layout.Nodes.FindIndex(n => PathUtil.Same(n.Branch.Entry.FullPath, before));
        // Something inside a folder that has just been closed: the folder takes its place.
        if (i < 0 && before is not null)
            for (var up = PathUtil.Parent(before); i < 0 && up.Length > 0; up = PathUtil.Parent(up))
                i = layout.Nodes.FindIndex(n => n.Branch.Entry is { IsFolder: true, Missing: false } e && PathUtil.Same(e.FullPath, up));
        if (i < 0 && _selected is { } gone) i = layout.IndexOf(new MapKey(gone.ProjectId, TargetType.Project, gone.ProjectId));
        if (i < 0 && layout.Nodes.Count > 0) i = 0;
        _canvas.Selected = i;
        _selected = i < 0 ? null : layout.Nodes[i].Branch.Key;
        // Picked items that are no longer on the map drop out; if the focus moved elsewhere, only it stays.
        if (_selected is not { } now) { _picked.Clear(); _anchor = null; }
        else if (!_picked.Contains(now)) Only(now);
        else _picked.RemoveWhere(k => layout.IndexOf(k) < 0);
        MarkPicked();
    }

    /// <summary>Selects one item and nothing else.</summary>
    private void Only(MapKey key)
    {
        _selected = key;
        _anchor = key;
        _picked.Clear();
        _picked.Add(key);
    }

    private void MarkPicked() =>
        _canvas.Marked = _picked.Count > 1 ? _picked.Select(_canvas.Map.IndexOf).Where(i => i >= 0).ToHashSet() : new HashSet<int>();

    /// <summary>Selects something, opening its project if needed, and brings it into sight.</summary>
    public void Select(MapKey key, bool open = false)
    {
        if (open || key.Type != TargetType.Project) _open.Add(key.ProjectId);
        Reveal(key);
        _started = true;
        Only(key);
        Load();
        BringIntoSight(_canvas.Selected);
        SelectionChanged?.Invoke();
    }

    /// <summary>Opens the closed folders above an item, so that it can be seen.</summary>
    private void Reveal(MapKey key)
    {
        if (key.Type == TargetType.Project || key.Id == 0 || _fold.Closed.Count == 0) return;
        var t = _session.Tracker;
        var path = key.Type == TargetType.Folder
            ? t.Files.Folders(key.ProjectId).FirstOrDefault(f => f.Id == key.Id)?.CurrentPath
            : t.Files.Files(key.ProjectId).FirstOrDefault(f => f.Id == key.Id)?.CurrentPath;
        if (path is null) return;
        foreach (var folder in t.Files.Folders(key.ProjectId))
            if (_fold.Closed.Contains(folder.Id) && PathUtil.IsUnder(path, folder.CurrentPath)) _fold.Closed.Remove(folder.Id);
    }

    /// <summary>Opens or closes a folder, and selects it.</summary>
    private void Fold(MapBranch branch)
    {
        if (!branch.CanFold || branch.Entry.Id is not { } id) return;
        if (!_fold.Closed.Remove(id)) _fold.Closed.Add(id);
        _fold.Known.Add(id);
        Only(branch.Key);
        Load();
        BringIntoSight(_canvas.Selected);
        SelectionChanged?.Invoke();
    }

    /// <summary>Opens or closes every folder of a project.</summary>
    public void FoldAll(long projectId, bool open)
    {
        var ids = _session.Tracker.Files.Folders(projectId).Select(f => f.Id).ToList();
        _fold.Known.UnionWith(ids);
        if (open) _fold.Closed.ExceptWith(ids);
        else _fold.Closed.UnionWith(ids);
        _open.Add(projectId);
        Load();
        BringIntoSight(_canvas.Selected);
        SelectionChanged?.Invoke();
    }

    private void Choose(int i)
    {
        _canvas.Selected = i;
        Only(_canvas.Map.Nodes[i].Branch.Key);
        MarkPicked();
        SelectionChanged?.Invoke();
    }

    /// <summary>
    /// Ctrl adds or takes away one item; Shift picks everything from the anchor to here, and Ctrl+Shift adds that.
    /// Only files and folders of the project in focus can be picked together. Returns false when it does not apply.
    /// </summary>
    private bool Extend(int i, ModifierKeys modifiers)
    {
        var map = _canvas.Map;
        var branch = map.Nodes[i].Branch;
        if (branch.IsProject || _selected is not { } focus || focus.ProjectId != branch.ProjectId) return false;
        var key = branch.Key;
        var ctrl = modifiers.HasFlag(ModifierKeys.Control);
        if (modifiers.HasFlag(ModifierKeys.Shift))
        {
            var from = _anchor is { } a && a.ProjectId == branch.ProjectId ? map.IndexOf(a) : -1;
            if (from < 0) from = map.IndexOf(focus);
            if (from < 0) return false;
            if (!ctrl) _picked.Clear();
            for (var n = Math.Min(from, i); n <= Math.Max(from, i); n++)
                if (map.Nodes[n].Branch is { IsProject: false } b && b.ProjectId == branch.ProjectId) _picked.Add(b.Key);
        }
        else if (ctrl)
        {
            if (!_picked.Remove(key)) _picked.Add(key);
            _anchor = key;
        }
        else return false;
        _picked.RemoveWhere(k => k.Type == TargetType.Project); // a project cannot be picked with its items
        if (_picked.Count == 0) _picked.Add(key);
        _selected = _picked.Contains(key) ? key : Picked.Last().Key;
        _anchor ??= key;
        _canvas.Selected = map.IndexOf(_selected.Value);
        MarkPicked();
        SelectionChanged?.Invoke();
        return true;
    }

    /// <summary>Picks every file and folder of the project in focus that is on the map.</summary>
    private void PickAll()
    {
        if (_selected is not { } focus) return;
        var items = _canvas.Map.Nodes.Select(n => n.Branch).Where(b => !b.IsProject && b.ProjectId == focus.ProjectId).ToList();
        if (items.Count == 0) return;
        _picked.Clear();
        foreach (var b in items) _picked.Add(b.Key);
        if (focus.Type == TargetType.Project) _selected = items[0].Key;
        _anchor = items[0].Key;
        _canvas.Selected = _canvas.Map.IndexOf(_selected!.Value);
        MarkPicked();
        SelectionChanged?.Invoke();
    }

    private void Toggle(long projectId)
    {
        if (!_open.Remove(projectId)) _open.Add(projectId);
        Only(new MapKey(projectId, TargetType.Project, projectId));
        Load();
        BringIntoSight(_canvas.Selected);
        SelectionChanged?.Invoke();
    }

    private void BringIntoSight(int i)
    {
        if (i < 0) return;
        // After the map has been measured again.
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, new Action(() =>
        {
            _scroll.UpdateLayout();
            if (i >= _canvas.Map.Nodes.Count || _scroll.ViewportHeight <= 0) return;
            var r = _canvas.Place(i);
            var s = _scale.ScaleX;
            double left = r.Left * s, right = r.Right * s, top = r.Top * s, bottom = r.Bottom * s;
            if (top < _scroll.VerticalOffset || bottom > _scroll.VerticalOffset + _scroll.ViewportHeight)
                _scroll.ScrollToVerticalOffset(Math.Max(0, top - _scroll.ViewportHeight / 3));
            if (left < _scroll.HorizontalOffset)
                _scroll.ScrollToHorizontalOffset(Math.Max(0, left - 40));
            else if (right > _scroll.HorizontalOffset + _scroll.ViewportWidth)
                _scroll.ScrollToHorizontalOffset(Math.Max(0, Math.Min(left - 40, right - _scroll.ViewportWidth + 24)));
        }));
    }

    private void Look()
    {
        var s = _scale.ScaleX;
        _canvas.InSight = new Rect(_scroll.HorizontalOffset / s, _scroll.VerticalOffset / s,
            Math.Max(0, _scroll.ViewportWidth / s), Math.Max(0, _scroll.ViewportHeight / s));
    }

    // ---- mouse and keyboard ----

    private void MouseDownAt(MouseButtonEventArgs e)
    {
        _canvas.Focus();
        var at = e.GetPosition(_canvas);
        var i = _canvas.NodeAt(at);
        if (i >= 0)
        {
            e.Handled = true;
            var onArrow = _canvas.OnArrow(i, at);
            var modifiers = Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Shift);
            var key = _canvas.Map.Nodes[i].Branch.Key;
            // Pressing one of several picked items keeps them all, so that they can be dragged together.
            // A plain click without a drag picks that one alone when the button is let go, as in File Explorer.
            if (modifiers == ModifierKeys.None && !onArrow && e.ClickCount == 1 && _picked.Count > 1 && _picked.Contains(key))
            {
                _selected = key;
                _canvas.Selected = i;
                MarkPicked();
                PressItem(key, at, true);
                return;
            }
            if (modifiers != ModifierKeys.None && !onArrow && e.ClickCount == 1 && Extend(i, modifiers)) return;
            Click(i, e.ClickCount, onArrow);
            if (modifiers == ModifierKeys.None && !onArrow && e.ClickCount == 1) PressItem(key, at, false);
            return;
        }
        _drag = (e.GetPosition(_scroll), _scroll.HorizontalOffset, _scroll.VerticalOffset);
        _canvas.Cursor = Cursors.SizeAll;
        _canvas.CaptureMouse();
    }

    /// <summary>
    /// A closed project opens when clicked; clicking the selected project again closes it.
    /// Double-clicking a file or folder opens it in Windows. Ctrl and Shift clicks are handled by <see cref="Extend"/>.
    /// </summary>
    private void Click(int i, int clicks, bool onArrow)
    {
        var branch = _canvas.Map.Nodes[i].Branch;
        if (branch.IsProject)
        {
            if (clicks > 1 && !onArrow) return;
            if (onArrow || !branch.Open || _canvas.Selected == i) Toggle(branch.ProjectId);
            else Choose(i);
            return;
        }
        if (onArrow && branch.CanFold)
        {
            Fold(branch);
            return;
        }
        Choose(i);
        if (clicks == 2) OpenSelected();
    }

    private void MouseMoved(MouseEventArgs e)
    {
        if (DragMoved(e)) return;
        if (_drag is { } from)
        {
            var now = e.GetPosition(_scroll);
            _scroll.ScrollToHorizontalOffset(from.X - (now.X - from.Mouse.X));
            _scroll.ScrollToVerticalOffset(from.Y - (now.Y - from.Mouse.Y));
            return;
        }
        var i = _canvas.NodeAt(e.GetPosition(_canvas));
        if (i == _canvas.Hovered) return;
        _canvas.Hovered = i;
        _canvas.Cursor = i >= 0 ? Cursors.Hand : null;
        _canvas.ToolTip = i >= 0 && _canvas.IsShortened(i) ? _canvas.Map.Nodes[i].Branch.Entry.Name : null;
    }

    private void EndDrag()
    {
        if (DragEnded()) return;
        if (_drag is null) return;
        _drag = null;
        _canvas.ReleaseMouseCapture();
        _canvas.Cursor = null;
    }

    private void Wheel(MouseWheelEventArgs e)
    {
        if (Keyboard.Modifiers == ModifierKeys.Control)
        {
            e.Handled = true;
            Zoom(_scale.ScaleX * (e.Delta > 0 ? 1.1 : 1 / 1.1), e.GetPosition(_scroll));
        }
        else if (Keyboard.Modifiers == ModifierKeys.Shift)
        {
            e.Handled = true;
            _scroll.ScrollToHorizontalOffset(_scroll.HorizontalOffset - e.Delta);
        }
    }

    /// <summary>Makes the map larger or smaller around a point, which stays where it is.</summary>
    private void Zoom(double to, Point around)
    {
        to = Math.Clamp(to, 0.5, 1.6);
        if (Math.Abs(to - 1) < 0.04) to = 1;
        var x = (_scroll.HorizontalOffset + around.X) / _scale.ScaleX;
        var y = (_scroll.VerticalOffset + around.Y) / _scale.ScaleY;
        _scale.ScaleX = _scale.ScaleY = to;
        _scroll.UpdateLayout();
        _scroll.ScrollToHorizontalOffset(x * to - around.X);
        _scroll.ScrollToVerticalOffset(y * to - around.Y);
        Look();
    }

    /// <summary>Returns whether the key was used.</summary>
    private bool Press(Key key, ModifierKeys modifiers)
    {
        var i = _canvas.Selected;
        if (i < 0) return false;
        var map = _canvas.Map;
        var branch = map.Nodes[i].Branch;
        if (modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && key == Key.C) { CopyPaths(); return true; }
        if (modifiers == ModifierKeys.Control && key == Key.A) { PickAll(); return true; }
        if (modifiers == ModifierKeys.Shift && key is Key.Up or Key.Down)
        {
            var next = key == Key.Up ? map.Up(i) : map.Down(i);
            if (next != i && Extend(next, ModifierKeys.Shift)) BringIntoSight(next);
            return true;
        }
        if (modifiers == ModifierKeys.None && key == Key.Escape && _picked.Count > 1) { Choose(i); return true; }
        if (modifiers == ModifierKeys.Control && key is Key.D0 or Key.NumPad0) { Zoom(1, new Point()); return true; }
        if (modifiers == ModifierKeys.Control && key == Key.X) { CutSelected(); return true; }
        if (modifiers == ModifierKeys.Control && key == Key.C) { CopySelected(); return true; }
        if (modifiers == ModifierKeys.Control && key == Key.V) { PasteHere(); return true; }
        if (modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && key == Key.N) { NewItem(null); return true; }
        if (modifiers == ModifierKeys.None && key == Key.F2) { RenameSelected(); return true; }
        if (modifiers == ModifierKeys.None && key == Key.Delete) { DeleteSelected(); return true; }
        if (modifiers != ModifierKeys.None) return false;
        switch (key)
        {
            case Key.Up: Move(map.Up(i)); return true;
            case Key.Down: Move(map.Down(i)); return true;
            case Key.Left when branch is { IsProject: false, CanFold: true, Open: true }: Fold(branch); return true;
            case Key.Left: Move(map.Left(i)); return true;
            case Key.Right:
                if (branch is { IsProject: true, Open: false }) Toggle(branch.ProjectId);
                else if (branch is { IsProject: false, CanFold: true, Open: false }) Fold(branch);
                else Move(map.Right(i));
                return true;
            case Key.Space when branch.IsProject: Toggle(branch.ProjectId); return true;
            case Key.Space when branch.CanFold: Fold(branch); return true;
            case Key.Enter:
                if (branch.IsProject) Toggle(branch.ProjectId);
                else OpenSelected();
                return true;
            default: return false;
        }
    }

    private void Move(int i)
    {
        Choose(i);
        BringIntoSight(i);
    }

    // ---- actions ----

    private void OpenSelected()
    {
        if (Selected is not { Entry: var e }) return;
        if (e.Missing) Ui.Info("This item is missing on disk. Its notes and history are still shown on the right.");
        else Ui.Open(e.FullPath);
    }

    private Point _menuAt;

    /// <summary>The Windows right-click menu for the picked items, as in File Explorer.</summary>
    public void WindowsMenu()
    {
        var paths = Outermost().Where(b => !b.IsProject && OnDisk(b)).Select(b => b.Entry.FullPath).ToList();
        if (Selected is { IsProject: true } p && paths.Count == 0) paths.Add(p.Entry.FullPath);
        if (paths.Count == 0 || Window.GetWindow(this) is not { } window) return;
        PreviewPane.ReleaseAll(); // what is chosen may need the file free
        var at = _menuAt;
        // Opened only once the app's own menu has closed and given back the mouse; otherwise Windows closes it at once.
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background,
            () => Ui.Try(() => ShellMenu.Show(window, paths, at)));
    }

    /// <summary>Whether the picked items lie in one folder, as the Windows menu needs.</summary>
    private bool SideBySide() => Picked.Select(b => PathUtil.Parent(b.Entry.FullPath)).Distinct(PathUtil.Comparer).Count() == 1;

    private void FillMenu()
    {
        var menu = _canvas.ContextMenu!;
        menu.Items.Clear();
        if (Selected is not { } branch) return;
        if (Picked is { Count: > 1 } many)
        {
            var can = Tools();
            Ui.Entry(menu, "Cut", CutSelected, "Ctrl+X", can.Cut);
            Ui.Entry(menu, "Copy", CopySelected, "Ctrl+C", can.Copy);
            Ui.Entry(menu, $"Delete {many.Count} items…", DeleteSelected, "Delete", can.Delete);
            Ui.Line(menu);
            Ui.Entry(menu, "Show more options (Send to, 7-Zip…)", WindowsMenu, "Shift+F10", can.Copy && SideBySide());
            Ui.Line(menu);
            Ui.Entry(menu, "Copy paths", CopyPaths, "Ctrl+Shift+C");
            Ui.Entry(menu, "Copy names", () => Ui.Copy(string.Join(Environment.NewLine, many.Select(b => b.Entry.Name))));
            return;
        }
        var e = branch.Entry;
        var onDisk = File.Exists(e.FullPath) || Directory.Exists(e.FullPath);
        Ui.Entry(menu, e.IsFolder ? "Open in Windows Explorer" : "Open", () => Ui.Open(e.FullPath), e.IsFolder ? "" : "Enter", onDisk);
        Ui.Entry(menu, "Show in Windows Explorer", () => Ui.ShowInExplorer(e.FullPath), "", onDisk);
        Ui.Entry(menu, "Show more options (Send to, 7-Zip…)", WindowsMenu, "Shift+F10", onDisk && !Busy);
        var tools = Tools();
        Ui.Line(menu);
        Ui.Entry(menu, "Cut", CutSelected, "Ctrl+X", tools.Cut);
        Ui.Entry(menu, "Copy", CopySelected, "Ctrl+C", tools.Copy);
        Ui.Entry(menu, "Paste", PasteHere, "Ctrl+V", tools.Paste);
        Ui.Entry(menu, "Rename…", RenameSelected, "F2", tools.Rename);
        Ui.Entry(menu, "Delete…", DeleteSelected, "Delete", tools.Delete);
        Ui.Line(menu);
        Ui.Entry(menu, "Copy path", () => Ui.Copy(e.FullPath), "Ctrl+Shift+C");
        Ui.Entry(menu, "Copy as path (in quotes)", () => Ui.Copy($"\"{e.FullPath}\""));
        Ui.Entry(menu, "Copy name", () => Ui.Copy(e.Name));
        Ui.Entry(menu, "Properties", () => ShellMenu.Properties(e.FullPath), "", onDisk);
        Ui.Line(menu);
        if (e.Id is not { } id)
        {
            Ui.Entry(menu, "Review matches", () => _session.ReviewMatches(branch.ProjectId));
            return;
        }
        if (e.IsFolder && !e.Missing) Ui.Entry(menu, "New folder inside…", () => NewFolder(branch.ProjectId, e.FullPath), "", onDisk);
        Ui.Entry(menu, "Add note", () => NoteRequested?.Invoke());
        Ui.Entry(menu, "View history", () => _session.ShowHistory(branch.Key.Type, id, e.Name));
        if (!branch.IsProject)
        {
            if (branch.CanFold) Ui.Entry(menu, branch.Open ? "Close folder" : "Open folder", () => Fold(branch), "Space");
            return;
        }
        Ui.Line(menu);
        Ui.Entry(menu, branch.Open ? "Close project" : "Open project", () => Toggle(branch.ProjectId), "Space");
        Ui.Entry(menu, "Open all folders", () => FoldAll(branch.ProjectId, true));
        Ui.Entry(menu, "Close all folders", () => FoldAll(branch.ProjectId, false));
        Ui.Entry(menu, "Check files now", () => _session.CheckNow(branch.ProjectId), "F5");
        var showing = _fold.ShowMissing.Contains(branch.ProjectId);
        Ui.Entry(menu, showing ? "Hide missing items" : "Show missing items", () => ShowMissing(branch.ProjectId, !showing));
        Ui.Line(menu);
        Ui.Entry(menu, "Remove project from app…", () => RemoveProject(branch.ProjectId));
    }

    /// <summary>Shows or hides the items of a project that are no longer on disk. Their notes and history are kept either way.</summary>
    public void ShowMissing(long projectId, bool show)
    {
        if (show) _fold.ShowMissing.Add(projectId);
        else _fold.ShowMissing.Remove(projectId);
        _open.Add(projectId);
        Load();
    }

    /// <summary>Removes a project from the app only. Its folder and files stay on disk.</summary>
    private void RemoveProject(long projectId)
    {
        var project = _session.Tracker.Projects.Get(projectId);
        if (!Ui.Ask($"Remove \"{project.Name}\" from the app?\n\nThe project folder and its files stay on disk:\n{project.RootPath}\n\n" +
                    "The project is no longer shown in the app. Its notes and history stay in the app's data but are not shown. " +
                    "You can open the folder again later with New, Existing project folder."))
            return;
        _session.Tracker.Projects.Remove(projectId);
        _open.Remove(projectId);
        _session.Refresh();
    }

    private void NewFolder(long projectId, string parent)
    {
        var dialog = new FormDialog("New folder");
        dialog.AddHint("The folder is created on disk inside:\n" + parent);
        var name = dialog.AddText("Folder name");
        var note = dialog.AddText("About this folder (optional)", "", true);
        Folder? made = null;
        if (!dialog.Run(() =>
            {
                made = _session.Tracker.Projects.AddFolder(projectId, parent, name.Text);
                if (!string.IsNullOrWhiteSpace(note.Text)) _session.Tracker.Notes.Add(projectId, TargetType.Folder, made.Id, note.Text);
            }, "Create"))
            return;
        _open.Add(projectId);
        Only(new MapKey(projectId, TargetType.Folder, made!.Id));
        _session.Refresh();
        BringIntoSight(_canvas.Selected);
    }

    // ---- the details of the selection, for the details panel ----

    public DetailItem? Details()
    {
        if (Selected is not { } branch) return null;
        if (Picked is { Count: > 1 } many) return DetailsOfMany(branch, many);
        var e = branch.Entry;
        var t = _session.Tracker;
        var project = t.Projects.Get(branch.ProjectId);
        var onDisk = File.Exists(e.FullPath) || Directory.Exists(e.FullPath);
        var facts = new List<(string, string)>();
        var more = new List<(string, Action)>();
        var problem = e.Waiting ? "Waiting for match. Use \"Review matches\" to answer."
            : e.Missing ? "Missing: not found on disk. Its record, notes and history are kept." : "";
        if (e.Waiting) more.Add(("Review matches", () => _session.ReviewMatches(project.Id)));
        else if (e.IsFolder && onDisk && !e.Missing) more.Add(("+  New folder", () => NewFolder(project.Id, e.FullPath)));

        if (branch.IsProject)
        {
            var progress = t.Milestones.Progress(project.Id);
            if (project.Description.Length > 0) facts.Add(("About", project.Description));
            facts.Add(("Type", project.ProjectType));
            facts.Add(("Progress", $"{progress.Percent:0.#}%"));
            facts.Add(("Full path", e.FullPath));
            more.Add(("Check now", () => _session.CheckNow(project.Id)));
            more.Add(("Remove from app…", () => RemoveProject(project.Id)));
            return new DetailItem(project.Id, e.Kind, e.Name, branch.Inside == 1 ? "Project · 1 item" : $"Project · {branch.Inside} items",
                e.FullPath, TargetType.Project, project.Id, facts, onDisk ? "" : "The project folder was not found.", onDisk,
                "General notes (VM details, notes, guidelines)", more);
        }

        var modified = e.ModifiedUtc ?? (e.IsFolder && onDisk ? Directory.GetLastWriteTimeUtc(e.FullPath) : null);
        if (modified is { } m) facts.Add(("Modified", Time.Show(m)));
        if (e.CreatedUtc is { } c) facts.Add(("Created", Time.Show(c)));
        var above = PathUtil.Parent(e.FullPath);
        facts.Add(("Location", PathUtil.Same(above, project.RootPath) ? "Project folder" : Path.GetRelativePath(project.RootPath, above)));
        if (!e.IsFolder && e.Id is { } file) facts.Add(("Last seen", Time.Show(t.Files.File(file).LastSeenAt)));
        facts.Add(("Full path", e.FullPath));
        var subtitle = e.SizeBytes is { } size ? $"{e.Kind.Label} · {Ui.Size(size)}" : e.Kind.Label;
        TargetType? type = e.Id is null ? null : e.IsFolder ? TargetType.Folder : TargetType.File;
        return new DetailItem(project.Id, e.Kind, e.Name, subtitle, e.FullPath, type, e.Id ?? 0, facts, problem, onDisk,
            e.IsFolder ? "About this folder: what it is and related info" : "File notes", more);
    }

    /// <summary>What the details panel shows while several items are picked.</summary>
    private static DetailItem DetailsOfMany(MapBranch focus, List<MapBranch> many)
    {
        var folders = many.Count(b => b.Entry.IsFolder);
        var files = many.Count - folders;
        var parts = new List<string>();
        if (folders > 0) parts.Add(folders == 1 ? "1 folder" : $"{folders} folders");
        if (files > 0) parts.Add(files == 1 ? "1 file" : $"{files} files");
        var size = many.Sum(b => b.Entry.SizeBytes ?? 0);
        if (files > 0) parts.Add(Ui.Size(size));
        const int shown = 12;
        var names = string.Join("\n", many.Take(shown).Select(b => b.Entry.Name)) + (many.Count > shown ? $"\n… and {many.Count - shown} more" : "");
        var facts = new List<(string, string)> { ("Selected", names) };
        return new DetailItem(focus.ProjectId, focus.Entry.Kind, $"{many.Count} items selected", string.Join(" · ", parts),
            string.Join(Environment.NewLine, many.Select(b => b.Entry.FullPath)), null, 0, facts, "", false, "", new(),
            "Select one item to see its notes");
    }
}
