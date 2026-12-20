using System.Text.Json;
using ProjectFileTracker.Core.Services;

namespace ProjectFileTracker.Core;

// TODO Q7: "Share" is deferred until it is defined.
/// <summary>Builds the services around one database.</summary>
public sealed class Tracker : IDisposable
{
    public string DatabaseFile { get; }
    public SqliteConnection Db { get; }
    public TimelineService Timeline { get; }
    public ProjectService Projects { get; }
    public NoteService Notes { get; }
    public FileService Files { get; }
    public EmailService Emails { get; }
    public ScanService Scans { get; }
    public MatchService Matches { get; }
    public FileActionService Actions { get; }
    public TaskService Tasks { get; }
    public MilestoneService Milestones { get; }
    public DatedEventService Dates { get; }
    public BrowseService Browse { get; }
    public SearchService Search { get; }
    public SummaryService Summaries { get; }
    public TimeService Time { get; }
    public ChartService Charts { get; }

    public Tracker(string databaseFile)
    {
        DatabaseFile = databaseFile;
        Db = Database.Open(databaseFile);
        Timeline = new TimelineService(Db);
        Files = new FileService(Db);
        Projects = new ProjectService(Db, Timeline, Files);
        Notes = new NoteService(Db, Timeline);
        Emails = new EmailService(Db, Timeline, Projects, Files);
        Scans = new ScanService(Db, Timeline, Projects, Files, Emails);
        Matches = new MatchService(Db, Timeline, Files, Scans);
        Actions = new FileActionService(Db, Timeline, Projects, Files, Emails, Scans);
        Tasks = new TaskService(Db, Timeline);
        Milestones = new MilestoneService(Db, Timeline, Tasks);
        Dates = new DatedEventService(Db, Timeline);
        Browse = new BrowseService(Files, Notes, Matches);
        Search = new SearchService(Db, Projects, Files, Emails, Tasks, Milestones, Dates);
        Time = new TimeService(Db, Timeline, Tasks);
        Tasks.Time = Time;
        Summaries = new SummaryService(Projects, Tasks, Milestones, Emails, Files);
        Charts = new ChartService(Projects, Tasks, Milestones, Time, Emails, Files, Timeline);
    }

    public static string DefaultDatabaseFile =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ProjectFileTracker", "tracker.db");

    private string TemplateSetting => Path.Combine(Path.GetDirectoryName(Path.GetFullPath(DatabaseFile))!, "template-path.txt");

    /// <summary>The template folder used last time, offered again for the next project.</summary>
    public string LastTemplate
    {
        get => File.Exists(TemplateSetting) ? File.ReadAllText(TemplateSetting).Trim() : "";
        set => File.WriteAllText(TemplateSetting, value.Trim());
    }

    /// <summary>The file that holds the projects folder. The installer writes it before the database is opened.</summary>
    public static string ProjectsFolderFile(string databaseFile) =>
        Path.Combine(Path.GetDirectoryName(Path.GetFullPath(databaseFile))!, "projects-folder.txt");

    /// <summary>
    /// Where new projects are created, chosen when the app is installed. Empty when none was chosen.
    /// Projects that were opened from an existing folder keep their own place.
    /// </summary>
    private string HoursSetting => Path.Combine(Path.GetDirectoryName(Path.GetFullPath(DatabaseFile))!, "hours-per-week.txt");

    /// <summary>The hours of a working week, for utilization. 40 unless changed.</summary>
    public double HoursPerWeek
    {
        get => File.Exists(HoursSetting) && double.TryParse(File.ReadAllText(HoursSetting).Trim(), System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out var h) && h > 0 ? h : 40;
        set
        {
            if (value <= 0 || value > 168) throw new ArgumentException("Enter the hours of a working week, between 1 and 168.");
            File.WriteAllText(HoursSetting, value.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
    }

    private string ThemeSetting => Path.Combine(Path.GetDirectoryName(Path.GetFullPath(DatabaseFile))!, "theme.txt");

    /// <summary>Light, dark, or as Windows is set. Follows Windows unless the user chose.</summary>
    public ThemeChoice Theme
    {
        get => File.Exists(ThemeSetting) && Enum.TryParse<ThemeChoice>(File.ReadAllText(ThemeSetting).Trim(), true, out var t)
               && Enum.IsDefined(t) ? t : ThemeChoice.Windows;
        set => File.WriteAllText(ThemeSetting, value.ToString());
    }

    public string ProjectsFolder
    {
        get => File.Exists(ProjectsFolderFile(DatabaseFile)) ? File.ReadAllText(ProjectsFolderFile(DatabaseFile)).Trim() : "";
        set => File.WriteAllText(ProjectsFolderFile(DatabaseFile), value.Trim());
    }

    private string SkipSetting => Path.Combine(Path.GetDirectoryName(Path.GetFullPath(DatabaseFile))!, "template-folders.json");

    private Dictionary<string, List<string>> ReadSkips()
    {
        try
        {
            if (File.Exists(SkipSetting))
                return new(JsonSerializer.Deserialize<Dictionary<string, List<string>>>(File.ReadAllText(SkipSetting))!, PathUtil.Comparer);
        }
        catch (JsonException) { } // a damaged settings file means "everything on"
        return new(PathUtil.Comparer);
    }

    /// <summary>Template folders the user has switched off by default.</summary>
    public List<string> SkippedFolders(string templatePath) =>
        ReadSkips().GetValueOrDefault(PathUtil.Normalize(templatePath.Trim())) ?? new();

    public void SaveSkippedFolders(string templatePath, IEnumerable<string> folders)
    {
        var all = ReadSkips();
        all[PathUtil.Normalize(templatePath.Trim())] = folders.ToList();
        File.WriteAllText(SkipSetting, JsonSerializer.Serialize(all, new JsonSerializerOptions { WriteIndented = true }));
    }

    public void Dispose()
    {
        Scans.CancelAndWait(); // a background reading of files must end before the database is closed
        Db.Dispose();
    }
}
