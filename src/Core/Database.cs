namespace ProjectFileTracker.Core;

public static class Database
{
    public static SqliteConnection Open(string file)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(file))!);
        var db = new SqliteConnection(file);
        db.Script(Schema);
        // Added in 2.2: the subject, sender and recipients of a mail. Older databases get the columns here.
        var columns = db.Query("PRAGMA table_info(Email)", r => r.Text("name"));
        foreach (var column in new[] { "Subject", "Sender", "Recipients" })
            if (!columns.Contains(column)) db.Script($"ALTER TABLE Email ADD COLUMN {column} TEXT;");
        // Added in 2.3: the mail folder the user chose by hand.
        if (!db.Query("PRAGMA table_info(Project)", r => r.Text("name")).Contains("MailFolderId"))
            db.Script("ALTER TABLE Project ADD COLUMN MailFolderId INTEGER REFERENCES Folder(Id);");
        // Added in 2.7: the colour of a mail section.
        if (!db.Query("PRAGMA table_info(Section)", r => r.Text("name")).Contains("Colour"))
            db.Script("ALTER TABLE Section ADD COLUMN Colour TEXT;");
        // Added in 3.0: tasks that belong to no project (general tasks), with a group, a star and when they were started
        // and finished; their timeline entries have no project either. SQLite cannot drop NOT NULL, so the two tables are
        // copied into new ones. Every row is kept with its id. A copy of the database as it was is saved next to it first.
        if (NotNull(db, "Task", "ProjectId") || NotNull(db, "Event", "ProjectId")) KeepCopy(db, file, "before-3.0");
        if (NotNull(db, "Task", "ProjectId"))
            db.Script("""
                PRAGMA foreign_keys = OFF;
                BEGIN;
                CREATE TABLE TaskNew(
                    Id INTEGER PRIMARY KEY, ProjectId INTEGER REFERENCES Project(Id), Title TEXT NOT NULL, Description TEXT NOT NULL,
                    DueDate TEXT, Status TEXT NOT NULL, MilestoneId INTEGER REFERENCES Milestone(Id), RecordedAtUtc TEXT NOT NULL,
                    GroupName TEXT NOT NULL DEFAULT '', Important INTEGER NOT NULL DEFAULT 0, StartedUtc TEXT, CompletedUtc TEXT);
                INSERT INTO TaskNew(Id,ProjectId,Title,Description,DueDate,Status,MilestoneId,RecordedAtUtc)
                    SELECT Id,ProjectId,Title,Description,DueDate,Status,MilestoneId,RecordedAtUtc FROM Task;
                DROP TABLE Task;
                ALTER TABLE TaskNew RENAME TO Task;
                COMMIT;
                PRAGMA foreign_keys = ON;
                """);
        if (NotNull(db, "Event", "ProjectId"))
        {
            db.Script("""
                PRAGMA foreign_keys = OFF;
                BEGIN;
                DROP TRIGGER IF EXISTS EventNoUpdate;
                DROP TRIGGER IF EXISTS EventNoDelete;
                CREATE TABLE EventNew(
                    Id INTEGER PRIMARY KEY, ProjectId INTEGER REFERENCES Project(Id), TargetType TEXT NOT NULL, TargetId INTEGER NOT NULL,
                    Kind TEXT NOT NULL, TimeLabel TEXT NOT NULL, EventTimeUtc TEXT, EnteredDate TEXT, RecordedAtUtc TEXT NOT NULL,
                    ItemName TEXT NOT NULL, Summary TEXT NOT NULL, Details TEXT NOT NULL);
                INSERT INTO EventNew(Id,ProjectId,TargetType,TargetId,Kind,TimeLabel,EventTimeUtc,EnteredDate,RecordedAtUtc,ItemName,Summary,Details)
                    SELECT Id,ProjectId,TargetType,TargetId,Kind,TimeLabel,EventTimeUtc,EnteredDate,RecordedAtUtc,ItemName,Summary,Details FROM Event;
                DROP TABLE Event;
                ALTER TABLE EventNew RENAME TO Event;
                COMMIT;
                PRAGMA foreign_keys = ON;
                """);
            db.Script(Schema); // puts the index and the triggers that keep timeline entries from being changed back
        }
        return db;
    }

    /// <summary>Saves a copy of the database before its tables are changed. An existing copy is never overwritten.</summary>
    private static void KeepCopy(SqliteConnection db, string file, string label)
    {
        var full = Path.GetFullPath(file);
        var copy = Path.Combine(Path.GetDirectoryName(full)!, Path.GetFileNameWithoutExtension(full) + "-" + label + Path.GetExtension(full));
        if (File.Exists(copy)) return;
        db.Execute("VACUUM INTO ?", copy);
    }

    private static bool NotNull(SqliteConnection db, string table, string column) =>
        db.Query($"PRAGMA table_info({table})", r => (Name: r.Text("name"), NotNull: r.Long("notnull") != 0))
          .Any(c => c.Name == column && c.NotNull);

    // TODO Q13: the database is not encrypted. Ask before adding encryption.
    // Notes, timeline entries and dated events are protected by triggers: they can only be added.
    // Tasks and time entries can be deleted by the user (asked for in 3.0); each deletion is on the timeline.
    // Tracked files and folders are never deleted, only marked Missing.
    private const string Schema = """
    CREATE TABLE IF NOT EXISTS Project(
        Id INTEGER PRIMARY KEY, Name TEXT NOT NULL, RootPath TEXT NOT NULL, Description TEXT NOT NULL,
        ProjectType TEXT NOT NULL, CreatedRecordedAt TEXT NOT NULL, RemovedAt TEXT,
        MailFolderId INTEGER REFERENCES Folder(Id));
    CREATE TABLE IF NOT EXISTS Folder(
        Id INTEGER PRIMARY KEY, ProjectId INTEGER NOT NULL REFERENCES Project(Id), CurrentPath TEXT NOT NULL, RelativePath TEXT NOT NULL,
        VolumeSerial TEXT NOT NULL, FileId TEXT NOT NULL, Role TEXT NOT NULL, Status TEXT NOT NULL,
        WindowsCreatedUtc TEXT NOT NULL, LinkedAt TEXT NOT NULL, LastSeenAt TEXT NOT NULL);
    CREATE TABLE IF NOT EXISTS TrackedFile(
        Id INTEGER PRIMARY KEY, ProjectId INTEGER NOT NULL REFERENCES Project(Id), FolderId INTEGER REFERENCES Folder(Id),
        CurrentPath TEXT NOT NULL, FileName TEXT NOT NULL, VolumeSerial TEXT NOT NULL, FileId TEXT NOT NULL, SizeBytes INTEGER NOT NULL,
        WindowsCreatedUtc TEXT NOT NULL, WindowsModifiedUtc TEXT NOT NULL, Sha256 TEXT, Status TEXT NOT NULL,
        LinkedAt TEXT NOT NULL, LastSeenAt TEXT NOT NULL);
    CREATE TABLE IF NOT EXISTS Note(
        Id INTEGER PRIMARY KEY, ProjectId INTEGER NOT NULL REFERENCES Project(Id), TargetType TEXT NOT NULL, TargetId INTEGER NOT NULL,
        Body TEXT NOT NULL, RecordedAtUtc TEXT NOT NULL, CorrectsNoteId INTEGER REFERENCES Note(Id));
    CREATE TABLE IF NOT EXISTS Event(
        Id INTEGER PRIMARY KEY, ProjectId INTEGER REFERENCES Project(Id), TargetType TEXT NOT NULL, TargetId INTEGER NOT NULL,
        Kind TEXT NOT NULL, TimeLabel TEXT NOT NULL, EventTimeUtc TEXT, EnteredDate TEXT, RecordedAtUtc TEXT NOT NULL,
        ItemName TEXT NOT NULL, Summary TEXT NOT NULL, Details TEXT NOT NULL);
    CREATE TABLE IF NOT EXISTS MatchPrompt(
        Id INTEGER PRIMARY KEY, ProjectId INTEGER NOT NULL REFERENCES Project(Id), IsFolder INTEGER NOT NULL, MissingId INTEGER NOT NULL,
        CandidatePath TEXT NOT NULL, CandidateVolumeSerial TEXT NOT NULL, CandidateFileId TEXT NOT NULL, CandidateSha256 TEXT,
        Reason TEXT NOT NULL, Status TEXT NOT NULL, CreatedAt TEXT NOT NULL, ResolvedAt TEXT);
    CREATE TABLE IF NOT EXISTS Section(
        Id INTEGER PRIMARY KEY, ProjectId INTEGER NOT NULL REFERENCES Project(Id), Name TEXT NOT NULL, FolderId INTEGER NOT NULL REFERENCES Folder(Id),
        Colour TEXT);
    CREATE TABLE IF NOT EXISTS Email(
        Id INTEGER PRIMARY KEY, ProjectId INTEGER NOT NULL REFERENCES Project(Id), TrackedFileId INTEGER NOT NULL UNIQUE REFERENCES TrackedFile(Id),
        Direction TEXT, MessageDate TEXT, SectionId INTEGER REFERENCES Section(Id), ReplyToId INTEGER REFERENCES Email(Id), LinkedAt TEXT NOT NULL,
        Subject TEXT, Sender TEXT, Recipients TEXT);
    CREATE TABLE IF NOT EXISTS Milestone(
        Id INTEGER PRIMARY KEY, ProjectId INTEGER NOT NULL REFERENCES Project(Id), Name TEXT NOT NULL, Percent INTEGER NOT NULL,
        TargetDate TEXT, ReachedDate TEXT);
    CREATE TABLE IF NOT EXISTS Task(
        Id INTEGER PRIMARY KEY, ProjectId INTEGER REFERENCES Project(Id), Title TEXT NOT NULL, Description TEXT NOT NULL,
        DueDate TEXT, Status TEXT NOT NULL, MilestoneId INTEGER REFERENCES Milestone(Id), RecordedAtUtc TEXT NOT NULL,
        GroupName TEXT NOT NULL DEFAULT '', Important INTEGER NOT NULL DEFAULT 0, StartedUtc TEXT, CompletedUtc TEXT);
    CREATE TABLE IF NOT EXISTS TaskFileLink(
        TaskId INTEGER NOT NULL REFERENCES Task(Id), TrackedFileId INTEGER NOT NULL REFERENCES TrackedFile(Id), PRIMARY KEY(TaskId, TrackedFileId));
    CREATE TABLE IF NOT EXISTS TimeEntry(
        Id INTEGER PRIMARY KEY, ProjectId INTEGER REFERENCES Project(Id), TaskId INTEGER REFERENCES Task(Id) ON DELETE SET NULL,
        TaskTitle TEXT NOT NULL, WorkDate TEXT NOT NULL, StartUtc TEXT, EndUtc TEXT, Minutes INTEGER, Note TEXT NOT NULL,
        RecordedAtUtc TEXT NOT NULL);
    CREATE TABLE IF NOT EXISTS DatedEvent(
        Id INTEGER PRIMARY KEY, ProjectId INTEGER NOT NULL REFERENCES Project(Id), Kind TEXT NOT NULL, EnteredDate TEXT NOT NULL,
        RecordedAtUtc TEXT NOT NULL, TrackedFileId INTEGER REFERENCES TrackedFile(Id), CorrectsId INTEGER REFERENCES DatedEvent(Id));

    CREATE INDEX IF NOT EXISTS IxFile ON TrackedFile(ProjectId);
    CREATE INDEX IF NOT EXISTS IxFolder ON Folder(ProjectId);
    CREATE INDEX IF NOT EXISTS IxNote ON Note(TargetType, TargetId);
    CREATE INDEX IF NOT EXISTS IxEvent ON Event(ProjectId);
    CREATE INDEX IF NOT EXISTS IxTime ON TimeEntry(WorkDate);

    CREATE TRIGGER IF NOT EXISTS NoteNoUpdate BEFORE UPDATE ON Note BEGIN SELECT RAISE(ABORT, 'Notes cannot be edited'); END;
    CREATE TRIGGER IF NOT EXISTS NoteNoDelete BEFORE DELETE ON Note BEGIN SELECT RAISE(ABORT, 'Notes cannot be deleted'); END;
    CREATE TRIGGER IF NOT EXISTS EventNoUpdate BEFORE UPDATE ON Event BEGIN SELECT RAISE(ABORT, 'Timeline entries cannot be edited'); END;
    CREATE TRIGGER IF NOT EXISTS EventNoDelete BEFORE DELETE ON Event BEGIN SELECT RAISE(ABORT, 'Timeline entries cannot be deleted'); END;
    CREATE TRIGGER IF NOT EXISTS DatedNoUpdate BEFORE UPDATE ON DatedEvent BEGIN SELECT RAISE(ABORT, 'Dates cannot be edited, add a correction'); END;
    CREATE TRIGGER IF NOT EXISTS DatedNoDelete BEFORE DELETE ON DatedEvent BEGIN SELECT RAISE(ABORT, 'Dates cannot be deleted'); END;
    CREATE TRIGGER IF NOT EXISTS FileNoDelete BEFORE DELETE ON TrackedFile BEGIN SELECT RAISE(ABORT, 'File records are never deleted'); END;
    CREATE TRIGGER IF NOT EXISTS FolderNoDelete BEFORE DELETE ON Folder BEGIN SELECT RAISE(ABORT, 'Folder records are never deleted'); END;
    """;
}
