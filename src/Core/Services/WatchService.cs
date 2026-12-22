using System.Collections.Concurrent;

namespace ProjectFileTracker.Core.Services;

/// <summary>
/// Watches project folders while the app runs. Changes are collected for a short quiet period,
/// then the project is scanned in the background.
/// </summary>
public sealed class WatchService : IDisposable
{
    private readonly Tracker _tracker;
    private readonly TimeSpan _quiet;
    private readonly TimeSpan _retry;
    private readonly ConcurrentDictionary<long, Watch> _watches = new();
    private volatile bool _disposed;

    /// <summary>Raised on a background thread after a scan.</summary>
    public event Action<long, ScanResult>? Scanned;
    public event Action<long, Exception>? Failed;

    public WatchService(Tracker tracker, TimeSpan? quiet = null, TimeSpan? retry = null)
    {
        _tracker = tracker;
        _quiet = quiet ?? TimeSpan.FromSeconds(2);
        _retry = retry ?? TimeSpan.FromSeconds(30);
    }

    /// <summary>Starts (or restarts) watching a project and scans it soon.</summary>
    public void Start(Project project, TimeSpan? firstScan = null)
    {
        Stop(project.Id);
        var watch = new Watch { Root = project.RootPath };
        watch.Timer = new Timer(_ => Run(project.Id, watch), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        _watches[project.Id] = watch;
        Attach(project.Id, watch);
        Request(project.Id, firstScan ?? TimeSpan.Zero);
    }

    public void Request(long projectId, TimeSpan? after = null)
    {
        if (!_disposed && _watches.TryGetValue(projectId, out var w))
            try { w.Timer!.Change(after ?? _quiet, Timeout.InfiniteTimeSpan); }
            catch (ObjectDisposedException) { }
    }

    public void Stop(long projectId)
    {
        if (_watches.TryRemove(projectId, out var w)) w.Close();
    }

    private void Attach(long projectId, Watch watch)
    {
        if (watch.Watcher is not null || !Directory.Exists(watch.Root)) return;
        try
        {
            var w = new FileSystemWatcher(watch.Root)
            {
                IncludeSubdirectories = true,
                InternalBufferSize = 64 * 1024,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size
            };
            FileSystemEventHandler changed = (_, _) => Request(projectId);
            w.Created += changed;
            w.Changed += changed;
            w.Deleted += changed;
            w.Renamed += (_, _) => Request(projectId);
            w.Error += (_, _) => { watch.Watcher?.Dispose(); watch.Watcher = null; Request(projectId); };
            w.EnableRaisingEvents = true;
            watch.Watcher = w;
        }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException) { }
    }

    private void Run(long projectId, Watch watch)
    {
        if (_disposed) return;
        // New mails are shown at once, even while a long check of the whole project is still running.
        Mails(projectId);
        // A check of this project is still running: come back shortly instead of queuing up behind it.
        if (Interlocked.Exchange(ref watch.Busy, 1) == 1) { Request(projectId); return; }
        try
        {
            var result = _tracker.Scans.Scan(projectId, false);
            if (result.RootMissing) { watch.Watcher?.Dispose(); watch.Watcher = null; }
            else Attach(projectId, watch);
            Scanned?.Invoke(projectId, result);
            if (result.Retry || result.RootMissing) Request(projectId, _retry);
        }
        catch (Exception e)
        {
            if (_disposed) return;
            ErrorLog.Write("Check of files", e);
            Failed?.Invoke(projectId, e);
            Request(projectId, _retry);
        }
        finally { Interlocked.Exchange(ref watch.Busy, 0); }
    }

    private void Mails(long projectId)
    {
        try
        {
            var before = string.Join("\n", _tracker.Actions.MailProblems(projectId));
            var added = _tracker.Actions.FindNewMails(projectId);
            if (added || before != string.Join("\n", _tracker.Actions.MailProblems(projectId)))
                Scanned?.Invoke(projectId, new ScanResult(false, true, false));
        }
        // This runs on a timer's own thread, where anything not caught closes the app.
        catch (Exception e)
        {
            if (_disposed) return;
            ErrorLog.Write("Check for new mails", e);
            Failed?.Invoke(projectId, e);
        }
    }

    public void Dispose()
    {
        _disposed = true;
        foreach (var id in _watches.Keys.ToList()) Stop(id);
        // Stop a running scan and wait for it to end before the database is closed.
        _tracker.Scans.CancelAndWait();
    }

    private sealed class Watch
    {
        public string Root = "";
        public int Busy;
        public Timer? Timer;
        public FileSystemWatcher? Watcher;
        public void Close() { Watcher?.Dispose(); Timer?.Dispose(); }
    }
}
