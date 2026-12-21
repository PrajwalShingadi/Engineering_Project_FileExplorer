namespace ProjectFileTracker.Desktop;

/// <summary>
/// A big number drawn as 5×7 dot glyphs, like the read-out of an instrument. Every cell of the matrix is drawn, the
/// unlit ones too (and the gap column between glyphs), so the dots line up into a grid. The size follows the text:
/// 7 dots tall, and one dot column between glyphs.
/// </summary>
/// <remarks>Glyphs: digits, %, /, :, space, ., -, +, h, d and m. Anything else is drawn as a space.</remarks>
public sealed class DotFigure : ChartElement
{
    private static readonly Dictionary<char, string[]> Glyphs = new()
    {
        ['0'] = new[] { " ### ", "#   #", "#   #", "#   #", "#   #", "#   #", " ### " },
        ['1'] = new[] { "  #  ", " ##  ", "  #  ", "  #  ", "  #  ", "  #  ", " ### " },
        ['2'] = new[] { " ### ", "#   #", "    #", "   # ", "  #  ", " #   ", "#####" },
        ['3'] = new[] { " ### ", "#   #", "    #", "  ## ", "    #", "#   #", " ### " },
        ['4'] = new[] { "   # ", "  ## ", " # # ", "#  # ", "#####", "   # ", "   # " },
        ['5'] = new[] { "#####", "#    ", "#### ", "    #", "    #", "#   #", " ### " },
        ['6'] = new[] { "  ## ", " #   ", "#    ", "#### ", "#   #", "#   #", " ### " },
        ['7'] = new[] { "#####", "    #", "   # ", "  #  ", " #   ", " #   ", " #   " },
        ['8'] = new[] { " ### ", "#   #", "#   #", " ### ", "#   #", "#   #", " ### " },
        ['9'] = new[] { " ### ", "#   #", "#   #", " ####", "    #", "   # ", " ##  " },
        ['%'] = new[] { "##   ", "##  #", "   # ", "  #  ", " #   ", "#  ##", "   ##" },
        ['/'] = new[] { "    #", "    #", "   # ", "  #  ", " #   ", "#    ", "#    " },
        [':'] = new[] { " ", " ", "#", " ", "#", " ", " " },
        ['.'] = new[] { " ", " ", " ", " ", " ", " ", "#" },
        [' '] = new[] { "   ", "   ", "   ", "   ", "   ", "   ", "   " },
        ['-'] = new[] { "     ", "     ", "     ", " ### ", "     ", "     ", "     " },
        ['+'] = new[] { "     ", "  #  ", "  #  ", "#####", "  #  ", "  #  ", "     " },
        ['h'] = new[] { "#    ", "#    ", "# ## ", "##  #", "#   #", "#   #", "#   #" },
        ['d'] = new[] { "    #", "    #", " ## #", "#  ##", "#   #", "#   #", " ####" },
        ['m'] = new[] { "     ", "     ", "## # ", "# # #", "# # #", "# # #", "# # #" },
    };

    private string _text = "";
    private double _pitch = 8, _radius = 2.85;
    private string _litKey = "Ink", _offKey = "DotOff";
    private Geometry _lit = Geometry.Empty, _off = Geometry.Empty;

    /// <summary>The figure, such as "38%", "4/6" or "14:30".</summary>
    public string Text
    {
        get => _text;
        set
        {
            if (_text == (value ?? "")) return;
            _text = value ?? "";
            Changed();
        }
    }

    /// <summary>Distance between dot centres (8: the figure is 56 tall).</summary>
    public double Pitch { get => _pitch; set { _pitch = value; Changed(); } }

    public double DotRadius { get => _radius; set { _radius = value; Changed(); } }

    /// <summary>Colour key of the lit dots (Ink).</summary>
    public string LitKey { get => _litKey; set { _litKey = value; Repaint(); } }

    /// <summary>Colour key of the unlit dots (DotOff).</summary>
    public string OffKey { get => _offKey; set { _offKey = value; Repaint(); } }

    private static string[] Glyph(char c) => Glyphs.TryGetValue(c == '\u2212' ? '-' : c, out var g) ? g : Glyphs[' '];

    /// <summary>How many dot columns a text takes, gap columns included.</summary>
    public static int Columns(string text)
    {
        var n = 0;
        for (var i = 0; i < text.Length; i++) n += (i > 0 ? 1 : 0) + Glyph(text[i])[0].Length;
        return n;
    }

    protected override Size MeasureOverride(Size available) => new(Columns(_text) * _pitch, 7 * _pitch);

    protected override void Build(Size size)
    {
        var lit = new List<Point>();
        var off = new List<Point>();
        var x = 0;
        Point At(int column, int row) => new(column * _pitch + _pitch / 2, row * _pitch + _pitch / 2);
        for (var k = 0; k < _text.Length; k++)
        {
            if (k > 0)
            {
                for (var y = 0; y < 7; y++) off.Add(At(x, y)); // the gap column, unlit
                x++;
            }
            var g = Glyph(_text[k]);
            for (var c = 0; c < g[0].Length; c++, x++)
                for (var y = 0; y < 7; y++)
                    (g[y][c] == '#' ? lit : off).Add(At(x, y));
        }
        _lit = Dots(lit, _radius);
        _off = Dots(off, _radius);
    }

    protected override void Draw(DrawingContext dc, Size size)
    {
        dc.DrawGeometry(Paint(_offKey), null, _off);
        dc.DrawGeometry(Paint(_litKey), null, _lit);
    }

    protected override Hit? HitAt(Point point) => null;

    protected override string Summary() => _text;
}
