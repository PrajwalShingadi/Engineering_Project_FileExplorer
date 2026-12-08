namespace ProjectFileTracker.Core.Services;

/// <summary>Copies the app's own database. It never touches project files.</summary>
public static class BackupService
{
    private const int Keep = 14;

    public static string Backup(Tracker tracker)
    {
        var folder = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(tracker.DatabaseFile))!, "backups");
        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, $"tracker-{DateTime.Now:yyyyMMdd-HHmmss-fff}.db");
        tracker.Db.Execute("VACUUM INTO ?", file);
        // Remove only older copies that this method made.
        foreach (var old in Directory.GetFiles(folder, "tracker-*.db").OrderByDescending(f => f, StringComparer.Ordinal).Skip(Keep))
            File.Delete(old);
        return file;
    }
}
