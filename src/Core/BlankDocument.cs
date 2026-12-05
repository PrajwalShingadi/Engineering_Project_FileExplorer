using System.IO.Compression;
using System.Text;

namespace ProjectFileTracker.Core;

public enum NewFileKind { Text, Word, Excel }

/// <summary>The smallest empty files that Word, Excel and Notepad open without complaint.</summary>
public static class BlankDocument
{
    public static string Extension(NewFileKind kind) => kind switch { NewFileKind.Word => ".docx", NewFileKind.Excel => ".xlsx", _ => ".txt" };

    private const string Xml = "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n";
    private const string Packages = "http://schemas.openxmlformats.org/package/2006/";
    private const string Office = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private const string OfficeType = "application/vnd.openxmlformats-officedocument.";

    public static void Write(NewFileKind kind, Stream to)
    {
        if (kind == NewFileKind.Text) return;
        using var zip = new ZipArchive(to, ZipArchiveMode.Create, true);
        void Part(string name, string content)
        {
            using var writer = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false));
            writer.Write(Xml + content);
        }
        void Types(params (string Part, string Type)[] parts) => Part("[Content_Types].xml",
            $"<Types xmlns=\"{Packages}content-types\">" +
            "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>" +
            "<Default Extension=\"xml\" ContentType=\"application/xml\"/>" +
            string.Concat(parts.Select(p => $"<Override PartName=\"/{p.Part}\" ContentType=\"{OfficeType}{p.Type}+xml\"/>")) +
            "</Types>");
        void Links(string name, string type, string target) => Part(name,
            $"<Relationships xmlns=\"{Packages}relationships\"><Relationship Id=\"rId1\" Type=\"{Office}/{type}\" Target=\"{target}\"/></Relationships>");

        if (kind == NewFileKind.Word)
        {
            Types(("word/document.xml", "wordprocessingml.document.main"));
            Links("_rels/.rels", "officeDocument", "word/document.xml");
            Part("word/document.xml", "<w:document xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"><w:body><w:p/></w:body></w:document>");
            return;
        }
        const string main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        Types(("xl/workbook.xml", "spreadsheetml.sheet.main"), ("xl/worksheets/sheet1.xml", "spreadsheetml.worksheet"));
        Links("_rels/.rels", "officeDocument", "xl/workbook.xml");
        Part("xl/workbook.xml", $"<workbook xmlns=\"{main}\" xmlns:r=\"{Office}\"><sheets><sheet name=\"Sheet1\" sheetId=\"1\" r:id=\"rId1\"/></sheets></workbook>");
        Links("xl/_rels/workbook.xml.rels", "worksheet", "worksheets/sheet1.xml");
        Part("xl/worksheets/sheet1.xml", $"<worksheet xmlns=\"{main}\"><sheetData/></worksheet>");
    }
}
