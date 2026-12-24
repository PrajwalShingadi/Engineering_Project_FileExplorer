using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace ProjectFileTracker.Desktop;

/// <summary>
/// Installs the app like other Windows software, for the current user only, so no administrator rights are needed:
/// the program goes into the user's Programs folder, with a Start menu entry, an optional Desktop shortcut and an entry
/// in Settings, Apps, where it can be uninstalled. Uninstalling removes only the program. Project folders and the
/// app's own data (notes, history, settings) are kept.
/// </summary>
public sealed class Installer
{
    public const string ExeName = "ProjectFileTracker.exe";

    /// <summary>Where the program is installed.</summary>
    public string Folder { get; init; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", Ui.AppName);
    public string StartMenu { get; init; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.Programs), Ui.AppName + ".lnk");
    public string Desktop { get; init; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), Ui.AppName + ".lnk");
    /// <summary>The name of the entry in Settings, Apps.</summary>
    public string KeyName { get; init; } = "ProjectFileTracker";
    /// <summary>The app's database. Its folder also holds the settings, among them the projects folder.</summary>
    public string DatabaseFile { get; init; } = Tracker.DefaultDatabaseFile;

    private string KeyPath => @"Software\Microsoft\Windows\CurrentVersion\Uninstall\" + KeyName;
    public string Exe => Path.Combine(Folder, ExeName);
    public string DataFolder => Path.GetDirectoryName(Path.GetFullPath(DatabaseFile))!;

    /// <summary>The installed version, or null when the app is not installed.</summary>
    public string? InstalledVersion
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(KeyPath);
            return key?.GetValue("DisplayVersion") as string;
        }
    }

    /// <summary>Whether this program is the installed one.</summary>
    public bool IsThisInstalled() =>
        Environment.ProcessPath is { } running && PathUtil.Same(Path.GetDirectoryName(running)!, Folder);

    /// <summary>The projects folder chosen at the last install, or Documents\Projects.</summary>
    public string ProjectsFolder()
    {
        var file = Tracker.ProjectsFolderFile(DatabaseFile);
        var saved = File.Exists(file) ? File.ReadAllText(file).Trim() : "";
        return saved.Length > 0 ? saved
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Projects");
    }

    /// <summary>The program and the files it needs: every file next to it whose name starts with ProjectFileTracker.</summary>
    public static List<string> AppFiles(string folder) =>
        !Directory.Exists(folder) ? new()
        : Directory.GetFiles(folder).Where(f => Path.GetFileName(f).StartsWith("ProjectFileTracker", StringComparison.OrdinalIgnoreCase)).ToList();

    /// <summary>Installs, or updates, the program found in <paramref name="source"/>.</summary>
    public void Install(string source, string projectsFolder, bool desktopShortcut)
    {
        projectsFolder = projectsFolder.Trim();
        if (projectsFolder.Length == 0) throw new ArgumentException("Choose the folder where new projects should be created.");
        if (!Path.IsPathFullyQualified(projectsFolder)) throw new ArgumentException("Enter a full path for the projects folder, such as D:\\Projects.");
        var files = AppFiles(source);
        if (!files.Any(f => Path.GetFileName(f).Equals(ExeName, StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("The program to install was not found next to this one.");

        if (!PathUtil.Same(source, Folder))
        {
            Directory.CreateDirectory(Folder);
            foreach (var file in files)
            {
                // Only the program's own files are replaced, never anything of the user's.
                try { File.Copy(file, Path.Combine(Folder, Path.GetFileName(file)), true); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    throw new IOException("The installed Project File Tracker is open. Close it, then try again.", e);
                }
            }
        }

        Directory.CreateDirectory(projectsFolder);
        Directory.CreateDirectory(DataFolder);
        File.WriteAllText(Tracker.ProjectsFolderFile(DatabaseFile), projectsFolder);

        Shortcut(StartMenu);
        if (desktopShortcut) Shortcut(Desktop);

        using var key = Registry.CurrentUser.CreateSubKey(KeyPath);
        key.SetValue("DisplayName", Ui.AppName);
        key.SetValue("DisplayVersion", Ui.Version);
        key.SetValue("DisplayIcon", Exe + ",0");
        key.SetValue("InstallLocation", Folder);
        key.SetValue("UninstallString", $"\"{Exe}\" --uninstall");
        key.SetValue("InstallDate", DateTime.Today.ToString("yyyyMMdd"));
        key.SetValue("EstimatedSize", (int)(AppFiles(Folder).Sum(f => new FileInfo(f).Length) / 1024), RegistryValueKind.DWord);
        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        SHChangeNotify(IconsChanged, 0, IntPtr.Zero, IntPtr.Zero); // or Windows may keep showing the icon of the version before
    }

    private const int IconsChanged = 0x08000000; // SHCNE_ASSOCCHANGED

    [DllImport("shell32.dll")]
    private static extern void SHChangeNotify(int change, uint flags, IntPtr first, IntPtr second);

    /// <summary>
    /// Removes the shortcuts and the entry in Settings, Apps. The program files go with
    /// <see cref="RemoveFiles"/> or <see cref="RemoveFilesAfterExit"/>. Project folders and the app's data are kept.
    /// </summary>
    public void Uninstall()
    {
        foreach (var link in new[] { StartMenu, Desktop })
            if (File.Exists(link)) File.Delete(link); // the app's own shortcuts
        Registry.CurrentUser.DeleteSubKeyTree(KeyPath, false);
    }

    /// <summary>Removes the program files, and the install folder if nothing else is in it.</summary>
    public void RemoveFiles()
    {
        foreach (var file in AppFiles(Folder)) File.Delete(file);
        if (Directory.Exists(Folder) && !Directory.EnumerateFileSystemEntries(Folder).Any()) Directory.Delete(Folder);
    }

    /// <summary>A running program cannot remove itself, so Windows does it a moment after the app has closed.</summary>
    public void RemoveFilesAfterExit()
    {
        var steps = AppFiles(Folder).Select(f => $"del /f /q \"{f}\"").Append($"rmdir \"{Folder}\""); // rmdir only removes an empty folder
        // Full paths, so that nothing of the same name in the temporary folder runs instead.
        var system = Environment.SystemDirectory;
        Process.Start(new ProcessStartInfo(Path.Combine(system, "cmd.exe"), $"/d /c {Path.Combine(system, "ping.exe")} -n 3 127.0.0.1 >nul & " + string.Join(" & ", steps))
        {
            CreateNoWindow = true, UseShellExecute = false, WorkingDirectory = Path.GetTempPath()
        });
    }

    private void Shortcut(string link)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(link)!);
        var shell = (IShellLinkW)new ShellLink();
        try
        {
            shell.SetPath(Exe);
            shell.SetWorkingDirectory(Folder);
            shell.SetDescription("Notes, mails and progress for engineering project folders");
            shell.SetIconLocation(Exe, 0);
            ((IPersistFile)shell).Save(link, true);
        }
        finally { Marshal.ReleaseComObject(shell); }
    }

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    private class ShellLink { }

    // The order of these must match Windows exactly.
    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellLinkW
    {
        void GetPath(IntPtr file, int size, IntPtr data, uint flags);
        void GetIDList(out IntPtr list);
        void SetIDList(IntPtr list);
        void GetDescription(IntPtr name, int size);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string name);
        void GetWorkingDirectory(IntPtr dir, int size);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string dir);
        void GetArguments(IntPtr args, int size);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string args);
        void GetHotkey(out short key);
        void SetHotkey(short key);
        void GetShowCmd(out int show);
        void SetShowCmd(int show);
        void GetIconLocation(IntPtr path, int size, out int icon);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string path, int icon);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path, uint reserved);
        void Resolve(IntPtr window, uint flags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
    }

    [ComImport, Guid("0000010b-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPersistFile
    {
        void GetClassID(out Guid id);
        [PreserveSig] int IsDirty();
        void Load([MarshalAs(UnmanagedType.LPWStr)] string file, uint mode);
        void Save([MarshalAs(UnmanagedType.LPWStr)] string file, [MarshalAs(UnmanagedType.Bool)] bool remember);
        void SaveCompleted([MarshalAs(UnmanagedType.LPWStr)] string file);
        void GetCurFile([MarshalAs(UnmanagedType.LPWStr)] out string file);
    }
}
