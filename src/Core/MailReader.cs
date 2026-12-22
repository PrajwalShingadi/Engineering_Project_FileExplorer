using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace ProjectFileTracker.Core;

/// <summary>What can be read from a saved mail to fill in its details. Empty text and a null date mean "not found".</summary>
public sealed record MailInfo(string Subject, string From, string To, DateTimeOffset? Date);

/// <summary>
/// Reads the subject, sender, recipients and date of a saved mail: Outlook .msg files and .eml files.
/// It only reads, and only when the user asks for the details of a mail. Nothing is written to the file.
/// </summary>
public static class MailReader
{
    // Older mails name code pages such as windows-1252, which .NET only knows once this is registered.
    static MailReader() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    public static bool CanRead(string path) =>
        path.EndsWith(".msg", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".eml", StringComparison.OrdinalIgnoreCase);

    /// <summary>Reads a mail file. Throws an ArgumentException with a plain message when it cannot be read.</summary>
    public static MailInfo Read(string path)
    {
        if (!File.Exists(path)) throw new ArgumentException("The mail file was not found:\n" + path);
        byte[] bytes;
        try { bytes = File.ReadAllBytes(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new ArgumentException("The mail file could not be opened. Close it in Outlook and try again.\n" + e.Message);
        }
        try
        {
            if (path.EndsWith(".msg", StringComparison.OrdinalIgnoreCase)) return Msg(bytes);
            if (path.EndsWith(".eml", StringComparison.OrdinalIgnoreCase)) return Eml(bytes);
        }
        // A mail comes from outside, so whatever goes wrong inside it ends as this message and the details can be typed.
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            throw new ArgumentException("This mail file could not be read. Enter the details by hand.");
        }
        throw new ArgumentException("Only .msg and .eml mail files can be read.");
    }

    // ---- .eml: internet mail headers ----

    public static MailInfo Eml(byte[] bytes)
    {
        // Headers end at the first empty line. They are ASCII, with non-ASCII text in encoded words.
        var text = Encoding.Latin1.GetString(bytes);
        var end = text.IndexOf("\r\n\r\n", StringComparison.Ordinal);
        if (end < 0) end = text.IndexOf("\n\n", StringComparison.Ordinal);
        var headers = Headers(end < 0 ? text : text[..end]);
        string Get(string name) => headers.TryGetValue(name, out var v) ? Decode(v) : "";
        return new MailInfo(Get("Subject"), Get("From"), Get("To"), ParseDate(Get("Date")));
    }

    /// <summary>The headers of a mail, with folded lines joined. The first of a repeated header wins.</summary>
    public static Dictionary<string, string> Headers(string block)
    {
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string? name = null;
        var value = new StringBuilder();
        void Keep() { if (name is not null) headers.TryAdd(name, value.ToString().Trim()); }
        foreach (var line in block.Replace("\r\n", "\n").Split('\n'))
        {
            if (line.Length > 0 && (line[0] == ' ' || line[0] == '\t'))
            {
                if (name is not null) value.Append(' ').Append(line.Trim());
                continue;
            }
            var colon = line.IndexOf(':');
            if (colon <= 0) continue;
            Keep();
            name = line[..colon].Trim();
            value.Clear().Append(line[(colon + 1)..].Trim());
        }
        Keep();
        return headers;
    }

    private static readonly Regex EncodedWord = new(@"=\?([^?]+)\?([BbQq])\?([^?]*)\?=", RegexOptions.Compiled);

    /// <summary>Decodes "=?utf-8?B?...?=" and "=?iso-8859-1?Q?...?=" parts of a header.</summary>
    public static string Decode(string value)
    {
        // Spaces between two encoded words are not part of the text.
        value = Regex.Replace(value, @"(\?=)\s+(=\?)", "$1$2");
        return EncodedWord.Replace(value, m =>
        {
            Encoding encoding;
            try { encoding = Encoding.GetEncoding(m.Groups[1].Value.Split('*')[0]); }
            // .NET refuses some old ones, such as UTF-7, in its own way: those are read as plain text too.
            catch (Exception e) when (e is ArgumentException or NotSupportedException) { encoding = Encoding.UTF8; }
            var data = m.Groups[3].Value;
            try
            {
                if (m.Groups[2].Value is "B" or "b") return encoding.GetString(Convert.FromBase64String(data));
                var raw = new List<byte>();
                for (var i = 0; i < data.Length; i++)
                {
                    if (data[i] == '_') raw.Add((byte)' ');
                    else if (data[i] == '=' && i + 2 < data.Length) { raw.Add(Convert.ToByte(data.Substring(i + 1, 2), 16)); i += 2; }
                    else raw.Add((byte)data[i]);
                }
                return encoding.GetString(raw.ToArray());
            }
            catch (FormatException) { return m.Value; }
        });
    }

    /// <summary>Reads a mail date such as "Tue, 9 Dec 2026 14:05:00 +0100 (CET)".</summary>
    public static DateTimeOffset? ParseDate(string value)
    {
        value = Regex.Replace(value, @"\([^)]*\)", "").Trim();
        var comma = value.IndexOf(',');
        if (comma >= 0) value = value[(comma + 1)..].Trim();
        value = Regex.Replace(value, @"\s+", " ");
        value = Regex.Replace(value, @" (GMT|UT|UTC|Z)$", " +0000");
        var zone = Regex.Match(value, @" ([+-])(\d\d)(\d\d)$");
        if (zone.Success) value = value[..zone.Index] + $" {zone.Groups[1].Value}{zone.Groups[2].Value}:{zone.Groups[3].Value}";
        string[] formats = { "d MMM yyyy H:mm:ss zzz", "d MMM yyyy H:mm zzz", "d MMM yyyy H:mm:ss", "d MMM yyyy H:mm" };
        return DateTimeOffset.TryParseExact(value, formats, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var date) ? date : null;
    }

    // ---- .msg: an Outlook item, stored as a compound file ----

    private const ushort Subject = 0x0037, SenderName = 0x0C1A, SenderEmail = 0x0C1F, SenderSmtp = 0x5D01, DisplayTo = 0x0E04;
    private const ushort SubmitTime = 0x0039, DeliveryTime = 0x0E06, InternetHeaders = 0x007D;
    private const ushort Unicode = 0x001F, Ansi = 0x001E, FileTime = 0x0040;

    public static MailInfo Msg(byte[] bytes)
    {
        var file = new CompoundFile(bytes);
        var streams = file.RootStreams();
        string Text(ushort id)
        {
            if (streams.TryGetValue($"__substg1.0_{id:X4}{Unicode:X4}", out var unicode)) return Encoding.Unicode.GetString(unicode).TrimEnd('\0').Trim();
            if (streams.TryGetValue($"__substg1.0_{id:X4}{Ansi:X4}", out var ansi)) return Encoding.Latin1.GetString(ansi).TrimEnd('\0').Trim();
            return "";
        }

        var name = Text(SenderName);
        var address = Text(SenderSmtp);
        if (address.Length == 0 && Text(SenderEmail) is { } e && e.Contains('@')) address = e;
        var from = address.Length == 0 ? name : name.Length == 0 || name == address ? address : $"{name} <{address}>";

        DateTimeOffset? date = null;
        // Fixed-size values are in the properties stream: a 32-byte header, then 16 bytes for each value.
        if (streams.TryGetValue("__properties_version1.0", out var props))
        {
            DateTimeOffset? Time(ushort id)
            {
                for (var at = 32; at + 16 <= props.Length; at += 16)
                    if (BitConverter.ToUInt16(props, at) == FileTime && BitConverter.ToUInt16(props, at + 2) == id)
                    {
                        var ticks = BitConverter.ToInt64(props, at + 8);
                        return ticks <= 0 ? null : new DateTimeOffset(DateTime.FromFileTimeUtc(ticks));
                    }
                return null;
            }
            date = Time(SubmitTime) ?? Time(DeliveryTime);
        }
        // A received mail also keeps its internet headers, which have the sender's own time.
        if (date is null && Text(InternetHeaders) is { Length: > 0 } internet && Headers(internet).TryGetValue("Date", out var d)) date = ParseDate(d);

        return new MailInfo(Text(Subject), from, Text(DisplayTo), date);
    }

    /// <summary>Just enough of the compound file format to read the streams at the top of a .msg file.</summary>
    private sealed class CompoundFile
    {
        private const uint EndOfChain = 0xFFFFFFFE, Free = 0xFFFFFFFF;
        private readonly byte[] _data;
        private readonly int _sector, _miniSector;
        private readonly uint _miniCutoff;
        private readonly List<uint> _fat = new(), _miniFat = new();
        private readonly List<(string Name, int Type, uint Left, uint Right, uint Child, uint Start, long Size)> _entries = new();
        private readonly byte[] _miniStream;

        public CompoundFile(byte[] data)
        {
            _data = data;
            if (data.Length < 512 || BitConverter.ToUInt64(data, 0) != 0xE11AB1A1E011CFD0) throw new InvalidDataException("Not a compound file.");
            _sector = 1 << BitConverter.ToUInt16(data, 0x1E);
            _miniSector = 1 << BitConverter.ToUInt16(data, 0x20);
            if (_sector is not (512 or 4096) || _miniSector != 64) throw new InvalidDataException("Unknown sector size.");
            _miniCutoff = BitConverter.ToUInt32(data, 0x38);

            // Where the allocation table is: the first 109 places are in the header, the rest in a chain of sectors.
            var fatSectors = new List<uint>();
            for (var i = 0; i < 109; i++) fatSectors.Add(BitConverter.ToUInt32(data, 0x4C + i * 4));
            var difat = BitConverter.ToUInt32(data, 0x44);
            var passed = new HashSet<uint>();
            while (difat < EndOfChain)
            {
                if (!passed.Add(difat)) throw new InvalidDataException("The table of the file goes round in a circle.");
                var at = Offset(difat);
                for (var i = 0; i < _sector / 4 - 1; i++) fatSectors.Add(BitConverter.ToUInt32(data, at + i * 4));
                difat = BitConverter.ToUInt32(data, at + _sector - 4);
            }
            // No sector holds two parts of the table. Without this a tiny file could claim a table of gigabytes.
            var listed = new HashSet<uint>();
            foreach (var s in fatSectors.Where(s => s < EndOfChain))
            {
                if (!listed.Add(s)) throw new InvalidDataException("The table of the file lists a sector twice.");
                var at = Offset(s);
                for (var i = 0; i < _sector / 4; i++) _fat.Add(BitConverter.ToUInt32(data, at + i * 4));
            }

            var miniFat = Chain(BitConverter.ToUInt32(data, 0x3C), long.MaxValue);
            for (var i = 0; i + 4 <= miniFat.Length; i += 4) _miniFat.Add(BitConverter.ToUInt32(miniFat, i));

            var directory = Chain(BitConverter.ToUInt32(data, 0x30), long.MaxValue);
            for (var at = 0; at + 128 <= directory.Length; at += 128)
            {
                var length = Math.Clamp((int)BitConverter.ToUInt16(directory, at + 0x40), 2, 64);
                _entries.Add((Encoding.Unicode.GetString(directory, at, length - 2), directory[at + 0x42],
                    BitConverter.ToUInt32(directory, at + 0x44), BitConverter.ToUInt32(directory, at + 0x48),
                    BitConverter.ToUInt32(directory, at + 0x4C), BitConverter.ToUInt32(directory, at + 0x74),
                    (long)BitConverter.ToUInt32(directory, at + 0x78)));
            }
            if (_entries.Count == 0 || _entries[0].Type != 5) throw new InvalidDataException("No root entry.");
            _miniStream = Chain(_entries[0].Start, _entries[0].Size);
        }

        private int Offset(uint sector)
        {
            var at = (long)(sector + 1) * _sector;
            if (at + _sector > _data.Length) throw new InvalidDataException("A sector is outside the file.");
            return (int)at;
        }

        private byte[] Chain(uint start, long size)
        {
            var bytes = new List<byte>();
            var most = _data.Length / _sector; // a longer chain than the file has sectors goes round in a circle
            for (var (s, count) = (start, 0); s < EndOfChain && s != Free; s = _fat[(int)s], count++)
            {
                if (count >= most) throw new InvalidDataException("A chain goes round in a circle.");
                bytes.AddRange(new ArraySegment<byte>(_data, Offset(s), _sector));
                if (bytes.Count >= size || s >= _fat.Count) break;
            }
            return size < bytes.Count ? bytes.Take((int)size).ToArray() : bytes.ToArray();
        }

        private byte[] MiniChain(uint start, long size)
        {
            var bytes = new List<byte>();
            var most = _miniStream.Length / _miniSector;
            for (var (s, count) = (start, 0); s < EndOfChain && s < _miniFat.Count; s = _miniFat[(int)s], count++)
            {
                if (count >= most) throw new InvalidDataException("A chain goes round in a circle.");
                var at = (int)s * _miniSector;
                if (at + _miniSector > _miniStream.Length) throw new InvalidDataException("A mini sector is outside the file.");
                bytes.AddRange(new ArraySegment<byte>(_miniStream, at, _miniSector));
                if (bytes.Count >= size) break;
            }
            return bytes.Take((int)Math.Min(size, bytes.Count)).ToArray();
        }

        /// <summary>The streams directly inside the root, by name. Attachments and recipients are left out.</summary>
        public Dictionary<string, byte[]> RootStreams()
        {
            var found = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            var pending = new Stack<uint>();
            pending.Push(_entries[0].Child);
            var seen = new HashSet<uint>();
            long total = 0; // streams share no sectors, so together they are never bigger than the file
            while (pending.Count > 0)
            {
                var i = pending.Pop();
                if (i >= _entries.Count || !seen.Add(i)) continue;
                var e = _entries[(int)i];
                pending.Push(e.Left);
                pending.Push(e.Right);
                if (e.Type != 2) continue;
                if ((total += e.Size) > _data.Length) throw new InvalidDataException("The parts are bigger than the file.");
                found.TryAdd(e.Name, e.Size < _miniCutoff ? MiniChain(e.Start, e.Size) : Chain(e.Start, e.Size));
            }
            return found;
        }
    }
}
