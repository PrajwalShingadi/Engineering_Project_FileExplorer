using System.Text.RegularExpressions;

namespace ProjectFileTracker.Core.Services;

/// <summary>Copies the app's own database. It never touches project files.</summary>
public static class BackupService
{
    private const int Recent = 5, Days = 14;
    private static readonly Regex Ours = new(@"^tracker-(\d{8})-\d{6}(-\d{3})?\.db$", RegexOptions.CultureInvariant);

    public static string Backup(Tracker tracker)
    {
        var folder = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(tracker.DatabaseFile))!, "backups");
        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, $"tracker-{DateTime.Now:yyyyMMdd-HHmmss-fff}.db");
        tracker.Db.Execute("VACUUM INTO ?", file);
        Prune(folder);
        return file;
    }

    /// <summary>
    /// Keeps the newest few copies, and the last copy of each of the last days the app was used, so that opening the
    /// app many times in one day does not push the earlier days out. Only files this class made are removed.
    /// </summary>
    private static void Prune(string folder)
    {
        var copies = Directory.GetFiles(folder, "tracker-*.db")
            .Select(f => (File: f, Name: Ours.Match(Path.GetFileName(f))))
            .Where(x => x.Name.Success)
            .OrderByDescending(x => x.Name.Value, StringComparer.Ordinal)
            .ToList();
        var keep = copies.Take(Recent)
            .Concat(copies.GroupBy(x => x.Name.Groups[1].Value).Take(Days).Select(day => day.First()))
            .Select(x => x.File)
            .ToHashSet();
        foreach (var old in copies.Where(x => !keep.Contains(x.File))) File.Delete(old.File);
    }
}
