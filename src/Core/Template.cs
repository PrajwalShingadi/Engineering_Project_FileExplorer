namespace ProjectFileTracker.Core;

/// <summary>
/// A template is an ordinary folder on disk. Its folders and starter files are copied into a new project.
/// The template itself is only read, and nothing already in the project folder is overwritten.
/// </summary>
public sealed record TemplatePlan(string Root, List<string> Folders, List<string> Files)
{
    /// <summary>Lists what would be copied, as paths relative to the template. Office lock files and Windows helper files are left out.</summary>
    public static TemplatePlan Read(string templatePath)
    {
        if (!Directory.Exists(templatePath)) throw new ArgumentException("The template folder was not found.");
        var root = PathUtil.Normalize(templatePath);
        var folders = new List<string>();
        var files = new List<string>();
        var pending = new Stack<string>();
        pending.Push(root);
        try
        {
            while (pending.Count > 0)
            {
                var options = new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = false };
                foreach (var entry in new DirectoryInfo(pending.Pop()).EnumerateFileSystemInfos("*", options))
                {
                    if (PathUtil.IsIgnored(entry.Name) || entry.LinkTarget is not null) continue;
                    var relative = Path.GetRelativePath(root, entry.FullName);
                    if (entry is DirectoryInfo) { folders.Add(relative); pending.Push(entry.FullName); }
                    else files.Add(relative);
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new ArgumentException("The template folder could not be read: " + e.Message);
        }
        if (folders.Count == 0 && files.Count == 0) throw new ArgumentException("The template folder is empty.");
        folders.Sort(PathUtil.Comparer); // parents come before their children
        files.Sort(PathUtil.Comparer);
        return new TemplatePlan(root, folders, files);
    }

    /// <summary>The same template without the switched-off folders, their subfolders and the files in them.</summary>
    public TemplatePlan Without(IEnumerable<string> skip)
    {
        var selection = new FolderSelection(this, skip);
        return new TemplatePlan(Root,
            Folders.Where(selection.IsOn).ToList(),
            Files.Where(f => PathUtil.Parent(f).Length == 0 || selection.IsOn(PathUtil.Parent(f))).ToList());
    }

    /// <summary>The folder for mails: the highest one called "... Correspondence", "Emails", "Email", "Mails" or "Mail".</summary>
    public string? MailFolder() => Folders
        .Where(f => IsMailName(Path.GetFileName(f)))
        .OrderBy(f => f.Count(c => c == Path.DirectorySeparatorChar)).ThenBy(f => f, PathUtil.Comparer)
        .FirstOrDefault();

    /// <summary>Whether a folder name says it holds mails.</summary>
    public static bool IsMailName(string name) =>
        name.EndsWith("Correspondence", StringComparison.OrdinalIgnoreCase)
        || new[] { "Emails", "Email", "E-mails", "E-mail", "Mails", "Mail" }.Contains(name, StringComparer.OrdinalIgnoreCase);
}

/// <summary>
/// Which template folders are switched on. Switching a folder off also switches off everything inside it;
/// switching one on also switches on the folders above it. The mail folder is always created.
/// </summary>
public sealed class FolderSelection
{
    private readonly IReadOnlyList<string> _folders;
    private readonly HashSet<string> _off = new(PathUtil.Comparer);
    private readonly string? _mail;

    public FolderSelection(TemplatePlan plan, IEnumerable<string> skip)
    {
        _folders = plan.Folders;
        _mail = plan.MailFolder();
        foreach (var folder in skip.ToList()) Set(folder, false);
    }

    public bool IsLocked(string folder) => _mail is not null && (PathUtil.Same(folder, _mail) || PathUtil.IsUnder(_mail, folder));

    public bool IsOn(string folder) => !_off.Contains(folder);

    public int CountOn => _folders.Count(IsOn);

    public void Set(string folder, bool on)
    {
        foreach (var f in _folders)
        {
            if (on)
            {
                // the folder, everything inside it, and everything above it
                if (PathUtil.Same(f, folder) || PathUtil.IsUnder(f, folder) || PathUtil.IsUnder(folder, f)) _off.Remove(f);
            }
            else if ((PathUtil.Same(f, folder) || PathUtil.IsUnder(f, folder)) && !IsLocked(f)) _off.Add(f);
        }
    }

    /// <summary>The switched-off folders, listing only the highest one of each switched-off branch.</summary>
    public List<string> Skipped() => _folders.Where(f => _off.Contains(f) && !_off.Contains(PathUtil.Parent(f))).ToList();
}
