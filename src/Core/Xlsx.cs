using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace ProjectFileTracker.Core;

/// <summary>
/// Writes a plain Excel workbook (.xlsx) without any package: an .xlsx file is a zip of XML parts. Each sheet has a
/// bold first row that stays in view and can be filtered. Cells hold text, numbers, dates, times, hours, percentages
/// and formulas, so the file can be sorted and summed in Excel. It never overwrites a file.
/// </summary>
public sealed class Xlsx
{
    /// <summary>A number shown as hours with two decimals.</summary>
    public sealed record Hours(double Value);

    /// <summary>A share shown as a percentage; 0.5 is 50%.</summary>
    public sealed record Percent(double Value);

    /// <summary>An Excel formula without the "=", such as SUM(G2:G9).</summary>
    public sealed record Formula(string Text, Style Look = Style.Hours);

    /// <summary>Text in bold, for a total or a label.</summary>
    public sealed record Bold(string Text);

    public enum Style { Plain = 0, Header = 1, Date = 2, Time = 3, Hours = 4, Percent = 5, BoldText = 6, TotalHours = 7, Whole = 8, Title = 9, TotalPercent = 10 }

    public sealed class Sheet(string name)
    {
        public string Name { get; } = Clean(name);

        /// <summary>The rows. The first is the heading row, unless <see cref="Header"/> is false.</summary>
        public List<object?[]> Rows { get; } = new();

        /// <summary>Column widths in characters; columns without one get 12.</summary>
        public List<double> Widths { get; } = new();

        public bool Header { get; init; } = true;

        public Sheet Add(params object?[] cells)
        {
            Rows.Add(cells);
            return this;
        }

        private static string Clean(string name)
        {
            var s = new string(name.Where(c => "[]:*?/\\".IndexOf(c) < 0).ToArray()).Trim();
            return s.Length == 0 ? "Sheet" : s.Length > 31 ? s[..31] : s;
        }
    }

    public List<Sheet> Sheets { get; } = new();

    public Sheet AddSheet(string name, bool header = true)
    {
        var sheet = new Sheet(name) { Header = header };
        Sheets.Add(sheet);
        return sheet;
    }

    /// <summary>"A" for column 0, "AA" for column 26.</summary>
    public static string Column(int index)
    {
        var s = "";
        for (var n = index + 1; n > 0; n = (n - 1) / 26) s = (char)('A' + (n - 1) % 26) + s;
        return s;
    }

    /// <summary>Saves the workbook as a new file. A file that is already there is never replaced.</summary>
    public void Save(string path)
    {
        if (Sheets.Count == 0) throw new InvalidOperationException("A workbook needs a sheet.");
        if (Sheets.Select(s => s.Name.ToLowerInvariant()).Distinct().Count() != Sheets.Count) throw new InvalidOperationException("Two sheets have the same name.");
        using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
        using var zip = new ZipArchive(stream, ZipArchiveMode.Create);
        Part(zip, "[Content_Types].xml", ContentTypes());
        Part(zip, "_rels/.rels", """
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/></Relationships>
            """);
        Part(zip, "xl/workbook.xml", Workbook());
        Part(zip, "xl/_rels/workbook.xml.rels", WorkbookRels());
        Part(zip, "xl/styles.xml", Styles);
        for (var i = 0; i < Sheets.Count; i++) Part(zip, $"xl/worksheets/sheet{i + 1}.xml", SheetXml(Sheets[i]));
    }

    private static void Part(ZipArchive zip, string name, string xml)
    {
        using var writer = new StreamWriter(zip.CreateEntry(name, CompressionLevel.Optimal).Open(), new UTF8Encoding(false));
        writer.Write(xml);
    }

    private string ContentTypes()
    {
        var b = new StringBuilder("""<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">""");
        b.Append("""<Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/>""");
        b.Append("""<Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/>""");
        b.Append("""<Override PartName="/xl/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"/>""");
        for (var i = 1; i <= Sheets.Count; i++)
            b.Append($"""<Override PartName="/xl/worksheets/sheet{i}.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>""");
        return b.Append("</Types>").ToString();
    }

    private string Workbook()
    {
        var b = new StringBuilder("""<?xml version="1.0" encoding="UTF-8" standalone="yes"?><workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships"><sheets>""");
        for (var i = 0; i < Sheets.Count; i++) b.Append($"""<sheet name="{Escape(Sheets[i].Name)}" sheetId="{i + 1}" r:id="rId{i + 1}"/>""");
        b.Append("</sheets>");
        // Excel keeps each filter's range as a hidden name too.
        var names = new StringBuilder();
        for (var i = 0; i < Sheets.Count; i++)
            if (FilterRange(Sheets[i]) is { } range)
                names.Append($"""<definedName name="_xlnm._FilterDatabase" localSheetId="{i}" hidden="1">'{Escape(Sheets[i].Name.Replace("'", "''"))}'!{Absolute(range)}</definedName>""");
        if (names.Length > 0) b.Append("<definedNames>").Append(names).Append("</definedNames>");
        return b.Append("""<calcPr calcId="191029" fullCalcOnLoad="1"/></workbook>""").ToString();
    }

    private string WorkbookRels()
    {
        var b = new StringBuilder("""<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">""");
        for (var i = 1; i <= Sheets.Count; i++)
            b.Append($"""<Relationship Id="rId{i}" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet{i}.xml"/>""");
        b.Append($"""<Relationship Id="rId{Sheets.Count + 1}" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles" Target="styles.xml"/>""");
        return b.Append("</Relationships>").ToString();
    }

    /// <summary>"A1:H12" as "$A$1:$H$12".</summary>
    private static string Absolute(string range) =>
        string.Join(":", range.Split(':').Select(a => System.Text.RegularExpressions.Regex.Replace(a, @"^([A-Z]+)(\d+)$", "$$$1$$$2")));

    /// <summary>The heading row and the rows below it, up to the first empty row: what the filter buttons cover.</summary>
    private static string? FilterRange(Sheet sheet)
    {
        if (!sheet.Header || sheet.Rows.Count < 2) return null;
        var columns = sheet.Rows[0].Length;
        var last = 1;
        while (last < sheet.Rows.Count && sheet.Rows[last].Any(c => c is not null) && sheet.Rows[last].FirstOrDefault() is not Bold) last++;
        return $"A1:{Column(columns - 1)}{last}";
    }

    private static string SheetXml(Sheet sheet)
    {
        var b = new StringBuilder("""<?xml version="1.0" encoding="UTF-8" standalone="yes"?><worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">""");
        b.Append("""<sheetViews><sheetView workbookViewId="0">""");
        if (sheet.Header) b.Append("""<pane ySplit="1" topLeftCell="A2" activePane="bottomLeft" state="frozen"/>""");
        b.Append("</sheetView></sheetViews>");
        var columns = sheet.Rows.Count == 0 ? 0 : sheet.Rows.Max(r => r.Length);
        if (columns > 0)
        {
            b.Append("<cols>");
            for (var c = 0; c < columns; c++)
            {
                var width = c < sheet.Widths.Count ? sheet.Widths[c] : 12;
                b.Append($"""<col min="{c + 1}" max="{c + 1}" width="{width.ToString("0.##", CultureInfo.InvariantCulture)}" customWidth="1"/>""");
            }
            b.Append("</cols>");
        }
        b.Append("<sheetData>");
        for (var r = 0; r < sheet.Rows.Count; r++)
        {
            b.Append($"""<row r="{r + 1}">""");
            var row = sheet.Rows[r];
            for (var c = 0; c < row.Length; c++)
                if (row[c] is { } value) b.Append(Cell($"{Column(c)}{r + 1}", value, sheet.Header && r == 0));
            b.Append("</row>");
        }
        b.Append("</sheetData>");
        if (FilterRange(sheet) is { } range) b.Append($"""<autoFilter ref="{range}"/>""");
        return b.Append("</worksheet>").ToString();
    }

    private static string Cell(string at, object value, bool header)
    {
        static string N(double d) => d.ToString("R", CultureInfo.InvariantCulture);
        if (header) return Text(at, value.ToString() ?? "", Style.Header);
        return value switch
        {
            string s => Text(at, s, Style.Plain),
            Bold s => Text(at, s.Text, Style.BoldText),
            Hours h => $"""<c r="{at}" s="{(int)Style.Hours}"><v>{N(Math.Round(h.Value, 4))}</v></c>""",
            Percent p => $"""<c r="{at}" s="{(int)Style.Percent}"><v>{N(p.Value)}</v></c>""",
            Formula f => $"""<c r="{at}" s="{(int)f.Look}"><f>{Escape(f.Text)}</f></c>""",
            DateOnly d => $"""<c r="{at}" s="{(int)Style.Date}"><v>{d.DayNumber - new DateOnly(1899, 12, 30).DayNumber}</v></c>""",
            TimeOnly t => $"""<c r="{at}" s="{(int)Style.Time}"><v>{N(t.ToTimeSpan().TotalDays)}</v></c>""",
            int i => $"""<c r="{at}" s="{(int)Style.Whole}"><v>{i}</v></c>""",
            double d => $"""<c r="{at}"><v>{N(d)}</v></c>""",
            (string s, Style look) => Text(at, s, look),
            _ => Text(at, value.ToString() ?? "", Style.Plain),
        };
    }

    private static string Text(string at, string text, Style look) =>
        $"""<c r="{at}" t="inlineStr"{(look == Style.Plain ? "" : $" s=\"{(int)look}\"")}><is><t xml:space="preserve">{Escape(text)}</t></is></c>""";

    /// <summary>Escapes text for XML and leaves out characters XML cannot hold.</summary>
    private static string Escape(string text)
    {
        var b = new StringBuilder(text.Length);
        foreach (var ch in text)
        {
            if (ch < 0x20 && ch is not ('\t' or '\n' or '\r')) continue;
            b.Append(ch switch { '&' => "&amp;", '<' => "&lt;", '>' => "&gt;", '"' => "&quot;", _ => ch.ToString() });
        }
        return b.ToString();
    }

    // Styles, in the order of the Style enum: plain, heading, date, time, hours, percent, bold, total hours, whole number,
    // title, total percent.
    private const string Styles = """
        <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
        <styleSheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
        <numFmts count="2"><numFmt numFmtId="164" formatCode="ddd dd mmm yyyy"/><numFmt numFmtId="165" formatCode="hh:mm"/></numFmts>
        <fonts count="3"><font><sz val="11"/><name val="Calibri"/><family val="2"/></font><font><b/><sz val="11"/><name val="Calibri"/><family val="2"/></font><font><b/><sz val="15"/><name val="Calibri"/><family val="2"/></font></fonts>
        <fills count="3"><fill><patternFill patternType="none"/></fill><fill><patternFill patternType="gray125"/></fill><fill><patternFill patternType="solid"><fgColor rgb="FFEAF0FF"/><bgColor indexed="64"/></patternFill></fill></fills>
        <borders count="3"><border><left/><right/><top/><bottom/><diagonal/></border><border><left/><right/><top/><bottom style="thin"><color rgb="FF9AA8C7"/></bottom><diagonal/></border><border><left/><right/><top style="thin"><color rgb="FF9AA8C7"/></top><bottom/><diagonal/></border></borders>
        <cellStyleXfs count="1"><xf numFmtId="0" fontId="0" fillId="0" borderId="0"/></cellStyleXfs>
        <cellXfs count="11">
        <xf numFmtId="0" fontId="0" fillId="0" borderId="0" xfId="0"/>
        <xf numFmtId="0" fontId="1" fillId="2" borderId="1" xfId="0" applyFont="1" applyFill="1" applyBorder="1"/>
        <xf numFmtId="164" fontId="0" fillId="0" borderId="0" xfId="0" applyNumberFormat="1"/>
        <xf numFmtId="165" fontId="0" fillId="0" borderId="0" xfId="0" applyNumberFormat="1"/>
        <xf numFmtId="2" fontId="0" fillId="0" borderId="0" xfId="0" applyNumberFormat="1"/>
        <xf numFmtId="9" fontId="0" fillId="0" borderId="0" xfId="0" applyNumberFormat="1"/>
        <xf numFmtId="0" fontId="1" fillId="0" borderId="2" xfId="0" applyFont="1" applyBorder="1"/>
        <xf numFmtId="2" fontId="1" fillId="0" borderId="2" xfId="0" applyNumberFormat="1" applyFont="1" applyBorder="1"/>
        <xf numFmtId="1" fontId="0" fillId="0" borderId="0" xfId="0" applyNumberFormat="1"/>
        <xf numFmtId="0" fontId="2" fillId="0" borderId="0" xfId="0" applyFont="1"/>
        <xf numFmtId="9" fontId="1" fillId="0" borderId="2" xfId="0" applyNumberFormat="1" applyFont="1" applyBorder="1"/>
        </cellXfs>
        <cellStyles count="1"><cellStyle name="Normal" xfId="0" builtinId="0"/></cellStyles>
        </styleSheet>
        """;
}
