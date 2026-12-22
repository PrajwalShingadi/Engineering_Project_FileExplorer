namespace ProjectFileTracker.Core.Services;

public sealed class ProjectSetupException(string message, IReadOnlyList<string> created) : Exception(message)
{
    public IReadOnlyList<string> CreatedFolders { get; } = created;
}

public sealed class ProjectService(SqliteConnection db, TimelineService timeline, FileService files)
{
    // TODO Q5: confirm the Notes folder is still wanted now that reference notes live in the app.
    // TODO Q9: only items inside the project folder are tracked until outside files are decided.
    public static readonly string[] DefaultFolders = { "Inputs", "Outputs", "Q&A", "Emails", "Notes" };
    public static readonly string[] ProjectTypes = { "Engineering", "Tender", "Other" };

    private static Project Map(SqliteConnection.DbRow r) => new(
        r.Long("Id"), r.Text("Name"), r.Text("RootPath"), r.Text("Description"), r.Text("ProjectType"), r.Utc("CreatedRecordedAt"));

    public List<Project> List() => db.Query("SELECT * FROM Project WHERE RemovedAt IS NULL ORDER BY Name COLLATE NOCASE", Map);
    public Project Get(long id) => db.Query("SELECT * FROM Project WHERE Id=?", Map, id).Single();

    public Project Create(string name, string rootPath, string description = "", string projectType = "Engineering", string generalNotes = "",
        string? templatePath = null, IReadOnlyCollection<string>? skipFolders = null)
    {
        (name, var root) = CheckNew(name, rootPath);

        // The root may be missing, but the place it goes into must exist.
        if (!Directory.Exists(root) && !Directory.Exists(PathUtil.Parent(root)))
            throw new ArgumentException("The path does not exist.");

        TemplatePlan? template = null;
        if (!string.IsNullOrWhiteSpace(templatePath))
        {
            template = TemplatePlan.Read(templatePath.Trim());
            if (PathUtil.Same(template.Root, root) || PathUtil.IsUnder(root, template.Root) || PathUtil.IsUnder(template.Root, root))
                throw new ArgumentException("The project folder and the template folder must be separate.");
        }

        var skipped = 0;
        if (template is not null && skipFolders is { Count: > 0 })
        {
            var all = template.Folders.Count;
            template = template.Without(skipFolders);
            skipped = all - template.Folders.Count;
        }

        var created = new List<string>();
        var folders = new List<(DiskItem Item, FolderRole Role)>();
        var sections = new List<string>(); // full paths of the mail folder's own subfolders
        try
        {
            MakeFolder(root, created);
            void Add(string relative, FolderRole role)
            {
                var path = Path.Combine(root, relative);
                MakeFolder(path, created);
                folders.Add((DiskReader.Read(path) ?? throw new IOException("Could not read " + path), role));
            }

            if (template is null)
            {
                foreach (var folder in DefaultFolders) Add(folder, FolderRole.Default);
            }
            else
            {
                var mail = template.MailFolder();
                foreach (var folder in template.Folders)
                {
                    Add(folder, folder == mail ? FolderRole.Mail : FolderRole.Template);
                    if (mail is not null && PathUtil.Same(PathUtil.Parent(folder), mail)) sections.Add(Path.Combine(root, folder));
                }
                if (mail is null) Add("Emails", FolderRole.Mail);
                foreach (var file in template.Files)
                {
                    var target = Path.Combine(root, file);
                    if (File.Exists(target)) continue; // never overwrite
                    File.Copy(Path.Combine(template.Root, file), target, false);
                    created.Add(target);
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            var why = e switch
            {
                UnauthorizedAccessException => "The path is not writable.",
                PathTooLongException => "The path is too long.",
                _ => "The folders could not be created: " + e.Message
            };
            var list = created.Count == 0 ? "Nothing was created."
                : $"Already created (left in place): {created.Count}\n" + string.Join("\n", created.Take(15))
                  + (created.Count > 15 ? $"\n… and {created.Count - 15} more" : "");
            throw new ProjectSetupException($"{why}\n{list}", created);
        }

        long id = 0;
        db.Transaction(() =>
        {
            id = db.Insert("INSERT INTO Project(Name,RootPath,Description,ProjectType,CreatedRecordedAt) VALUES(?,?,?,?,?)",
                name, root, description.Trim(), projectType, DateTime.UtcNow);
            foreach (var (item, role) in folders)
            {
                var folderId = files.InsertFolder(id, root, item, role);
                if (sections.Any(s => PathUtil.Same(s, item.Path)))
                    db.Execute("INSERT INTO Section(ProjectId,Name,FolderId) VALUES(?,?,?)", id, Path.GetFileName(item.Path), folderId);
            }
            timeline.Recorded(id, TargetType.Project, id, EventKind.ProjectCreated, name, "Project created",
                template is null ? root : $"{root}\nFrom template: {template.Root}" + (skipped > 0 ? $"\nFolders switched off: {skipped}" : ""));
            if (!string.IsNullOrWhiteSpace(generalNotes))
                new NoteService(db, timeline).Add(id, TargetType.Project, id, generalNotes);
        });
        return Get(id);
    }

    /// <summary>The name and folder of a new project, checked against the projects already there.</summary>
    /// <summary>A whole drive holds the Recycle Bin and Windows' own folders, so it cannot be a project.</summary>
    private const string WholeDrive = "A project cannot be a whole drive. Choose a folder on the drive.";

    private (string Name, string Root) CheckNew(string name, string rootPath)
    {
        name = name.Trim();
        if (name.Length == 0) throw new ArgumentException("Enter a project name.");
        if (List().Any(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("A project with this name already exists.");
        if (string.IsNullOrWhiteSpace(rootPath) || !Path.IsPathFullyQualified(rootPath.Trim()))
            throw new ArgumentException("Enter the full folder path, for example D:\\Projects\\MyProject.");
        var root = PathUtil.Normalize(rootPath.Trim());
        if (PathUtil.IsDrive(root)) throw new ArgumentException(WholeDrive);
        foreach (var other in List())
            if (PathUtil.Same(other.RootPath, root) || PathUtil.IsUnder(root, other.RootPath) || PathUtil.IsUnder(other.RootPath, root))
                throw new ArgumentException($"This folder overlaps with the project \"{other.Name}\".");
        return (name, root);
    }

    /// <summary>
    /// Adds a project folder that already exists, exactly as it is: nothing is created, copied or changed on disk.
    /// Its folders and files are found by the first check. A folder called "... Correspondence", "Emails" or "Mails"
    /// becomes the mail folder, and its own subfolders the mail sections.
    /// </summary>
    public Project AddExisting(string name, string rootPath, string description = "", string projectType = "Engineering", string generalNotes = "")
    {
        (name, var root) = CheckNew(name, rootPath);
        if (!Directory.Exists(root)) throw new ArgumentException("That folder was not found. Choose a folder that already exists.");

        // Only the folder names are needed to find the mail folder, so files are not read here.
        var folders = new List<string>();
        try
        {
            var options = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 3, IgnoreInaccessible = true };
            foreach (var folder in new DirectoryInfo(root).EnumerateDirectories("*", options))
                if (folder.LinkTarget is null && !PathUtil.IsIgnored(folder.Name)) folders.Add(Path.GetRelativePath(root, folder.FullName));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new ArgumentException("The folder could not be read: " + e.Message);
        }
        var mail = new TemplatePlan(root, folders, new List<string>()).MailFolder();
        var sections = mail is null ? new List<string>() : folders.Where(f => PathUtil.Same(PathUtil.Parent(f), mail)).ToList();

        long id = 0;
        db.Transaction(() =>
        {
            id = db.Insert("INSERT INTO Project(Name,RootPath,Description,ProjectType,CreatedRecordedAt) VALUES(?,?,?,?,?)",
                name, root, description.Trim(), projectType, DateTime.UtcNow);
            if (mail is not null && DiskReader.Read(Path.Combine(root, mail)) is { IsFolder: true } mailItem)
            {
                files.InsertFolder(id, root, mailItem, FolderRole.Mail);
                foreach (var section in sections)
                    if (DiskReader.Read(Path.Combine(root, section)) is { IsFolder: true } item)
                    {
                        var folderId = files.InsertFolder(id, root, item, FolderRole.Custom);
                        db.Execute("INSERT INTO Section(ProjectId,Name,FolderId) VALUES(?,?,?)", id, Path.GetFileName(item.Path), folderId);
                    }
            }
            timeline.Recorded(id, TargetType.Project, id, EventKind.ProjectCreated, name, "Existing project folder added",
                mail is null ? root : $"{root}\nMail folder: {mail}");
            if (!string.IsNullOrWhiteSpace(generalNotes))
                new NoteService(db, timeline).Add(id, TargetType.Project, id, generalNotes);
        });
        return Get(id);
    }

    private static void MakeFolder(string path, List<string> created)
    {
        if (Directory.Exists(path)) return; // use it as it is; never overwrite
        Directory.CreateDirectory(path);
        created.Add(path);
    }

    /// <summary>Adds a folder in the app, which also creates it on disk.</summary>
    public Folder AddFolder(long projectId, string parentPath, string name)
    {
        lock (db.FileGate)
        {
            db.NoteFileChange(projectId);
            return AddFolderLocked(projectId, parentPath, name);
        }
    }

    private Folder AddFolderLocked(long projectId, string parentPath, string name)
    {
        var project = Get(projectId);
        name = ItemNames.Check(name);
        var parent = PathUtil.Normalize(parentPath);
        if (!PathUtil.Same(parent, project.RootPath) && !PathUtil.IsUnder(parent, project.RootPath))
            throw new ArgumentException("The folder must be inside the project folder.");
        if (!Directory.Exists(parent)) throw new ArgumentException("The parent folder was not found.");
        var path = Path.Combine(parent, name);
        Directory.CreateDirectory(path);
        var existing = files.Folders(projectId).FirstOrDefault(f => f.Status == ItemStatus.Present && PathUtil.Same(f.CurrentPath, path));
        if (existing is not null) return existing;
        long id = 0;
        db.Transaction(() =>
        {
            id = files.InsertFolder(projectId, project.RootPath, DiskReader.Read(path)!, FolderRole.Custom);
            timeline.Recorded(projectId, TargetType.Folder, id, EventKind.FolderAdded, name, "Folder added", path);
        });
        return files.Folder(id);
    }

    /// <summary>Removes the project from the app only. Nothing on disk is touched.</summary>
    public void Remove(long projectId)
    {
        var p = Get(projectId);
        db.Transaction(() =>
        {
            db.Execute("UPDATE Project SET RemovedAt=? WHERE Id=?", DateTime.UtcNow, projectId);
            timeline.Recorded(projectId, TargetType.Project, projectId, EventKind.ProjectRemoved, p.Name, "Project removed from the app");
        });
    }

    /// <summary>Points the app at the project folder after it was moved or its drive letter changed.</summary>
    public void LocateRoot(long projectId, string newRoot)
    {
        lock (db.FileGate)
        {
            db.NoteFileChange(projectId);
            LocateRootLocked(projectId, newRoot);
        }
    }

    private void LocateRootLocked(long projectId, string newRoot)
    {
        var project = Get(projectId);
        newRoot = PathUtil.Normalize(newRoot);
        if (PathUtil.IsDrive(newRoot)) throw new ArgumentException(WholeDrive);
        if (!Directory.Exists(newRoot)) throw new ArgumentException("That folder was not found.");
        if (List().Any(o => o.Id != projectId && (PathUtil.Same(o.RootPath, newRoot) || PathUtil.IsUnder(newRoot, o.RootPath) || PathUtil.IsUnder(o.RootPath, newRoot))))
            throw new ArgumentException("This folder overlaps with another project.");
        string Moved(string path) => PathUtil.IsUnder(path, project.RootPath)
            ? Path.Combine(newRoot, Path.GetRelativePath(project.RootPath, path)) : path;
        db.Transaction(() =>
        {
            db.Execute("UPDATE Project SET RootPath=? WHERE Id=?", newRoot, projectId);
            foreach (var f in files.Folders(projectId))
                db.Execute("UPDATE Folder SET CurrentPath=? WHERE Id=?", Moved(f.CurrentPath), f.Id);
            foreach (var f in files.Files(projectId))
                db.Execute("UPDATE TrackedFile SET CurrentPath=? WHERE Id=?", Moved(f.CurrentPath), f.Id);
            db.Execute("UPDATE MatchPrompt SET Status=? WHERE ProjectId=? AND Status=?", PromptStatus.Expired, projectId, PromptStatus.Pending);
            timeline.Recorded(projectId, TargetType.Project, projectId, EventKind.ProjectFolderLocated, project.Name,
                "Project folder located", $"Old path: {project.RootPath}\nNew path: {newRoot}");
        });
    }
}
