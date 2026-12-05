namespace ProjectFileTracker.Core;

/// <summary>A place in the explorer: a project and a folder in it. No folder means the project's own folder.</summary>
public readonly record struct Location(long ProjectId, long? FolderId);

/// <summary>Back and forward, as in Windows File Explorer. Folders are remembered by record, so a rename does not break it.</summary>
public sealed class NavigationHistory
{
    private const int Limit = 100;
    private readonly List<Location> _back = new();
    private readonly List<Location> _forward = new();

    public Location? Current { get; private set; }
    public bool CanBack => _back.Count > 0;
    public bool CanForward => _forward.Count > 0;

    public void Go(Location to)
    {
        if (Current == to) return;
        if (Current is { } from)
        {
            _back.Add(from);
            if (_back.Count > Limit) _back.RemoveAt(0);
        }
        _forward.Clear();
        Current = to;
    }

    public Location? Back() => Step(_back, _forward);
    public Location? Forward() => Step(_forward, _back);

    private Location? Step(List<Location> from, List<Location> to)
    {
        if (from.Count == 0) return null;
        if (Current is { } here) to.Add(here);
        Current = from[^1];
        from.RemoveAt(from.Count - 1);
        return Current;
    }

    /// <summary>Forgets places that no longer exist, for example after a project is removed.</summary>
    public void Keep(Func<Location, bool> valid)
    {
        if (Current is { } c && !valid(c)) Current = null;
        foreach (var list in new[] { _back, _forward })
        {
            list.RemoveAll(x => !valid(x));
            // The end of each list is next to the current place; never leave two equal steps in a row.
            var next = Current;
            for (var i = list.Count - 1; i >= 0; i--)
            {
                if (list[i] == next) list.RemoveAt(i);
                else next = list[i];
            }
        }
    }
}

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

/// <param name="Label">What the "Type" column shows.</param>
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
