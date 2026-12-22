using System.Diagnostics;
using System.Threading;

namespace ProjectFileTracker.Desktop;

public static class Program
{
    private const string SingleInstance = "ProjectFileTracker.SingleInstance";

    [STAThread]
    public static void Main(string[] args)
    {
        // Until the main window is open, closing a setup window must not end the app.
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources = (ResourceDictionary)Application.LoadComponent(
            new Uri("/ProjectFileTracker;component/Theme.xaml", UriKind.Relative));
        Themes.Start(ThemeChoice.Windows);
        // What goes wrong is written to a small file beside the database.
        ErrorLog.Start(Path.GetDirectoryName(Tracker.DefaultDatabaseFile));
        AppDomain.CurrentDomain.UnhandledException += (_, e) => { if (e.ExceptionObject is Exception x) ErrorLog.Write("The app stopped", x); };
        System.Threading.Tasks.TaskScheduler.UnobservedTaskException += (_, e) => ErrorLog.Write("Background work", e.Exception);
        app.DispatcherUnhandledException += (_, e) => { Ui.Error(e.Exception); e.Handled = true; };

        var installer = new Installer();
        try
        {
            if (args.Contains("--uninstall", StringComparer.OrdinalIgnoreCase)) { Uninstall(installer); return; }
            // A copy that is not the installed one (a new build, say) offers to install itself first.
            if (!installer.IsThisInstalled() && !args.Contains("--no-setup", StringComparer.OrdinalIgnoreCase) && !Offer(installer)) return;
        }
        catch (Exception e)
        {
            Ui.Error(e);
            return;
        }

        using var single = new Mutex(true, SingleInstance, out var first);
        if (!first)
        {
            MessageBox.Show("Project File Tracker is already open.", Ui.AppName);
            return;
        }
        app.ShutdownMode = ShutdownMode.OnMainWindowClose;
        try
        {
            using var tracker = new Tracker(Tracker.DefaultDatabaseFile);
            Themes.Choose(tracker.Theme);
            string? backupProblem = null;
            try { BackupService.Backup(tracker); }
            catch (Exception e)
            {
                ErrorLog.Write("Backup", e);
                backupProblem = "Backup failed: " + e.Message;
            }
            using var watch = new WatchService(tracker);
            app.Run(new MainWindow(tracker, watch, backupProblem));
        }
        catch (Exception e)
        {
            Ui.Error(e);
        }
    }

    /// <summary>
    /// Offers to install this copy. Returns true to go on and open the app from here, false when the installed
    /// copy was started instead or the user cancelled.
    /// </summary>
    private static bool Offer(Installer installer)
    {
        var dialog = SetupDialog(installer, out var projects, out var desktop);
        dialog.ShowInTaskbar = true;
        dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        var installed = dialog.Run(() =>
        {
            if (Mutex.TryOpenExisting(SingleInstance, out var open))
            {
                open.Dispose();
                throw new ArgumentException("Project File Tracker is open. Close it, then install again.");
            }
            installer.Install(Path.GetDirectoryName(Environment.ProcessPath!)!, projects.Text, desktop.IsChecked == true);
        }, "Install", "Run without installing");
        if (dialog.OtherChosen) return true;
        if (!installed) return false;
        Process.Start(new ProcessStartInfo(installer.Exe) { UseShellExecute = true, WorkingDirectory = installer.Folder });
        return false;
    }

    /// <summary>The install window. Public so that the screen checks can show it.</summary>
    public static FormDialog SetupDialog(Installer installer, out TextBox projects, out CheckBox desktop)
    {
        var before = installer.InstalledVersion;
        var dialog = new FormDialog(before is null ? $"Install {Ui.AppName}" : $"Update {Ui.AppName}", 560);
        dialog.AddHint(before is null
            ? $"Install {Ui.AppName} {Ui.Version} on this PC, like other software. It is installed for you only, so no administrator rights are needed."
            : before == Ui.Version
                ? $"{Ui.AppName} {before} is already installed. Install it again to repair it."
                : $"{Ui.AppName} {before} is installed. Install {Ui.Version} in its place. Your projects, notes and history are kept.");
        dialog.AddHint("Program folder:\n" + installer.Folder);
        projects = dialog.AddFolderPath("Projects folder", installer.ProjectsFolder());
        dialog.AddHint("New projects are created in this folder. A project you open from an existing folder stays where it is. " +
                       "You can change it later under New, then \"Projects folder\".");
        dialog.AddHint("A Start menu entry is added. Uninstall from Windows Settings, Apps. Uninstalling keeps your project folders " +
                       "and the app's notes and history.");
        desktop = dialog.AddCheck("Add a shortcut to the desktop", true);
        return dialog;
    }

    private static void Uninstall(Installer installer)
    {
        if (Mutex.TryOpenExisting(SingleInstance, out var open))
        {
            open.Dispose();
            Ui.Info("Project File Tracker is open. Close it, then uninstall again.");
            return;
        }
        if (!Ui.Ask($"Uninstall {Ui.AppName}?\n\nYour project folders and files are not touched. The app's notes, history and settings " +
                    $"are kept in\n{installer.DataFolder}\nso they come back if you install the app again.")) return;
        installer.Uninstall();
        if (installer.IsThisInstalled()) installer.RemoveFilesAfterExit();
        else installer.RemoveFiles();
        Ui.Info($"{Ui.AppName} was uninstalled.");
    }
}
