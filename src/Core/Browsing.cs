namespace ProjectFileTracker.Core;

/// <summary>Sorts names the way people read numbers: 5.2 comes before 5.10.</summary>
public sealed class NaturalComparer : IComparer<string>
{
    public static readonly NaturalComparer Instance = new();

    public int Compare(string? x, string? y)
    {
        var a = x ?? "";
        var b = y ?? "";
        int i = 0, j = 0;
        while (i < a.Length && j < b.Length)
        {
            if (char.IsAsciiDigit(a[i]) && char.IsAsciiDigit(b[j]))
            {
                int startA = i, startB = j;
                while (i < a.Length && char.IsAsciiDigit(a[i])) i++;
                while (j < b.Length && char.IsAsciiDigit(b[j])) j++;
                var numberA = a.AsSpan(startA, i - startA).TrimStart('0');
                var numberB = b.AsSpan(startB, j - startB).TrimStart('0');
                if (numberA.Length != numberB.Length) return numberA.Length.CompareTo(numberB.Length);
                var difference = numberA.SequenceCompareTo(numberB);
                if (difference != 0) return difference;
            }
            else
            {
                var difference = char.ToUpperInvariant(a[i]).CompareTo(char.ToUpperInvariant(b[j]));
                if (difference != 0) return difference;
                i++;
                j++;
            }
        }
        var rest = (a.Length - i).CompareTo(b.Length - j);
        return rest != 0 ? rest : string.CompareOrdinal(a, b);
    }
}

public enum ItemKind { Folder, Mail, Pdf, Word, Excel, PowerPoint, Drawing, Image, Archive, Media, Text, Other }

/// <param name="Label">What kind of file it is, in words.</param>
/// <param name="Tag">Up to four letters shown on the file's icon.</param>
public sealed record KindInfo(ItemKind Kind, string Label, string Tag);

public static class FileKinds
{
    public static readonly KindInfo Folder = new(ItemKind.Folder, "Folder", "");

    public static KindInfo Of(string name)
    {
        var extension = Path.GetExtension(name).TrimStart('.').ToLowerInvariant();
        var tag = extension.Length == 0 ? "" : extension[..Math.Min(4, extension.Length)].ToUpperInvariant();
        var (kind, label) = extension switch
        {
            "msg" or "eml" => (ItemKind.Mail, "Mail"),
            "pdf" => (ItemKind.Pdf, "PDF document"),
            "doc" or "docx" or "docm" or "dot" or "dotx" or "rtf" => (ItemKind.Word, "Word document"),
            "xls" or "xlsx" or "xlsm" or "xlsb" or "xltx" or "csv" => (ItemKind.Excel, "Excel workbook"),
            "ppt" or "pptx" or "pptm" => (ItemKind.PowerPoint, "Presentation"),
            "dwg" or "dxf" or "dwf" or "dgn" or "vsd" or "vsdx" => (ItemKind.Drawing, "Drawing"),
            "png" or "jpg" or "jpeg" or "gif" or "bmp" or "tif" or "tiff" or "svg" or "heic" or "webp" => (ItemKind.Image, "Image"),
            "zip" or "7z" or "rar" or "tar" or "gz" => (ItemKind.Archive, "Archive"),
            "mp4" or "avi" or "mov" or "mkv" or "mp3" or "wav" => (ItemKind.Media, "Video or audio"),
            "txt" or "log" or "md" or "xml" or "json" or "ini" or "cfg" => (ItemKind.Text, "Text file"),
            "" => (ItemKind.Other, "File"),
            _ => (ItemKind.Other, extension.ToUpperInvariant() + " file")
        };
        return new KindInfo(kind, label, tag);
    }
}
