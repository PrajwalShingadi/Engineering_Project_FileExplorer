namespace ProjectFileTracker.Core.Services;

/// <summary>
/// Emails are files the user saves into the project's mail folder. Direction, date, section and "reply to" are typed in by hand.
/// Subject, sender, recipients and date can be read from the mail file when the user asks (see <see cref="MailReader"/>);
/// the user still checks them before they are saved. The app never sends mail and never moves the file.
/// </summary>
public sealed class EmailService(SqliteConnection db, TimelineService timeline, ProjectService projects, FileService files)
{
    public static bool IsMail(string path) =>
        path.EndsWith(".msg", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".eml", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The project's mail folder. A folder that is on disk always wins over a missing one, so that a mail folder
    /// that was deleted or renamed outside the app does not hide the mails. In order: the folder the user chose,
    /// the template's mail folder, the default "Emails" folder, then the highest folder whose name says it holds mails.
    /// When none is on disk, the recorded one is returned so that the app can say it is missing.
    /// </summary>
    public Folder? EmailsFolder(long projectId)
    {
        var all = files.Folders(projectId);
        var chosen = db.Query("SELECT MailFolderId FROM Project WHERE Id=?", r => r.LongOrNull("MailFolderId"), projectId).FirstOrDefault();
        // The default folders are recorded in a fixed order. All of these still work after a rename.
        var standard = all.Where(f => f.Role == FolderRole.Default).OrderBy(f => f.Id)
            .ElementAtOrDefault(Array.IndexOf(ProjectService.DefaultFolders, "Emails"));
        var recorded = all.Where(f => f.Id == chosen)
            .Concat(all.Where(f => f.Role == FolderRole.Mail))
            .Concat(standard is null ? [] : [standard]).ToList();
        var named = all.Where(f => f.Status == ItemStatus.Present && TemplatePlan.IsMailName(f.Name))
            .OrderBy(f => f.RelativePath.Count(c => c is '\\' or '/')).ThenBy(f => f.Id);
        return recorded.FirstOrDefault(f => f.Status == ItemStatus.Present) ?? named.FirstOrDefault() ?? recorded.FirstOrDefault();
    }

    /// <summary>Whether the project has a mail folder that is on disk.</summary>
    public bool HasMailFolder(long projectId) =>
        EmailsFolder(projectId) is { Status: ItemStatus.Present } f && Directory.Exists(f.CurrentPath);

    /// <summary>Makes a folder of the project its mail folder, and links the mails already in it.</summary>
    public void ChooseMailFolder(long projectId, long folderId)
    {
        var folder = files.Folder(folderId);
        if (folder.ProjectId != projectId) throw new ArgumentException("That folder belongs to another project.");
        if (folder.Status != ItemStatus.Present || !Directory.Exists(folder.CurrentPath)) throw new ArgumentException("That folder is not on disk.");
        db.Transaction(() =>
        {
            db.Execute("UPDATE Project SET MailFolderId=? WHERE Id=?", folderId, projectId);
            timeline.Recorded(projectId, TargetType.Folder, folderId, EventKind.MailFolderChosen, folder.Name, "Mail folder chosen", folder.CurrentPath);
        });
        Discover(projectId);
    }

    internal bool Discover(long projectId)
    {
        var folder = EmailsFolder(projectId);
        if (folder is null || folder.Status != ItemStatus.Present) return false;
        var known = db.Query("SELECT TrackedFileId FROM Email WHERE ProjectId=?", r => r.Long("TrackedFileId"), projectId).ToHashSet();
        var added = false;
        foreach (var f in files.Mails(projectId))
        {
            if (f.Status != ItemStatus.Present || known.Contains(f.Id) || !IsMail(f.CurrentPath) || !PathUtil.IsUnder(f.CurrentPath, folder.CurrentPath)) continue;
            var id = db.Insert("INSERT INTO Email(ProjectId,TrackedFileId,LinkedAt) VALUES(?,?,?)", projectId, f.Id, DateTime.UtcNow);
            timeline.Detected(projectId, TargetType.Email, id, EventKind.EmailAdded, f.FileName, "Email added", f.CurrentPath);
            added = true;
        }
        return added;
    }

    public List<Section> Sections(long projectId) =>
        db.Query("SELECT * FROM Section WHERE ProjectId=? ORDER BY Name COLLATE NOCASE",
            r => new Section(r.Long("Id"), r.Long("ProjectId"), r.Text("Name"), r.Long("FolderId"),
                SectionColours.For(r.Long("Id"), r.TextOrNull("Colour"))), projectId);

    /// <summary>Adds a section and its folder inside the mail folder. Without a colour, it gets one not yet used in the project.</summary>
    public Section AddSection(long projectId, string name, string? colour = null)
    {
        name = name.Trim();
        if (colour is not null && !SectionColours.All.Contains(colour)) throw new ArgumentException("Unknown colour.");
        colour ??= SectionColours.All.Except(Sections(projectId).Select(s => s.Colour)).FirstOrDefault() ?? SectionColours.All[0];
        if (Sections(projectId).Any(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("This section already exists.");
        var emails = EmailsFolder(projectId);
        if (emails is null || !Directory.Exists(emails.CurrentPath)) throw new ArgumentException("The mail folder was not found.");
        var folder = projects.AddFolder(projectId, emails.CurrentPath, name);
        long id = 0;
        db.Transaction(() =>
        {
            id = db.Insert("INSERT INTO Section(ProjectId,Name,FolderId,Colour) VALUES(?,?,?,?)", projectId, name, folder.Id, colour);
            timeline.Recorded(projectId, TargetType.Folder, folder.Id, EventKind.SectionAdded, name, "Email section added", folder.CurrentPath);
        });
        return Sections(projectId).Single(s => s.Id == id);
    }

    /// <summary>Changes the colour a section is shown in. Nothing on disk changes.</summary>
    public void SetSectionColour(long sectionId, string colour)
    {
        if (!SectionColours.All.Contains(colour)) throw new ArgumentException("Unknown colour.");
        db.Execute("UPDATE Section SET Colour=? WHERE Id=?", colour, sectionId);
    }

    private static readonly string[] SentNames = { "sent", "sent items", "sent mail", "sent mails", "sent emails", "send", "outgoing", "outbox", "outbound" };
    private static readonly string[] ReceivedNames =
        { "received", "recived", "recieved", "receive", "inbox", "incoming", "inbound", "received mails", "received emails" };

    /// <summary>
    /// What a mail is likely to be, offered when its details are set for the first time, for the user to check:
    /// Sent or Received when its section or a folder it is saved in says so ("Sent", "Inbox", "Received"),
    /// otherwise Sent when it is from one of the user's own addresses. Null when nothing says.
    /// </summary>
    public EmailDirection? SuggestDirection(Email mail, long? sectionId = null, string? sender = null)
    {
        var names = new List<string>();
        if (Sections(mail.ProjectId).FirstOrDefault(s => s.Id == (sectionId ?? mail.SectionId)) is { } section) names.Add(section.Name);
        if (EmailsFolder(mail.ProjectId) is { } folder && PathUtil.IsUnder(mail.FilePath, folder.CurrentPath))
            names.AddRange(Path.GetRelativePath(folder.CurrentPath, PathUtil.Parent(mail.FilePath))
                .Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries).Reverse());
        foreach (var name in names.Select(n => n.Trim().ToLowerInvariant()))
        {
            if (SentNames.Contains(name)) return EmailDirection.Sent;
            if (ReceivedNames.Contains(name)) return EmailDirection.Received;
        }
        var from = Address(sender ?? mail.Sender);
        return from.Length > 0 && OwnAddresses().Contains(from) ? EmailDirection.Sent : null;
    }

    public List<Email> List(long projectId)
    {
        var sections = Sections(projectId);
        var folders = files.Folders(projectId).ToDictionary(f => f.Id);
        return db.Query("""
            SELECT e.*, f.FileName, f.CurrentPath, f.Status FROM Email e JOIN TrackedFile f ON f.Id=e.TrackedFileId WHERE e.ProjectId=?
            """, r =>
        {
            var path = r.Text("CurrentPath");
            // A section picked by hand wins; otherwise it comes from the subfolder the mail is saved in.
            var picked = r.LongOrNull("SectionId");
            var section = picked is { } p
                ? sections.FirstOrDefault(s => s.Id == p)
                : sections.Where(s => PathUtil.IsUnder(path, folders[s.FolderId].CurrentPath))
                          .OrderByDescending(s => folders[s.FolderId].CurrentPath.Length).FirstOrDefault();
            // The subject is the title once it is known; until then, the file name.
            var subject = r.Text("Subject");
            return new Email(r.Long("Id"), projectId, r.Long("TrackedFileId"),
                subject.Length > 0 ? subject : Path.GetFileNameWithoutExtension(r.Text("FileName")),
                r.EnumOrNull<EmailDirection>("Direction"), r.DateOrNull("MessageDate"), section?.Id, picked, section?.Name ?? "No section",
                r.LongOrNull("ReplyToId"), path, r.Enum<ItemStatus>("Status"), r.Utc("LinkedAt"), subject, r.Text("Sender"), r.Text("Recipients"));
        }, projectId).OrderBy(e => e.SortDate).ThenBy(e => e.Id).ToList();
    }

    /// <param name="subject">The subject, sender and recipients; null keeps what is saved.</param>
    public void SetDetails(long emailId, EmailDirection direction, DateOnly date, long? sectionId, long? replyToId,
        string? subject = null, string? sender = null, string? recipients = null)
    {
        var projectId = db.Query("SELECT ProjectId FROM Email WHERE Id=?", r => r.Long("ProjectId"), emailId).Single();
        var all = List(projectId);
        var before = all.Single(e => e.Id == emailId);
        for (var next = replyToId; next is { } n; next = all.Single(e => e.Id == n).ReplyToId)
        {
            if (n == emailId) throw new ArgumentException("An email cannot be a reply to itself or to its own reply.");
            if (all.All(e => e.Id != n)) throw new ArgumentException("The email being replied to belongs to another project.");
        }
        if (sectionId is { } s && Sections(projectId).All(x => x.Id != s)) throw new ArgumentException("Unknown section.");
        subject = subject?.Trim() ?? before.Subject;
        sender = sender?.Trim() ?? before.Sender;
        recipients = recipients?.Trim() ?? before.Recipients;
        if (before.Direction == direction && before.MessageDate == date && before.PickedSectionId == sectionId && before.ReplyToId == replyToId
            && before.Subject == subject && before.Sender == sender && before.Recipients == recipients) return;

        db.Transaction(() =>
        {
            db.Execute("UPDATE Email SET Direction=?,MessageDate=?,SectionId=?,ReplyToId=?,Subject=?,Sender=?,Recipients=? WHERE Id=?",
                direction, date, sectionId, replyToId, subject, sender, recipients, emailId);
            var after = List(projectId).Single(e => e.Id == emailId);
            string Title(long? id) => id is null ? "none" : all.Single(e => e.Id == id).Title;
            timeline.Recorded(projectId, TargetType.Email, emailId, EventKind.EmailUpdated, after.Title, "Email details saved",
                $"Direction: {before.Direction?.ToString() ?? "not set"} -> {direction}\n" +
                $"Message date: {(before.MessageDate is null ? "not set" : Time.Show(before.MessageDate))} -> {Time.Show(date)}\n" +
                $"Section: {before.SectionName} -> {after.SectionName}\n" +
                $"Reply to: {Title(before.ReplyToId)} -> {Title(replyToId)}" +
                (before.Subject == subject ? "" : $"\nSubject: {Shown(before.Subject)} -> {Shown(subject)}") +
                (before.Sender == sender ? "" : $"\nFrom: {Shown(before.Sender)} -> {Shown(sender)}") +
                (before.Recipients == recipients ? "" : $"\nTo: {Shown(before.Recipients)} -> {Shown(recipients)}"));
            if (before.MessageDate != date)
                timeline.Entered(projectId, TargetType.Email, emailId, EventKind.DateEntered, date, after.Title,
                    $"Email {direction.ToString().ToLowerInvariant()}", after.SectionName);
        });
    }

    private static string Shown(string text) => text.Length == 0 ? "not set" : text;

    /// <summary>The address in "Name &lt;name@example.com&gt;", or the text itself when it is only an address.</summary>
    public static string Address(string sender)
    {
        var open = sender.LastIndexOf('<');
        var close = sender.LastIndexOf('>');
        var address = open >= 0 && close > open ? sender[(open + 1)..close] : sender;
        return address.Contains('@') ? address.Trim().ToLowerInvariant() : "";
    }

    /// <summary>
    /// The user's own addresses: those of mails the user marked Sent, in any project. A mail from one of them
    /// is offered as Sent, for the user to confirm.
    /// </summary>
    public HashSet<string> OwnAddresses() =>
        db.Query("SELECT Sender FROM Email WHERE Direction=? AND Sender IS NOT NULL", r => Address(r.Text("Sender")), EmailDirection.Sent)
            .Where(a => a.Length > 0).ToHashSet();

    /// <summary>Mail conversations: first mails in date order, each with its replies under it.</summary>
    public List<EmailThreadNode> Threads(long projectId, long? sectionId = null, bool onlyWithoutSection = false)
    {
        var all = List(projectId);
        var children = all.Where(e => e.ReplyToId is not null).ToLookup(e => e.ReplyToId!.Value);
        EmailThreadNode Node(Email e) => new(e, children[e.Id].OrderBy(c => c.SortDate).ThenBy(c => c.Id).Select(Node).ToList());
        var roots = all.Where(e => e.ReplyToId is null).Select(Node);
        // A conversation is shown in the section of its first mail.
        if (sectionId is not null) roots = roots.Where(n => n.Email.SectionId == sectionId);
        else if (onlyWithoutSection) roots = roots.Where(n => n.Email.SectionId is null);
        return roots.ToList();
    }
}
