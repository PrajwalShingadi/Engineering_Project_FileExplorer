namespace ProjectFileTracker.Core;

/// <summary>
/// Copies a folder of many files several at a time. Windows' own copy (with its progress window) handles one file
/// after another, which is slow for thousands of small drawings and documents. Used only for copies of moderate size
/// between drives built into the computer; anything else goes to Windows' copy. Nothing is ever written over: the
/// target must not exist, and every file is copied with "fail if it exists". The originals are only read.
/// </summary>
public static class FastCopy
{
    /// <summary>Larger copies go to Windows' copy, which shows its progress window and can be cancelled.</summary>
    public const long MaxBytes = 1L << 30;
    /// <summary>Fewer files than this copy quickly enough one after another.</summary>
    public const int MinFiles = 20;

    private const FileAttributes RecallOnOpen = (FileAttributes)0x40000;
    private const FileAttributes RecallOnDataAccess = (FileAttributes)0x400000;

    public sealed record Plan(string Source, List<string> Folders, List<(string Path, long Size)> Files)
    {
        public long Bytes => Files.Sum(f => f.Size);
    }

    /// <summary>
    /// Returns what a folder holds if it suits a fast copy: not too large, many files, and nothing that Windows
    /// should handle itself (links, files kept only online, folders that cannot be read).
    /// </summary>
    public static Plan? Suits(string source)
    {
        if (!Directory.Exists(source)) return null;
        var folders = new List<string>();
        var files = new List<(string, long)>();
        long bytes = 0;
        var pending = new Stack<string>();
        pending.Push(source);
        try
        {
            while (pending.Count > 0)
            {
                var folder = pending.Pop();
                foreach (var entry in new DirectoryInfo(folder).EnumerateFileSystemInfos("*",
                             new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = false }))
                {
                    var a = entry.Attributes;
                    if ((a & (FileAttributes.ReparsePoint | FileAttributes.Offline | RecallOnOpen | RecallOnDataAccess)) != 0) return null;
                    if (entry is DirectoryInfo)
                    {
                        folders.Add(entry.FullName);
                        pending.Push(entry.FullName);
                        continue;
                    }
                    var size = ((FileInfo)entry).Length;
                    files.Add((entry.FullName, size));
                    bytes += size;
                    if (bytes > MaxBytes) return null;
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
        return files.Count < MinFiles ? null : new Plan(source, folders, files);
    }

    /// <param name="Retry">Files that could not be copied (in use, for example), with where each should go, so that
    /// Windows' copy can try them again and ask the user.</param>
    /// <param name="Problems">Files that were only partly copied; they are left as they are.</param>
    public sealed record Result(List<(string Source, string Target)> Retry, List<string> Problems);

    /// <summary>Copies the plan to a target that must not exist yet.</summary>
    public static Result Copy(Plan plan, string target, Action<int, int>? progress = null, CancellationToken stop = default)
    {
        if (Directory.Exists(target) || File.Exists(target)) throw new IOException("Something with that name is already there:\n" + target);
        string Into(string path) => Path.Combine(target, Path.GetRelativePath(plan.Source, path));
        Directory.CreateDirectory(target);
        foreach (var folder in plan.Folders) Directory.CreateDirectory(Into(folder));
        var retry = new System.Collections.Concurrent.ConcurrentBag<(string, string)>();
        var problems = new System.Collections.Concurrent.ConcurrentBag<string>();
        var done = 0;
        var options = new ParallelOptions { MaxDegreeOfParallelism = 8, CancellationToken = stop };
        Parallel.ForEach(plan.Files, options, file =>
        {
            var to = Into(file.Path);
            try { File.Copy(file.Path, to, false); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Nothing there is ever written over: a part copy is reported, not replaced.
                if (File.Exists(to)) problems.Add($"{Path.GetFileName(file.Path)}: only partly copied. {e.Message}");
                else retry.Add((file.Path, to));
            }
            progress?.Invoke(Interlocked.Increment(ref done), plan.Files.Count);
        });
        return new Result(retry.OrderBy(f => f.Item1, StringComparer.Ordinal).ToList(), problems.Order(StringComparer.Ordinal).ToList());
    }
}
