using System.Buffers;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace ProjectFileTracker.Core;

public static class PathUtil
{
    public static StringComparer Comparer => OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
    private static StringComparison Comparison => OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    public static string Normalize(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
    public static bool Same(string a, string b) => string.Equals(a, b, Comparison);

    public static bool IsUnder(string path, string folder)
    {
        // The top of a drive keeps its separator ("D:\"), so it must not be given a second one.
        var start = Path.TrimEndingDirectorySeparator(folder);
        if (!Path.EndsInDirectorySeparator(start)) start += Path.DirectorySeparatorChar;
        return path.Length > start.Length && path.StartsWith(start, Comparison);
    }

    /// <summary>Whether a path is a whole drive, such as D:\. A network share is not one.</summary>
    public static bool IsDrive(string path) => Path.EndsInDirectorySeparator(Path.TrimEndingDirectorySeparator(path));

    public static string Parent(string path) => Path.GetDirectoryName(path) ?? "";

    /// <summary>Names the app never tracks (Office lock files, temporary files, Windows helper files).</summary>
    public static bool IsIgnored(string name) =>
        name.StartsWith("~$", StringComparison.Ordinal)
        || name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)
        || name.Equals("Thumbs.db", StringComparison.OrdinalIgnoreCase)
        || name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase);

    /// <summary>Returns a warning when file identity may be unreliable at this location.</summary>
    public static string? LocationWarning(string root)
    {
        if (!OperatingSystem.IsWindows()) return null;
        if (root.StartsWith(@"\\", StringComparison.Ordinal)) return "This folder is on a network location. Renames and moves may not be recognised reliably.";
        try
        {
            var drive = new DriveInfo(Path.GetPathRoot(root)!);
            if (drive.DriveType == DriveType.Network) return "This folder is on a network drive. Renames and moves may not be recognised reliably.";
            if (!drive.DriveFormat.Equals("NTFS", StringComparison.OrdinalIgnoreCase) && !drive.DriveFormat.Equals("ReFS", StringComparison.OrdinalIgnoreCase))
                return $"This drive uses {drive.DriveFormat}. Renames and moves may not be recognised reliably.";
        }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException) { }
        return null;
    }
}

/// <summary>What a file or folder may be called.</summary>
public static class ItemNames
{
    private static readonly string[] Reserved = { "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9" };

    /// <summary>Returns the name without outer spaces, or says why Windows or the app cannot use it.</summary>
    public static string Check(string name)
    {
        name = name.Trim();
        if (name.Length == 0) throw new ArgumentException("Enter a name.");
        if (name.IndexOfAny("\\/:*?\"<>|".ToCharArray()) >= 0 || name.Any(char.IsControl))
            throw new ArgumentException("A name cannot contain any of these: \\ / : * ? \" < > |");
        if (name.EndsWith('.')) throw new ArgumentException("A name cannot end with a full stop.");
        if (Reserved.Contains(name.Split('.')[0].TrimEnd(), StringComparer.OrdinalIgnoreCase))
            throw new ArgumentException("Windows keeps that name for itself. Choose another.");
        if (PathUtil.IsIgnored(name)) throw new ArgumentException("The app does not track temporary files with that name. Choose another.");
        return name;
    }
}

public readonly record struct FileIdentity(string VolumeSerial, string FileId)
{
    public bool IsUsable => FileId.Length > 0 && FileId.Trim('0').Length > 0;
}

public sealed record DiskItem(string Path, bool IsFolder, FileIdentity Identity, long Size, DateTime CreatedUtc, DateTime ModifiedUtc, bool CloudOnly);

public sealed record DiskSnapshot(List<DiskItem> Items, List<(string Path, string Problem)> Unreadable);

/// <summary>Read-only access to the disk. Nothing here writes to user files or changes their timestamps.</summary>
public static class DiskReader
{
    private const FileAttributes RecallOnOpen = (FileAttributes)0x40000;
    private const FileAttributes RecallOnDataAccess = (FileAttributes)0x400000;

    public static DiskSnapshot Scan(string root, CancellationToken stop = default)
    {
        var items = new List<DiskItem>();
        var unreadable = new List<(string, string)>();
        var pending = new Stack<string>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            stop.ThrowIfCancellationRequested();
            var folder = pending.Pop();
            var start = items.Count;
            // On Windows a whole folder, with the ID of every item in it, is read in one go.
            if (!OperatingSystem.IsWindows() || !TryReadFolder(folder, items, unreadable)) ReadFolder(folder, items, unreadable);
            for (var i = start; i < items.Count; i++) if (items[i].IsFolder) pending.Push(items[i].Path);
        }
        return new DiskSnapshot(items, unreadable);
    }

    /// <summary>Reads a folder item by item. Used where a folder cannot be read in one go.</summary>
    private static void ReadFolder(string folder, List<DiskItem> items, List<(string, string)> unreadable)
    {
        List<FileSystemInfo> entries;
        try
        {
            var options = new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = false };
            entries = new DirectoryInfo(folder).EnumerateFileSystemInfos("*", options).ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            unreadable.Add((folder, e.Message));
            return;
        }
        foreach (var entry in entries)
        {
            if (PathUtil.IsIgnored(entry.Name)) continue;
            try
            {
                // Shortcut-style folders (links, junctions) are not followed, to avoid loops.
                if (entry.LinkTarget is not null) continue;
                if (!entry.Exists) continue;
                items.Add(Item(entry, Identity(entry.FullName)));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or Win32Exception)
            {
                unreadable.Add((entry.FullName, e.Message));
            }
        }
    }

    private static DiskItem Item(FileSystemInfo info, FileIdentity identity)
    {
        var isFolder = info is DirectoryInfo;
        return new DiskItem(info.FullName, isFolder, identity, isFolder ? 0 : ((FileInfo)info).Length,
            info.CreationTimeUtc, info.LastWriteTimeUtc, IsCloudOnly(info.Attributes));
    }

    private static bool IsCloudOnly(FileAttributes a) => (a & (FileAttributes.Offline | RecallOnOpen | RecallOnDataAccess)) != 0;

    /// <summary>
    /// Whether a file has not been written to for a while. A file that cannot be read but is settled is kept open
    /// by another program rather than being saved.
    /// </summary>
    public static bool Settled(DiskItem item) => DateTime.UtcNow - item.ModifiedUtc > TimeSpan.FromSeconds(30);

    public static DiskItem? Read(string path)
    {
        FileSystemInfo info = Directory.Exists(path) ? new DirectoryInfo(path) : new FileInfo(path);
        if (!info.Exists) return null;
        return Item(info, Identity(info.FullName));
    }

    /// <summary>
    /// Whether another program is writing the file right now: it was changed in the last moments and cannot be opened
    /// without letting others write to it. Nothing is read.
    /// </summary>
    public static bool BeingWritten(DiskItem item)
    {
        if (item.IsFolder || item.CloudOnly || Settled(item)) return false;
        try
        {
            using var stream = new FileStream(item.Path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            var now = new FileInfo(item.Path);
            return !now.Exists || now.Length != item.Size || now.LastWriteTimeUtc != item.ModifiedUtc;
        }
        catch (FileNotFoundException) { return false; }
        catch (DirectoryNotFoundException) { return false; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return true; }
    }

    /// <summary>SHA-256 of the file, or null if the file is locked or still being written.</summary>
    public static string? TryHash(DiskItem item, CancellationToken stop = default)
    {
        if (item.IsFolder || item.CloudOnly) return null; // never trigger a cloud download
        try
        {
            // Read once from start to end: Windows need not keep the file in memory afterwards.
            using var stream = new FileStream(item.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.SequentialScan);
            // Read in pieces, so that closing the app does not have to wait for a very large file.
            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var buffer = ArrayPool<byte>.Shared.Rent(1 << 17);
            try
            {
                for (int count; (count = stream.Read(buffer, 0, buffer.Length)) > 0;)
                {
                    stop.ThrowIfCancellationRequested();
                    sha.AppendData(buffer, 0, count);
                }
            }
            finally { ArrayPool<byte>.Shared.Return(buffer); }
            var hash = Convert.ToHexString(sha.GetHashAndReset());
            var after = new FileInfo(item.Path);
            return after.Exists && after.Length == item.Size && after.LastWriteTimeUtc == item.ModifiedUtc ? hash : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    [DllImport("kernel32.dll")] private static extern IntPtr GetCurrentThread();
    [DllImport("kernel32.dll")] private static extern bool SetThreadPriority(IntPtr thread, int priority);

    /// <summary>
    /// Lets this thread read the disk and use the processor only when nothing else wants them, as Windows' own
    /// search indexing does. Used for reading whole files in the background.
    /// </summary>
    public static void ReadQuietly(bool quiet)
    {
        const int backgroundBegin = 0x00010000, backgroundEnd = 0x00020000;
        if (OperatingSystem.IsWindows()) SetThreadPriority(GetCurrentThread(), quiet ? backgroundBegin : backgroundEnd);
    }

    public static FileIdentity Identity(string path) => OperatingSystem.IsWindows() ? WindowsIdentity(path) : LinuxIdentity(path);

    // ---- Windows (NTFS file ID) ----

    [StructLayout(LayoutKind.Sequential)]
    private struct FileIdInfo { public ulong VolumeSerialNumber; public ulong IdLow; public ulong IdHigh; }

    [StructLayout(LayoutKind.Sequential)]
    private struct ByHandleInfo
    {
        public uint Attributes; public uint C1, C2, A1, A2, W1, W2;
        public uint VolumeSerialNumber, SizeHigh, SizeLow, Links, IndexHigh, IndexLow;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetFileInformationByHandleEx(SafeFileHandle file, int infoClass, out FileIdInfo info, uint size);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle file, out ByHandleInfo info);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetFileInformationByHandleEx(SafeFileHandle file, int infoClass, byte[] buffer, uint size);

    private static string LongPath(string path) =>
        path.Length < 248 || path.StartsWith(@"\\?\", StringComparison.Ordinal) ? path
            : path.StartsWith(@"\\", StringComparison.Ordinal) ? @"\\?\UNC\" + path[2..] : @"\\?\" + path;

    /// <summary>
    /// Reads every item in a folder, with its file ID, through one open folder handle (FileIdExtdDirectoryInfo),
    /// instead of opening each item. Returns false, having added nothing, where the drive does not support this.
    /// </summary>
    private static bool TryReadFolder(string folder, List<DiskItem> items, List<(string, string)> unreadable)
    {
        const uint listDirectory = 1, shareAll = 7, openExisting = 3, backupSemantics = 0x02000000;
        const int restartClass = 20, nextClass = 19, noMoreFiles = 18, accessDenied = 5;
        const uint symlink = 0xA000000C, mountPoint = 0xA0000003;
        using var handle = CreateFileW(LongPath(folder), listDirectory, shareAll, IntPtr.Zero, openExisting, backupSemantics, IntPtr.Zero);
        if (handle.IsInvalid)
        {
            var error = Marshal.GetLastWin32Error();
            if (error != accessDenied) return false;
            unreadable.Add((folder, new Win32Exception(error).Message));
            return true;
        }
        if (!GetFileInformationByHandleEx(handle, 18 /* FileIdInfo */, out var volume, (uint)Marshal.SizeOf<FileIdInfo>())) return false;
        var serial = volume.VolumeSerialNumber.ToString("X16");
        var found = new List<DiskItem>();
        var buffer = ArrayPool<byte>.Shared.Rent(64 * 1024);
        try
        {
            for (var infoClass = restartClass; ; infoClass = nextClass)
            {
                if (!GetFileInformationByHandleEx(handle, infoClass, buffer, (uint)buffer.Length))
                {
                    if (Marshal.GetLastWin32Error() == noMoreFiles) break;
                    return false;
                }
                for (var at = 0; ; )
                {
                    var span = buffer.AsSpan(at);
                    var next = BitConverter.ToInt32(span);
                    var nameBytes = BitConverter.ToInt32(span[60..]);
                    var name = Encoding.Unicode.GetString(span.Slice(88, nameBytes));
                    var attributes = (FileAttributes)BitConverter.ToUInt32(span[56..]);
                    var tag = BitConverter.ToUInt32(span[68..]);
                    var isLink = (attributes & FileAttributes.ReparsePoint) != 0 && (tag == symlink || tag == mountPoint);
                    if (name != "." && name != ".." && !isLink && !PathUtil.IsIgnored(name))
                    {
                        var isFolder = (attributes & FileAttributes.Directory) != 0;
                        var id = new FileIdentity(serial, BitConverter.ToUInt64(span[80..]).ToString("X16") + BitConverter.ToUInt64(span[72..]).ToString("X16"));
                        found.Add(new DiskItem(Path.Combine(folder, name), isFolder, id, isFolder ? 0 : BitConverter.ToInt64(span[40..]),
                            DateTime.FromFileTimeUtc(BitConverter.ToInt64(span[8..])), DateTime.FromFileTimeUtc(BitConverter.ToInt64(span[24..])),
                            IsCloudOnly(attributes)));
                    }
                    if (next == 0) break;
                    at += next;
                }
            }
        }
        finally { ArrayPool<byte>.Shared.Return(buffer); }
        items.AddRange(found);
        return true;
    }

    private static FileIdentity WindowsIdentity(string path)
    {
        const uint readAttributes = 0x80, shareAll = 7, openExisting = 3, backupSemantics = 0x02000000;
        using var handle = CreateFileW(LongPath(path), readAttributes, shareAll, IntPtr.Zero, openExisting, backupSemantics, IntPtr.Zero);
        if (handle.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error());
        if (GetFileInformationByHandleEx(handle, 18 /* FileIdInfo */, out var id, (uint)Marshal.SizeOf<FileIdInfo>()))
            return new FileIdentity(id.VolumeSerialNumber.ToString("X16"), id.IdHigh.ToString("X16") + id.IdLow.ToString("X16"));
        if (!GetFileInformationByHandle(handle, out var old)) throw new Win32Exception(Marshal.GetLastWin32Error());
        var index = ((ulong)old.IndexHigh << 32) | old.IndexLow;
        return new FileIdentity(old.VolumeSerialNumber.ToString("X16"), index.ToString("X32"));
    }

    // ---- Linux (used only to run the tests on a build machine) ----

    [DllImport("libc", SetLastError = true)]
    private static extern int statx(int dirfd, [MarshalAs(UnmanagedType.LPUTF8Str)] string path, int flags, uint mask, byte[] buffer);

    private static FileIdentity LinuxIdentity(string path)
    {
        var b = new byte[256];
        if (statx(-100, path, 0x100, 0x7ff, b) != 0) throw new IOException($"Cannot read {path}");
        return new FileIdentity($"{BitConverter.ToUInt32(b, 136)}:{BitConverter.ToUInt32(b, 140)}", BitConverter.ToUInt64(b, 32).ToString("X32"));
    }
}
