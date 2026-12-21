namespace ProjectFileTracker.Core;

public enum ItemStatus { Present, Missing }
public enum FolderRole { Default, Custom, Template, Mail }
public enum TargetType { Project, Folder, File, Email, Task, DatedEvent, Milestone }
public enum TimeLabel { DetectedAt, RecordedAt, EnteredDate }
public enum EmailDirection { Sent, Received }
/// <summary>How the app looks: as Windows apps are set to look, or always light, or always dark.</summary>
public enum ThemeChoice { Windows, Light, Dark }
/// <summary>Cancelled is kept only for tasks cancelled in 2.9; it is no longer offered. Unwanted tasks are deleted.</summary>
public enum WorkStatus { NotStarted, InProgress, OnHold, Waiting, Done, Cancelled }
public enum PromptStatus { Pending, Confirmed, Rejected, Expired }

public enum EventKind
{
    ProjectCreated, ProjectRemoved, ProjectFolderLocated,
    FolderAdded, FolderRenamed, FolderMoved, FolderMissing, FolderFound,
    FileAdded, FileRenamed, FileMoved, FileModified, FileMissing, FileFound,
    MatchPrompted, MatchConfirmed, MatchRejected,
    NoteAdded, NoteCorrected,
    SectionAdded, EmailAdded, EmailUpdated, MailFolderChosen,
    TaskCreated, TaskEdited, TaskCompleted, TaskStarted, TaskDeleted,
    TimeLogged, TimeDeleted,
    MilestoneAdded, MilestoneEdited, MilestoneReached,
    DateEntered, DateCorrected,
    ScanWarning
}

public sealed record Project(long Id, string Name, string RootPath, string Description, string ProjectType, DateTime CreatedRecordedAt);

public sealed record Folder(long Id, long ProjectId, string CurrentPath, string RelativePath, string VolumeSerial, string FileId,
    FolderRole Role, ItemStatus Status, DateTime WindowsCreatedUtc, DateTime LinkedAt)
{
    public string Name => Path.GetFileName(CurrentPath);
}

public sealed record TrackedFile(long Id, long ProjectId, long? FolderId, string CurrentPath, string FileName, string VolumeSerial, string FileId,
    long SizeBytes, DateTime WindowsCreatedUtc, DateTime WindowsModifiedUtc, string? Sha256, ItemStatus Status, DateTime LinkedAt, DateTime LastSeenAt);

public sealed record Note(long Id, long ProjectId, TargetType TargetType, long TargetId, string Body, DateTime RecordedAtUtc, long? CorrectsNoteId);

public sealed record TimelineEntry(long Id, long? ProjectId, TargetType TargetType, long TargetId, EventKind Kind, TimeLabel TimeLabel,
    DateTime? EventTimeUtc, DateOnly? EnteredDate, DateTime RecordedAtUtc, string ItemName, string Summary, string Details)
{
    public string LabelText => TimeLabel switch
    {
        TimeLabel.DetectedAt => "Detected at",
        TimeLabel.RecordedAt => "Recorded at",
        _ => "Entered date"
    };
    public string TimeText => EnteredDate is { } d ? Time.Show(d) : Time.Show(EventTimeUtc!.Value);
    public DateTime SortKey => EnteredDate is { } d ? d.ToDateTime(new TimeOnly(23, 59, 59)) : EventTimeUtc!.Value.ToLocalTime();
}

/// <param name="Colour">One of <see cref="SectionColours.All"/>.</param>
public sealed record Section(long Id, long ProjectId, string Name, long FolderId, string Colour);

/// <summary>The colours a mail section can have. How each looks is up to the window.</summary>
public static class SectionColours
{
    public static readonly string[] All =
        { "Blue", "Green", "Red", "Orange", "Purple", "Teal", "Pink", "Amber", "Indigo", "Lime", "Brown", "Grey" };

    /// <summary>A section without a chosen colour gets one from its number, so that it keeps the same one.</summary>
    public static string For(long sectionId, string? chosen) =>
        chosen is { Length: > 0 } c && All.Contains(c) ? c : All[(int)((sectionId - 1) % All.Length + All.Length) % All.Length];
}

public sealed record Email(long Id, long ProjectId, long TrackedFileId, string Title, EmailDirection? Direction, DateOnly? MessageDate,
    long? SectionId, long? PickedSectionId, string SectionName, long? ReplyToId, string FilePath, ItemStatus FileStatus, DateTime LinkedAt,
    string Subject = "", string Sender = "", string Recipients = "")
{
    /// <summary>The name of the saved file, without its extension.</summary>
    public string FileTitle => Path.GetFileNameWithoutExtension(FilePath);

    public DateOnly SortDate => MessageDate ?? DateOnly.FromDateTime(LinkedAt.ToLocalTime());
}

public sealed record EmailThreadNode(Email Email, List<EmailThreadNode> Replies);

/// <param name="ProjectId">Null for a general task, which belongs to no project.</param>
/// <param name="StartedUtc">When it was first started; <paramref name="CompletedUtc"/> when it was marked done.</param>
public sealed record ProjectTask(long Id, long? ProjectId, string Title, string Description, DateOnly? DueDate, WorkStatus Status,
    long? MilestoneId, DateTime RecordedAtUtc, string GroupName = "", bool Important = false, DateTime? StartedUtc = null,
    DateTime? CompletedUtc = null)
{
    public bool IsOpen => Status is WorkStatus.NotStarted or WorkStatus.InProgress or WorkStatus.OnHold or WorkStatus.Waiting;
    public bool IsOverdueOn(DateOnly today) => IsOpen && DueDate is { } d && d < today;
}

/// <summary>
/// Time spent on a task, or on a project or general work without a task. A running timer has a start and no end yet.
/// <paramref name="TaskTitle"/> is kept so that the time still reads well after its task is deleted.
/// </summary>
public sealed record TimeEntry(long Id, long? ProjectId, long? TaskId, string TaskTitle, DateOnly WorkDate, DateTime? StartUtc,
    DateTime? EndUtc, int? Minutes, string Note, DateTime RecordedAtUtc)
{
    public bool Running => StartUtc is not null && EndUtc is null;
    public int MinutesAt(DateTime nowUtc) => Minutes ?? (StartUtc is { } s ? Math.Max(0, (int)(nowUtc - s).TotalMinutes) : 0);
}

public sealed record Milestone(long Id, long ProjectId, string Name, int Percent, DateOnly? TargetDate, DateOnly? ReachedDate);

public sealed record MilestoneProgress(Milestone Milestone, int DoneTasks, int TotalTasks, double Earned);

/// <param name="Planned">The share of the project whose milestones were due by today; null when no milestone has a target date.</param>
public sealed record Progress(double Percent, int AssignedPercent, int TasksWithoutMilestone, List<MilestoneProgress> Milestones, string Basis,
    double? Planned = null)
{
    /// <summary>How far progress is behind what was planned by today, in percent; 0 when on track or not planned.</summary>
    public double Behind => Planned is { } planned && planned - Percent > 0.5 ? planned - Percent : 0;
}

public sealed record DatedEvent(long Id, long ProjectId, string Kind, DateOnly EnteredDate, DateTime RecordedAtUtc, long? TrackedFileId,
    long? CorrectsId, bool IsCorrected);

public sealed record MatchPromptRow(long Id, long ProjectId, bool IsFolder, long MissingId, string CandidatePath, string CandidateVolumeSerial,
    string CandidateFileId, string? CandidateSha256, string Reason, PromptStatus Status);
