using System.Threading;

namespace ProjectFileTracker.Desktop;

public static class Program
{
    [STAThread]
    public static void Main()
    {
        using var single = new Mutex(true, "ProjectFileTracker.SingleInstance", out var first);
        if (!first)
        {
            MessageBox.Show("Project File Tracker is already open.", "Project File Tracker");
            return;
        }
        var app = new Application();
        app.Resources = (ResourceDictionary)Application.LoadComponent(
            new Uri("/ProjectFileTracker;component/Theme.xaml", UriKind.Relative));
        app.DispatcherUnhandledException += (_, e) => { Ui.Error(e.Exception); e.Handled = true; };
        try
        {
            using var tracker = new Tracker(Tracker.DefaultDatabaseFile);
            string? backupProblem = null;
            try { BackupService.Backup(tracker); }
            catch (Exception e) { backupProblem = "Backup failed: " + e.Message; }
            using var watch = new WatchService(tracker);
            app.Run(new MainWindow(tracker, watch, backupProblem));
        }
        catch (Exception e)
        {
            Ui.Error(e);
        }
    }
}
