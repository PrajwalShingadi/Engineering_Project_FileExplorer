// A tiny test runner, so no test packages are needed.  Run with:  dotnet run --project tests/Tests
using ProjectFileTracker.Core;
using ProjectFileTracker.Core.Services;

var tests = new List<(string Name, Action<World> Body)>
{
    ("A01 New project creates root, five folders and a 'Project created' event", w =>
    {
        foreach (var f in ProjectService.DefaultFolders) Check.True(Directory.Exists(w.P(f)), f);
        Check.Equal(5, w.T.Files.Folders(w.Id).Count);
        Check.True(w.Events(EventKind.ProjectCreated).Single().Summary == "Project created");
        w.Scan();
        Check.Equal(0, w.Events(EventKind.FolderAdded).Count);
    }),
    ("A02 A file added outside the app appears after a scan", w =>
    {
        w.Write("Inputs/a.txt", "one"); w.Scan();
        var f = w.File("a.txt");
        Check.Equal(ItemStatus.Present, f.Status);
        Check.True(f.Sha256 is not null && f.FolderId is not null);
        Check.Equal("Detected at", w.Events(EventKind.FileAdded).Single().LabelText);
    }),
    ("A02b A file added while running appears shortly through the watcher", w =>
    {
        using var watch = new WatchService(w.T, TimeSpan.FromMilliseconds(200), TimeSpan.FromSeconds(1));
        watch.Start(w.Project);
        Thread.Sleep(500);
        w.Write("Inputs/live.txt", "hello");
        Check.Eventually(() => w.T.Files.Files(w.Id).Any(f => f.FileName == "live.txt"));
    }),
    ("R01 A new folder does not wait for a running check, and is recorded once", w =>
    {
        w.Write("Inputs/a.txt", "one");
        using var paused = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var passes = 0;
        w.T.Scans.BeforeApply = _ => { if (Interlocked.Increment(ref passes) == 1) { paused.Set(); release.Wait(10000); } };
        var scan = Task.Run(() => w.Scan());
        Check.True(paused.Wait(5000), "the check started");
        var add = Task.Run(() => w.T.Projects.AddFolder(w.Id, w.Root, "While checking"));
        var quick = add.Wait(3000);
        release.Set();
        Check.True(quick, "the new folder did not wait for the check");
        Check.True(scan.Wait(10000), "the check finished");
        Check.Equal(2, passes); // it started over with the new folder known
        Check.Equal(ItemStatus.Present, w.Folder("While checking").Status);
        Check.Equal(1, w.Events(EventKind.FolderAdded).Count);
        Check.Equal(0, w.Events(EventKind.FolderMissing).Count);
        Check.True(w.File("a.txt").Sha256 is not null);
    }),
    ("R02 A match answer given during a check is saved at once and not undone", w =>
    {
        w.Write("Inputs/a.txt", "same content"); w.Scan();
        var id = w.File("a.txt").Id;
        System.IO.File.Copy(w.P("Inputs/a.txt"), w.P("Inputs/copy.txt"));
        System.IO.File.Delete(w.P("Inputs/a.txt")); w.Scan();
        var prompt = w.T.Matches.Pending(w.Id).Single();
        using var paused = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var passes = 0;
        w.T.Scans.BeforeApply = _ => { if (Interlocked.Increment(ref passes) == 1) { paused.Set(); release.Wait(10000); } };
        var scan = Task.Run(() => w.Scan());
        Check.True(paused.Wait(5000), "the check started");
        var answer = Task.Run(() => w.T.Matches.Confirm(prompt.Id));
        Check.Eventually(() => w.T.Matches.Pending(w.Id).Count == 0);
        release.Set();
        Check.True(Task.WaitAll(new[] { scan, answer }, 10000), "both finished");
        Check.Equal(id, w.File("copy.txt").Id);
        Check.Equal(ItemStatus.Present, w.File("copy.txt").Status);
        Check.Equal(1, w.T.Files.Files(w.Id).Count);
    }),
    ("T1 Renaming in the app keeps notes and history, for a file and a whole folder", w =>
    {
        w.T.Projects.AddFolder(w.Id, w.P("Inputs"), "Old");
        w.Write("Inputs/Old/a.txt", "one"); w.Write("Inputs/Old/gone.txt", "two"); w.Scan();
        System.IO.File.Delete(w.P("Inputs/Old/gone.txt")); w.Scan();
        var file = w.File("a.txt"); var folder = w.Folder("Old"); var gone = w.File("gone.txt");
        w.T.Notes.Add(w.Id, TargetType.File, file.Id, "keep me");
        var stamp = w.Stamp("Inputs/Old/a.txt");
        var disk = new PlainDisk();
        w.T.Actions.Rename(TargetType.Folder, folder.Id, "New", disk);
        w.T.Actions.Rename(TargetType.File, file.Id, "b.txt", disk);
        Check.Equal(stamp, w.Stamp("Inputs/New/b.txt"));
        w.Scan();
        Check.Equal(w.P("Inputs/New/b.txt"), w.T.Files.File(file.Id).CurrentPath);
        Check.Equal(w.P("Inputs/New"), w.T.Files.Folder(folder.Id).CurrentPath);
        Check.True(w.T.Files.File(gone.Id) is { Status: ItemStatus.Missing } g && g.CurrentPath == w.P("Inputs/New/gone.txt"), "a Missing record follows its folder");
        Check.Equal(2, w.T.Files.Files(w.Id).Count);
        Check.Equal(1, w.T.Notes.For(TargetType.File, file.Id).Count);
        Check.Equal("Renamed in the app from Old", w.Events(EventKind.FolderRenamed).Single().Summary);
        Check.Equal("Recorded at", w.Events(EventKind.FileRenamed).Single().LabelText);
        Check.True(w.Events(EventKind.FileMoved).Count == 0 && w.T.Matches.Pending(w.Id).Count == 0, "nothing detected twice");
    }),
    ("T2 Rename never writes over anything and refuses bad names", w =>
    {
        w.Write("Inputs/a.txt", "one"); w.Write("Inputs/b.txt", "two"); w.Scan();
        var disk = new PlainDisk();
        foreach (var bad in new[] { "b.txt", "", "x/y", "x:y", "what?", "CON", "nul.txt", "ends.", "~$x.docx" })
            Check.Throws(() => w.T.Actions.Rename(TargetType.File, w.File("a.txt").Id, bad, disk));
        Check.Equal("two", System.IO.File.ReadAllText(w.P("Inputs/b.txt")));
        Check.Throws(() => w.T.Actions.Rename(TargetType.Project, w.Id, "Other", disk));
        Check.Throws(() => w.T.Actions.Delete(TargetType.Project, w.Id, disk));
        Check.Equal(0, disk.Done);
    }),
    ("T3 Copy and paste numbers the copies and never writes over", w =>
    {
        w.Write("Inputs/a.txt", "one"); w.Write("Outputs/a.txt", "mine"); w.Scan();
        var disk = new PlainDisk();
        for (var i = 0; i < 2; i++) w.T.Actions.Paste(w.Id, w.P("Outputs"), new[] { w.P("Inputs/a.txt") }, false, disk);
        Check.Equal("mine", System.IO.File.ReadAllText(w.P("Outputs/a.txt")));
        Check.Equal("one", System.IO.File.ReadAllText(w.P("Outputs/a - Copy.txt")));
        Check.True(System.IO.File.Exists(w.P("Outputs/a - Copy (2).txt")) && System.IO.File.Exists(w.P("Inputs/a.txt")));
        var folder = w.T.Actions.Paste(w.Id, w.Root, new[] { w.P("Inputs") }, false, disk).Pasted.Single();
        Check.Equal(w.P("Inputs - Copy"), folder);
        w.Scan();
        Check.True(w.T.Files.Files(w.Id).Count == 5 && w.T.Matches.Pending(w.Id).Count == 0, "copies are new files");
        var into = w.T.Actions.Paste(w.Id, w.P("Inputs"), new[] { w.P("Inputs"), w.Root, w.P("nothing") }, false, disk);
        Check.True(into.Pasted.Count == 0 && into.Problems.Count == 3, "into itself and missing are refused");
        Check.Throws(() => w.T.Actions.Paste(w.Id, w.Base, new[] { w.P("Inputs/a.txt") }, false, disk));
    }),
    ("T4 Cut and paste moves the records along; outside files can be brought in", w =>
    {
        w.Write("Inputs/a.txt", "one"); w.Write("Outputs/a.txt", "other"); w.Scan();
        var moved = w.T.Files.Files(w.Id).Single(f => f.CurrentPath == w.P("Inputs/a.txt"));
        w.T.Notes.Add(w.Id, TargetType.File, moved.Id, "keep me");
        var outside = Path.Combine(w.Base, "from mail.pdf");
        System.IO.File.WriteAllText(outside, "pdf");
        var disk = new PlainDisk();
        var result = w.T.Actions.Paste(w.Id, w.P("Outputs"), new[] { moved.CurrentPath, outside }, true, disk);
        Check.True(result.Problems.Count == 0 && !System.IO.File.Exists(outside));
        var now = w.T.Files.File(moved.Id);
        Check.True(now.CurrentPath == w.P("Outputs/a (2).txt") && now.FolderId == w.Folder("Outputs").Id, now.CurrentPath);
        w.Scan();
        Check.Equal("Moved in the app", w.Events(EventKind.FileMoved).Single().Summary);
        Check.True(w.File("from mail.pdf").Status == ItemStatus.Present && w.T.Matches.Pending(w.Id).Count == 0);
        Check.Equal(3, w.T.Files.Files(w.Id).Count);
        var again = w.T.Actions.Paste(w.Id, w.P("Outputs"), new[] { now.CurrentPath }, true, disk);
        Check.True(again.Pasted.Count == 0 && again.Problems.Count == 0, "moving to where it is does nothing");
    }),
    ("T5 Moving between projects, or moving a project folder, is refused", w =>
    {
        var other = w.T.Projects.Create("Other", Path.Combine(w.Base, "other"));
        w.Write("Inputs/a.txt", "one"); w.Scan();
        var disk = new PlainDisk();
        var across = w.T.Actions.Paste(other.Id, other.RootPath, new[] { w.P("Inputs/a.txt"), w.Root }, true, disk);
        Check.True(across.Problems.Count == 2 && disk.Done == 0);
        var whole = w.T.Actions.Paste(w.Id, w.Root, new[] { w.Base }, true, disk);
        Check.True(whole.Problems.Count == 1 && disk.Done == 0);
        Check.Equal(1, w.T.Actions.Paste(other.Id, other.RootPath, new[] { w.P("Inputs/a.txt") }, false, disk).Pasted.Count);
    }),
    ("T6 Delete goes to the Recycle Bin, keeps records and notes, and can come back", w =>
    {
        w.T.Projects.AddFolder(w.Id, w.P("Inputs"), "Old");
        w.Write("Inputs/Old/a.txt", "one"); w.Scan();
        var file = w.File("a.txt"); var folder = w.Folder("Old");
        w.T.Notes.Add(w.Id, TargetType.File, file.Id, "keep me");
        Check.Equal(1, w.T.Actions.CountInside(folder.Id));
        var disk = new PlainDisk { Bin = Path.Combine(w.Base, "bin") };
        w.T.Actions.Delete(TargetType.Folder, folder.Id, disk);
        Check.True(!Directory.Exists(w.P("Inputs/Old")));
        Check.True(w.T.Files.File(file.Id).Status == ItemStatus.Missing && w.T.Files.Folder(folder.Id).Status == ItemStatus.Missing);
        w.Scan(); w.Scan();
        Check.Equal("Moved to the Recycle Bin from the app", w.Events(EventKind.FolderMissing).Single().Summary);
        Check.Equal(1, w.Events(EventKind.FileMissing).Count);
        Directory.Move(disk.Last!, w.P("Inputs/Old")); w.Scan();
        Check.True(w.T.Files.File(file.Id).Status == ItemStatus.Present && w.T.Notes.For(TargetType.File, file.Id).Count == 1);
        var no = new PlainDisk { Bin = null };
        Check.Throws(() => w.T.Actions.Delete(TargetType.File, file.Id, no));
        Check.True(System.IO.File.Exists(w.P("Inputs/Old/a.txt")) && no.Done == 0, "no Recycle Bin, no delete");
    }),
    ("T7 A cancelled or failed action changes no records", w =>
    {
        w.Write("Inputs/a.txt", "one"); w.Write("Inputs/b.txt", "two"); w.Scan();
        var disk = new PlainDisk { Cancel = true, Bin = Path.Combine(w.Base, "bin") };
        Check.Throws(() => w.T.Actions.Rename(TargetType.File, w.File("a.txt").Id, "c.txt", disk));
        Check.Throws(() => w.T.Actions.Delete(TargetType.File, w.File("a.txt").Id, disk));
        var paste = w.T.Actions.Paste(w.Id, w.P("Outputs"), new[] { w.P("Inputs/a.txt"), w.P("Inputs/b.txt") }, true, disk);
        Check.True(paste.Pasted.Count == 0 && paste.Problems.Count == 0, "cancel stops quietly");
        Check.True(w.File("a.txt").CurrentPath == w.P("Inputs/a.txt") && w.File("a.txt").Status == ItemStatus.Present);
        Check.True(!w.T.Scans.Scan(w.Id).Retry, "the check is free again");
    }),
    ("T8 A check during a file action waits its turn", w =>
    {
        w.Write("Inputs/a.txt", "one"); w.Scan();
        ScanResult? during = null;
        var disk = new PlainDisk();
        disk.Meanwhile = () => during = w.T.Scans.Scan(w.Id);
        w.T.Actions.Rename(TargetType.File, w.File("a.txt").Id, "b.txt", disk);
        Check.True(during is { Retry: true, Changed: false }, "the check said try again");
        Check.True(!w.T.Scans.Scan(w.Id).Retry && w.Events(EventKind.FileRenamed).Count == 1);
    }),
    ("T9 New files are created blank, recorded once, and never replace one", w =>
    {
        var doc = w.T.Actions.NewFile(w.Id, w.P("Outputs"), "Letter", NewFileKind.Word);
        w.T.Actions.NewFile(w.Id, w.P("Outputs"), "Sheet.xlsx", NewFileKind.Excel);
        w.T.Actions.NewFile(w.Id, w.Root, "Read me", NewFileKind.Text);
        Check.Equal("Letter.docx", doc.FileName);
        Check.True(doc.FolderId == w.Folder("Outputs").Id && new FileInfo(w.P("Read me.txt")).Length == 0);
        w.Scan();
        Check.Equal(3, w.Events(EventKind.FileAdded).Count);
        Check.Throws(() => w.T.Actions.NewFile(w.Id, w.P("Outputs"), "Letter", NewFileKind.Word));
        Check.Throws(() => w.T.Actions.NewFile(w.Id, w.Base, "x", NewFileKind.Text));
        if (Environment.GetEnvironmentVariable("KEEP_BLANKS") is { } keep)
            foreach (var n in new[] { "Outputs/Letter.docx", "Outputs/Sheet.xlsx" }) System.IO.File.Copy(w.P(n), Path.Combine(keep, Path.GetFileName(n)), true);
    }),
    ("R03 Closing stops a running check without changing records", w =>
    {
        w.Write("Inputs/a.txt", "one");
        using var paused = new ManualResetEventSlim();
        w.T.Scans.BeforeApply = _ => { paused.Set(); Thread.Sleep(500); };
        var scan = Task.Run(() => w.Scan());
        Check.True(paused.Wait(5000), "the check started");
        w.T.Scans.CancelAndWait();
        Check.Throws(() => scan.GetAwaiter().GetResult());
        Check.Equal(0, w.T.Files.Files(w.Id).Count);
        w.T.Scans.BeforeApply = null;
        w.Scan();
        Check.Equal(1, w.T.Files.Files(w.Id).Count);
    }),
    ("A03 Rename while closed keeps notes and logs Renamed, Detected at", w =>
    {
        w.Write("Inputs/a.txt", "one"); w.Scan();
        var id = w.File("a.txt").Id;
        w.T.Notes.Add(w.Id, TargetType.File, id, "keep me");
        w.Reopen();
        w.Move("Inputs/a.txt", "Inputs/b.txt"); w.Scan();
        Check.Equal(id, w.File("b.txt").Id);
        Check.Equal("keep me", w.T.Notes.For(TargetType.File, id).Single().Body);
        Check.Equal("Detected at", w.Events(EventKind.FileRenamed).Single().LabelText);
        Check.Equal(0, w.Events(EventKind.FileModified).Count);
    }),
    ("A04 Move on the same drive logs Moved", w =>
    {
        w.Write("Inputs/a.txt", "one"); w.Scan();
        var id = w.File("a.txt").Id;
        w.Move("Inputs/a.txt", "Outputs/a.txt"); w.Scan();
        Check.Equal(id, w.File("a.txt").Id);
        Check.Equal(1, w.Events(EventKind.FileMoved).Count);
        Check.Equal(0, w.Events(EventKind.FileRenamed).Count);
    }),
    ("A05 Delete marks Missing and keeps the record", w =>
    {
        w.Write("Inputs/a.txt", "one"); w.Scan();
        System.IO.File.Delete(w.P("Inputs/a.txt")); w.Scan(); w.Scan();
        Check.Equal(ItemStatus.Missing, w.File("a.txt").Status);
        Check.Equal("Detected at", w.Events(EventKind.FileMissing).Single().LabelText);
    }),
    ("A06 Copy then delete the original asks first", w =>
    {
        w.Write("Inputs/a.txt", "same content"); w.Scan();
        var id = w.File("a.txt").Id;
        System.IO.File.Copy(w.P("Inputs/a.txt"), w.P("Inputs/copy.txt"));
        System.IO.File.Delete(w.P("Inputs/a.txt")); w.Scan(); w.Scan();
        Check.Equal(ItemStatus.Missing, w.File("a.txt").Status);
        Check.Equal(1, w.T.Files.Files(w.Id).Count);
        var prompt = w.T.Matches.Pending(w.Id).Single();
        Check.Equal(1, w.Events(EventKind.MatchPrompted).Count);
        w.T.Matches.Confirm(prompt.Id);
        Check.Equal(id, w.File("copy.txt").Id);
        Check.Equal(ItemStatus.Present, w.File("copy.txt").Status);
        Check.Equal("Recorded at", w.Events(EventKind.MatchConfirmed).Single().LabelText);
        Check.Equal(0, w.T.Matches.Pending(w.Id).Count);
    }),
    ("A06b Rejecting keeps Missing, adds the copy, and does not ask again", w =>
    {
        w.Write("Inputs/a.txt", "same content"); w.Scan();
        var id = w.File("a.txt").Id;
        System.IO.File.Copy(w.P("Inputs/a.txt"), w.P("Inputs/copy.txt"));
        System.IO.File.Delete(w.P("Inputs/a.txt")); w.Scan();
        w.T.Matches.Reject(w.Id, false, id); w.Scan();
        Check.Equal(ItemStatus.Missing, w.File("a.txt").Status);
        Check.True(w.File("copy.txt").Id != id);
        Check.Equal(0, w.T.Matches.Pending(w.Id).Count);
        Check.Equal(1, w.Events(EventKind.MatchRejected).Count);
    }),
    ("A07 Save in place (replace) stays linked, Modified, no note", w =>
    {
        w.Write("Inputs/doc.docx", "v1"); w.Scan();
        var before = w.File("doc.docx");
        w.Write("Inputs/save.tmp", "version two");
        System.IO.File.Move(w.P("Inputs/save.tmp"), w.P("Inputs/doc.docx"), true); w.Scan();
        var after = w.File("doc.docx");
        Check.Equal(before.Id, after.Id);
        Check.True(before.FileId != after.FileId, "file id changed");
        Check.Equal(1, w.Events(EventKind.FileModified).Count);
        Check.Equal(0, w.T.Notes.For(TargetType.File, after.Id).Count);
        Check.Equal(0, w.T.Matches.Pending(w.Id).Count);
    }),
    ("A08 Notes cannot be edited; a correction keeps both", w =>
    {
        var first = w.T.Notes.Add(w.Id, TargetType.Project, w.Id, "VM is old");
        w.T.Notes.Add(w.Id, TargetType.Project, w.Id, "VM is new", first.Id);
        var notes = w.T.Notes.For(TargetType.Project, w.Id);
        Check.Equal(2, notes.Count);
        Check.Equal(first.Id, notes[0].CorrectsNoteId!.Value);
        Check.Throws(() => w.T.Db.Execute("UPDATE Note SET Body='x'"));
        Check.Throws(() => w.T.Db.Execute("DELETE FROM Note"));
        Check.Throws(() => w.T.Db.Execute("UPDATE Event SET Summary='x'"));
        Check.Throws(() => w.T.Db.Execute("DELETE FROM Event"));
        Check.Throws(() => w.T.Db.Execute("DELETE FROM Folder"));
    }),
    ("A09 App actions never change timestamps of user files and folders", w =>
    {
        w.Write("Inputs/a.txt", "one"); w.Write("Emails/m.msg", "mail"); Directory.CreateDirectory(w.P("Outputs/sub"));
        string[] watched = { "Inputs", "Inputs/a.txt", "Emails/m.msg", "Outputs", "Outputs/sub" };
        var before = watched.Select(w.Stamp).ToList();
        Thread.Sleep(30);
        w.Scan();
        w.T.Notes.Add(w.Id, TargetType.File, w.File("a.txt").Id, "note");
        var mail = w.T.Emails.List(w.Id).Single();
        w.T.Emails.SetDetails(mail.Id, EmailDirection.Received, new DateOnly(2026, 12, 2), null, null);
        BackupService.Backup(w.T);
        w.Scan();
        w.T.Projects.Remove(w.Id);
        Check.True(before.SequenceEqual(watched.Select(w.Stamp)), "timestamps changed");
    }),
    ("A10 Ambiguous match links nothing until answered", w =>
    {
        w.Write("Inputs/a.txt", "dup"); w.Scan();
        var id = w.File("a.txt").Id;
        System.IO.File.Copy(w.P("Inputs/a.txt"), w.P("Inputs/b.txt"));
        System.IO.File.Copy(w.P("Inputs/a.txt"), w.P("Inputs/c.txt"));
        System.IO.File.Delete(w.P("Inputs/a.txt")); w.Scan(); w.Scan();
        Check.Equal(2, w.T.Matches.Pending(w.Id).Count);
        Check.Equal(1, w.T.Files.Files(w.Id).Count);
        w.T.Matches.Confirm(w.T.Matches.Pending(w.Id).First(p => p.CandidatePath.EndsWith("c.txt")).Id);
        Check.Equal(id, w.File("c.txt").Id);
        Check.True(w.File("b.txt").Id != id);
    }),
    ("A11 Labels are correct and nothing says 'happened at'", w =>
    {
        w.Write("Inputs/a.txt", "one"); w.Scan();
        w.T.Notes.Add(w.Id, TargetType.Project, w.Id, "n");
        w.T.Dates.Add(w.Id, "Inputs received", new DateOnly(2026, 11, 30));
        var all = w.T.Timeline.List(w.Id);
        Check.True(all.All(e => !(e.Summary + e.LabelText + e.Details).Contains("happened at", StringComparison.OrdinalIgnoreCase)));
        Check.True(all.Where(e => e.Kind is EventKind.FileAdded).All(e => e.LabelText == "Detected at"));
        Check.True(all.Where(e => e.Kind is EventKind.NoteAdded or EventKind.ProjectCreated).All(e => e.LabelText == "Recorded at"));
        var entered = all.Single(e => e.Kind == EventKind.DateEntered);
        Check.Equal("Entered date", entered.LabelText);
        Check.Equal("30 Nov 2026", entered.TimeText);
    }),
    ("A12 Saved email appears; direction, date and note can be set", w =>
    {
        w.Write("Emails/Query on IO list.msg", "x"); w.Write("Inputs/not-mail-folder.msg", "y"); w.Scan();
        var mail = w.T.Emails.List(w.Id).Single();
        Check.Equal("Query on IO list", mail.Title);
        Check.True(mail.Direction is null && mail.MessageDate is null);
        w.T.Emails.SetDetails(mail.Id, EmailDirection.Received, new DateOnly(2026, 12, 2), null, null);
        w.T.Notes.Add(w.Id, TargetType.Email, mail.Id, "client asks for revision");
        mail = w.T.Emails.List(w.Id).Single();
        Check.Equal(EmailDirection.Received, mail.Direction!.Value);
        Check.Equal(1, w.Events(EventKind.EmailAdded).Count);
    }),
    ("A13 Removing a project deletes nothing on disk", w =>
    {
        w.Write("Inputs/a.txt", "one"); w.Scan();
        w.T.Projects.Remove(w.Id);
        Check.True(System.IO.File.Exists(w.P("Inputs/a.txt")));
        Check.Equal(0, w.T.Projects.List().Count);
    }),
    ("E1 A copy with the original present is simply Added", w =>
    {
        w.Write("Inputs/a.txt", "one"); w.Scan();
        System.IO.File.Copy(w.P("Inputs/a.txt"), w.P("Inputs/b.txt")); w.Scan();
        Check.Equal(2, w.T.Files.Files(w.Id).Count);
        Check.Equal(0, w.T.Matches.Pending(w.Id).Count);
    }),
    ("E2 Edit in place logs Modified", w =>
    {
        w.Write("Inputs/a.txt", "one"); w.Scan();
        w.Write("Inputs/a.txt", "one and more"); w.Scan(); w.Scan();
        Check.Equal(1, w.Events(EventKind.FileModified).Count);
    }),
    ("E3 Renamed and edited while closed logs both", w =>
    {
        w.Write("Inputs/a.txt", "one"); w.Scan();
        w.Move("Inputs/a.txt", "Inputs/z.txt"); w.Write("Inputs/z.txt", "changed text"); w.Scan();
        Check.Equal(1, w.Events(EventKind.FileRenamed).Count);
        Check.Equal(1, w.Events(EventKind.FileModified).Count);
    }),
    ("E4 Renamed with a new file under the old name asks before notes move", w =>
    {
        w.Write("Inputs/A.docx", "original"); w.Scan();
        var id = w.File("A.docx").Id;
        w.T.Notes.Add(w.Id, TargetType.File, id, "belongs to original");
        w.Move("Inputs/A.docx", "Inputs/A_old.docx"); w.Write("Inputs/A.docx", "brand new file"); w.Scan(); w.Scan();
        var pending = w.T.Matches.Pending(w.Id);
        Check.Equal(2, pending.Count);
        Check.Equal(1, w.T.Files.Files(w.Id).Count);
        w.T.Matches.Confirm(pending.Single(p => p.CandidatePath.EndsWith("A_old.docx")).Id);
        Check.Equal(id, w.File("A_old.docx").Id);
        Check.True(w.File("A.docx").Id != id);
        Check.Equal(0, w.T.Matches.Pending(w.Id).Count);
    }),
    ("E5 Two files swapping names follow their file IDs without questions", w =>
    {
        w.Write("Inputs/a.txt", "aaa"); w.Write("Inputs/b.txt", "bbbbbb"); w.Scan();
        var a = w.File("a.txt").Id; var b = w.File("b.txt").Id;
        w.Move("Inputs/a.txt", "Inputs/x"); w.Move("Inputs/b.txt", "Inputs/a.txt"); w.Move("Inputs/x", "Inputs/b.txt"); w.Scan();
        Check.Equal(a, w.File("b.txt").Id);
        Check.Equal(b, w.File("a.txt").Id);
        Check.Equal(0, w.T.Matches.Pending(w.Id).Count);
    }),
    ("E6 Renaming a folder keeps folder and file records and notes", w =>
    {
        Directory.CreateDirectory(w.P("Inputs/Site")); w.Write("Inputs/Site/a.txt", "one"); w.Scan();
        var folder = w.T.Files.Folders(w.Id).Single(f => f.Name == "Site").Id;
        var file = w.File("a.txt").Id;
        Directory.Move(w.P("Inputs/Site"), w.P("Inputs/Plant")); w.Scan();
        Check.Equal(folder, w.T.Files.Folders(w.Id).Single(f => f.Name == "Plant").Id);
        Check.Equal(file, w.File("a.txt").Id);
        Check.Equal(1, w.Events(EventKind.FolderRenamed).Count);
        Check.Equal(1, w.Events(EventKind.FileMoved).Count);
    }),
    ("E7 Ignored names are not tracked", w =>
    {
        foreach (var n in new[] { "~$a.docx", "x.tmp", "Thumbs.db", "desktop.ini" }) w.Write("Inputs/" + n, "z");
        w.Scan();
        Check.Equal(0, w.T.Files.Files(w.Id).Count);
    }),
    ("E8 A locked file is skipped with a warning and picked up later", w =>
    {
        w.Write("Inputs/locked.txt", "secret");
        using (new FileStream(w.P("Inputs/locked.txt"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var r = w.T.Scans.Scan(w.Id); w.Scan();
            Check.True(r.Retry);
            Check.Equal(0, w.T.Files.Files(w.Id).Count);
            Check.Equal(1, w.Events(EventKind.ScanWarning).Count);
        }
        w.Scan();
        Check.Equal(1, w.T.Files.Files(w.Id).Count);
    }),
    ("E9 Missing project folder changes nothing, and can be located again", w =>
    {
        w.Write("Inputs/a.txt", "one"); w.Scan();
        var id = w.File("a.txt").Id;
        var elsewhere = w.Root + "-moved";
        Directory.Move(w.Root, elsewhere);
        Check.True(w.T.Scans.Scan(w.Id).RootMissing);
        Check.Equal(ItemStatus.Present, w.File("a.txt").Status);
        w.T.Projects.LocateRoot(w.Id, elsewhere); w.Scan();
        Check.Equal(id, w.File("a.txt").Id);
        Check.Equal(0, w.Events(EventKind.FileMissing).Count + w.Events(EventKind.FileMoved).Count + w.Events(EventKind.FileAdded).Count - 1);
    }),
    ("E10 A deleted file that is moved back is found again", w =>
    {
        w.Write("Inputs/a.txt", "one"); w.Scan();
        var id = w.File("a.txt").Id;
        var outside = Path.Combine(w.Base, "bin.txt");
        System.IO.File.Move(w.P("Inputs/a.txt"), outside); w.Scan();
        System.IO.File.Move(outside, w.P("Inputs/a.txt")); w.Scan();
        Check.Equal(id, w.File("a.txt").Id);
        Check.Equal(ItemStatus.Present, w.File("a.txt").Status);
        Check.Equal(1, w.Events(EventKind.FileFound).Count);
    }),
    ("E11 A check records new and changed files without reading them; fingerprints follow, and copies are still recognised", w =>
    {
        w.Write("Inputs/a.txt", "first contents");
        w.T.Scans.Scan(w.Id, false);
        Check.True(w.File("a.txt").Sha256 is null);
        w.T.Scans.Fingerprint(w.Id);
        var first = w.File("a.txt").Sha256;
        Check.True(first is not null);
        System.IO.File.AppendAllText(w.P("Inputs/a.txt"), " and more");
        System.IO.File.SetLastWriteTimeUtc(w.P("Inputs/a.txt"), DateTime.UtcNow.AddMinutes(-5));
        w.T.Scans.Scan(w.Id, false);
        Check.True(w.File("a.txt").Sha256 is null);
        Check.Equal(1, w.Events(EventKind.FileModified).Count);
        w.T.Scans.Fingerprint(w.Id);
        Check.True(w.File("a.txt").Sha256 is { } second && second != first);
        // The fingerprint still finds a file that was copied and deleted (its Windows file ID changed).
        var id = w.File("a.txt").Id;
        System.IO.File.Copy(w.P("Inputs/a.txt"), w.P("Inputs/b.txt"));
        System.IO.File.Delete(w.P("Inputs/a.txt"));
        w.Scan();
        Check.Equal(1, w.T.Matches.Pending(w.Id).Count);
        Check.Equal(id, w.T.Matches.Pending(w.Id).Single().MissingId);
    }),
    ("E12 Fingerprints are filled in on a background thread after the check, which does not wait for them", w =>
    {
        for (var i = 0; i < 5; i++) w.Write($"Inputs/f{i}.txt", "file " + i);
        w.T.Scans.Scan(w.Id, false);
        Check.Eventually(() => w.T.Files.Files(w.Id).All(f => f.Sha256 is not null));
        Check.Equal(5, w.T.Files.Files(w.Id).Count);
        Check.Equal(0, w.Events(EventKind.FileModified).Count);
    }),
    ("D9 Reading a folder in one go gives the same details as reading each item", w =>
    {
        Directory.CreateDirectory(w.P("Inputs/Deep"));
        w.Write("Inputs/a.txt", "one"); w.Write("Inputs/Deep/b.txt", "two two"); w.Write("Outputs/c.pdf", "");
        var snapshot = DiskReader.Scan(w.Root);
        Check.True(snapshot.Items.Count >= 5);
        var wrong = new List<string>();
        foreach (var d in snapshot.Items)
        {
            var one = DiskReader.Read(d.Path)!;
            void Same<T>(string what, T a, T b) { if (!EqualityComparer<T>.Default.Equals(a, b)) wrong.Add($"{d.Path} {what}: {a} / {b}"); }
            Same("ID", one.Identity, d.Identity);
            Same("folder", one.IsFolder, d.IsFolder);
            Same("size", one.Size, d.Size);
            Same("created", one.CreatedUtc.Ticks, d.CreatedUtc.Ticks);
            Same("cloud", one.CloudOnly, d.CloudOnly);
            // A folder's own date is not used. Windows may keep an older one in the folder above it.
            if (!d.IsFolder) Same("modified", one.ModifiedUtc.Ticks, d.ModifiedUtc.Ticks);
        }
        Check.True(wrong.Count == 0, string.Join("\n", wrong));
    }),
    ("C1 The fast copy copies many files at once, keeps their dates, never writes over anything and leaves a file in use to Windows", w =>
    {
        var source = Path.Combine(w.Base, "Drawings");
        for (var d = 0; d < 3; d++)
        {
            Directory.CreateDirectory(Path.Combine(source, $"Area {d}"));
            for (var f = 0; f < 40; f++) System.IO.File.WriteAllText(Path.Combine(source, $"Area {d}", $"Sheet {f}.pdf"), $"sheet {d} {f}");
        }
        Directory.CreateDirectory(Path.Combine(source, "Empty"));
        var old = new DateTime(2025, 3, 4, 5, 6, 7, DateTimeKind.Utc);
        System.IO.File.SetLastWriteTimeUtc(Path.Combine(source, "Area 0", "Sheet 0.pdf"), old);
        Check.True(FastCopy.Suits(Path.Combine(source, "Area 1")) is not null);
        Directory.CreateDirectory(Path.Combine(w.Base, "Few"));
        System.IO.File.WriteAllText(Path.Combine(w.Base, "Few", "a.txt"), "a");
        Check.True(FastCopy.Suits(Path.Combine(w.Base, "Few")) is null); // few files: Windows' copy is quick enough
        var plan = FastCopy.Suits(source)!;
        Check.Equal(120, plan.Files.Count);
        var target = Path.Combine(w.Base, "Copy");
        FastCopy.Result result;
        using (new FileStream(Path.Combine(source, "Area 2", "Sheet 5.pdf"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            result = FastCopy.Copy(plan, target);
        Check.Equal(1, result.Retry.Count);
        Check.True(result.Retry[0].Target.EndsWith("Sheet 5.pdf"));
        Check.True(!System.IO.File.Exists(result.Retry[0].Target));
        Check.Equal(119, Directory.GetFiles(target, "*", SearchOption.AllDirectories).Length);
        Check.True(Directory.Exists(Path.Combine(target, "Empty")));
        Check.Equal("sheet 1 7", System.IO.File.ReadAllText(Path.Combine(target, "Area 1", "Sheet 7.pdf")));
        Check.Equal(old, System.IO.File.GetLastWriteTimeUtc(Path.Combine(target, "Area 0", "Sheet 0.pdf")));
        Check.Equal(old, System.IO.File.GetLastWriteTimeUtc(Path.Combine(source, "Area 0", "Sheet 0.pdf")));
        Check.Throws(() => FastCopy.Copy(plan, target)); // never into something that is there
    }),
    ("M1 Sections come from subfolders, replies form a timeline", w =>
    {
        var io = w.T.Emails.AddSection(w.Id, "Hardware");
        Check.True(Directory.Exists(w.P("Emails/Hardware")));
        w.Write("Emails/Hardware/Query.msg", "1"); w.Write("Emails/Hardware/Reply.msg", "22"); w.Write("Emails/Other.eml", "333"); w.Scan();
        Email M(string t) => w.T.Emails.List(w.Id).Single(e => e.Title == t);
        Check.Equal("Hardware", M("Query").SectionName);
        Check.Equal("No section", M("Other").SectionName);
        w.T.Emails.SetDetails(M("Query").Id, EmailDirection.Received, new DateOnly(2026, 12, 2), null, null);
        w.T.Emails.SetDetails(M("Reply").Id, EmailDirection.Sent, new DateOnly(2026, 12, 3), null, M("Query").Id);
        var thread = w.T.Emails.Threads(w.Id, io.Id).Single();
        Check.Equal("Reply", thread.Replies.Single().Email.Title);
        Check.Throws(() => w.T.Emails.SetDetails(M("Query").Id, EmailDirection.Received, new DateOnly(2026, 12, 2), null, M("Reply").Id));
        w.T.Emails.SetDetails(M("Other").Id, EmailDirection.Sent, new DateOnly(2026, 12, 4), io.Id, null);
        Check.Equal("Hardware", M("Other").SectionName);
        Check.True(System.IO.File.Exists(w.P("Emails/Other.eml")), "app must not move mail");
    }),
    ("M4 A mail in a section or folder named Sent, Inbox or Received is offered as that; sections have colours", w =>
    {
        var sent = w.T.Emails.AddSection(w.Id, "Sent");
        var other = w.T.Emails.AddSection(w.Id, "Supplier", "Teal");
        Check.True(sent.Colour != other.Colour && other.Colour == "Teal");
        Check.Throws(() => w.T.Emails.AddSection(w.Id, "Site", "Neon"));
        Directory.CreateDirectory(w.P("Emails/Recived"));
        Directory.CreateDirectory(w.P("Emails/Supplier/Inbox"));
        w.Write("Emails/Sent/A.eml", "1"); w.Write("Emails/Recived/B.eml", "22"); w.Write("Emails/Supplier/C.eml", "333");
        w.Write("Emails/Supplier/Inbox/D.eml", "4444"); w.Scan();
        Email M(string t) => w.T.Emails.List(w.Id).Single(e => e.Title == t);
        Check.Equal(EmailDirection.Sent, w.T.Emails.SuggestDirection(M("A")));
        Check.Equal(EmailDirection.Received, w.T.Emails.SuggestDirection(M("B")));
        Check.Equal(EmailDirection.Received, w.T.Emails.SuggestDirection(M("D")));
        Check.True(w.T.Emails.SuggestDirection(M("C")) is null);
        Check.Equal(EmailDirection.Sent, w.T.Emails.SuggestDirection(M("C"), sent.Id)); // when the user picks the section Sent
        Check.True(M("A").Direction is null, "only offered, never saved by itself");
        w.T.Emails.SetSectionColour(sent.Id, "Pink");
        Check.Equal("Pink", w.T.Emails.Sections(w.Id).Single(x => x.Id == sent.Id).Colour);
    }),
    ("E2 Mail details are read from .eml and .msg files; the subject becomes the title", w =>
    {
        var eml = "From: =?utf-8?B?SsO8cmdlbiBNw7xsbGVy?= <jurgen@example.com>\r\nTo: Me <me@example.com>,\r\n Other <o@example.com>\r\n" +
                  "Subject: =?utf-8?Q?Cable_schedule_=E2=80=93_rev_B?=\r\nDate: Tue, 8 Dec 2026 14:05:00 +0100 (CET)\r\n\r\nBody text";
        System.IO.File.WriteAllText(w.P("Emails/query.eml"), eml);
        var e = MailReader.Read(w.P("Emails/query.eml"));
        Check.Equal("Cable schedule \u2013 rev B", e.Subject);
        Check.Equal("J\u00fcrgen M\u00fcller <jurgen@example.com>", e.From);
        Check.Equal("Me <me@example.com>, Other <o@example.com>", e.To);
        Check.Equal(new DateTimeOffset(2026, 12, 8, 13, 5, 0, TimeSpan.Zero), e.Date!.Value.ToUniversalTime());
        Check.Equal(new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero), MailReader.ParseDate("1 Dec 2026 09:00:00 GMT")!.Value);

        var sent = new DateTime(2026, 12, 9, 8, 30, 0, DateTimeKind.Utc);
        var props = new byte[48];
        BitConverter.GetBytes(0x00390040u).CopyTo(props, 32); // the time a mail was sent
        BitConverter.GetBytes(sent.ToFileTimeUtc()).CopyTo(props, 40);
        byte[] U(string text) => System.Text.Encoding.Unicode.GetBytes(text);
        System.IO.File.WriteAllBytes(w.P("Emails/reply.msg"), Fake.Msg(new()
        {
            ["__substg1.0_0037001F"] = U("RE: Cable schedule"), ["__substg1.0_0C1A001F"] = U("Prajwal"),
            ["__substg1.0_5D01001F"] = U("me@example.com"), ["__substg1.0_0E04001F"] = U("J\u00fcrgen M\u00fcller"),
            ["__properties_version1.0"] = props,
            ["__substg1.0_1000001F"] = U(new string('b', 5000)) // a long body, kept outside the small-stream area
        }));
        var m = MailReader.Read(w.P("Emails/reply.msg"));
        Check.Equal("RE: Cable schedule", m.Subject);
        Check.Equal("Prajwal <me@example.com>", m.From);
        Check.Equal("J\u00fcrgen M\u00fcller", m.To);
        Check.Equal(sent, m.Date!.Value.UtcDateTime);
        System.IO.File.WriteAllText(w.P("Emails/broken.msg"), "not a mail");
        Check.Throws(() => MailReader.Read(w.P("Emails/broken.msg")));

        w.Scan();
        var reply = w.T.Emails.List(w.Id).Single(x => x.FileTitle == "reply");
        Check.Equal("reply", reply.Title);
        w.T.Emails.SetDetails(reply.Id, EmailDirection.Sent, new DateOnly(2026, 12, 9), null, null, m.Subject, m.From, m.To);
        reply = w.T.Emails.List(w.Id).Single(x => x.Id == reply.Id);
        Check.True(reply.Title == "RE: Cable schedule" && reply.Sender == m.From && reply.Recipients == m.To, "details saved");
        Check.True(w.T.Emails.OwnAddresses().SetEquals(new[] { "me@example.com" }), "a Sent mail's sender is the user's own address");
        w.Reopen();
        Check.Equal("RE: Cable schedule", w.T.Emails.List(w.Id).Single(x => x.Id == reply.Id).Title);
        Check.True(System.IO.File.Exists(w.P("Emails/reply.msg")), "the mail is not moved");
    }),
    ("E3 Add mail copies a file into the project and never writes over one", w =>
    {
        var outside = Path.Combine(w.Base, "desktop");
        Directory.CreateDirectory(outside);
        System.IO.File.WriteAllText(Path.Combine(outside, "a.msg"), "one");
        var first = w.T.Actions.CopyIn(w.Id, w.P("Emails"), Path.Combine(outside, "a.msg"));
        var second = w.T.Actions.CopyIn(w.Id, w.P("Emails"), Path.Combine(outside, "a.msg"));
        Check.True(PathUtil.Same(first, w.P("Emails/a.msg")) && PathUtil.Same(second, w.P("Emails/a - Copy.msg")), second);
        Check.True(System.IO.File.Exists(Path.Combine(outside, "a.msg")), "the original stays");
        Check.Throws(() => w.T.Actions.CopyIn(w.Id, outside, first));
        w.Scan();
        Check.Equal(2, w.T.Emails.List(w.Id).Count);
    }),
    ("T1 Tasks: schedule order, overdue, edits logged with old and new", w =>
    {
        var later = w.T.Tasks.Create(w.Id, "later", "", new DateOnly(2027, 1, 1), WorkStatus.NotStarted, null);
        var soon = w.T.Tasks.Create(w.Id, "soon", "", new DateOnly(2026, 1, 1), WorkStatus.NotStarted, null);
        w.T.Tasks.Create(w.Id, "undated", "", null, WorkStatus.NotStarted, null);
        Check.Equal("soon,later,undated", string.Join(",", w.T.Tasks.List(w.Id).Select(t => t.Title)));
        Check.True(soon.IsOverdueOn(new DateOnly(2026, 12, 4)) && !later.IsOverdueOn(new DateOnly(2026, 12, 4)));
        w.T.Tasks.Update(soon.Id, "soon", "", soon.DueDate, WorkStatus.Done, null, Array.Empty<long>());
        Check.True(w.Events(EventKind.TaskEdited).Single().Details.Contains("Not started -> Done"));
        Check.Equal(1, w.Events(EventKind.TaskCompleted).Count);
    }),
    ("P1 Progress grows with tasks inside milestones", w =>
    {
        var design = w.T.Milestones.Add(w.Id, "Design", 40, null);
        var test = w.T.Milestones.Add(w.Id, "Testing", 60, null);
        for (var i = 0; i < 4; i++) w.T.Tasks.Create(w.Id, "d" + i, "", null, i < 3 ? WorkStatus.Done : WorkStatus.NotStarted, design.Id);
        Check.Near(30, w.T.Milestones.Progress(w.Id).Percent);
        w.T.Milestones.Update(test.Id, "Testing", 60, null, new DateOnly(2026, 12, 4));
        Check.Near(90, w.T.Milestones.Progress(w.Id).Percent);
        Check.Throws(() => w.T.Milestones.Add(w.Id, "too much", 1, null));
    }),
    ("P2 Without milestones progress is tasks done", w =>
    {
        w.T.Tasks.Create(w.Id, "a", "", null, WorkStatus.Done, null);
        w.T.Tasks.Create(w.Id, "b", "", null, WorkStatus.NotStarted, null);
        Check.Near(50, w.T.Milestones.Progress(w.Id).Percent);
    }),
    ("P3 A cancelled task stays in the records but does not count; the task list groups by what is due first", w =>
    {
        var today = new DateOnly(2026, 12, 10);
        var a = w.T.Tasks.Create(w.Id, "a", "", today.AddDays(-2), WorkStatus.NotStarted, null);
        var b = w.T.Tasks.Create(w.Id, "b", "", today, WorkStatus.Done, null);
        var c = w.T.Tasks.Create(w.Id, "c", "", today.AddDays(5), WorkStatus.NotStarted, null);
        Check.Near(100.0 / 3, w.T.Milestones.Progress(w.Id, today).Percent);
        w.T.Tasks.SetStatus(c.Id, WorkStatus.Cancelled);
        Check.Near(50, w.T.Milestones.Progress(w.Id, today).Percent);
        Check.Equal(3, w.T.Tasks.List(w.Id).Count);
        Check.True(w.Events(EventKind.TaskEdited).Single().Details.Contains("Not started -> Cancelled"));
        Check.True(!w.T.Tasks.Get(c.Id).IsOverdueOn(today.AddDays(30)), "a cancelled task is never overdue");
        Check.Equal("Overdue,Done,Cancelled", string.Join(",", new[] { a, b, c }.Select(t => TaskService.GroupOf(w.T.Tasks.Get(t.Id), today))));
        Check.Equal("2 days late", TaskService.When(a, today));
        Check.Equal("Due today", TaskService.When(a, today.AddDays(-2)));
        Check.Equal("In 5 days", TaskService.When(c, today));
        Check.Equal("Next 7 days", TaskService.GroupOf(c, today));
        Check.Equal("Later", TaskService.GroupOf(c, today.AddDays(-30)));
    }),
    ("P4 Progress compares with what was planned by today; milestones say where they stand", w =>
    {
        var today = new DateOnly(2026, 12, 10);
        var design = w.T.Milestones.Add(w.Id, "Design", 40, today.AddDays(-1));
        var build = w.T.Milestones.Add(w.Id, "Build", 60, today.AddDays(30));
        w.T.Tasks.Create(w.Id, "d1", "", null, WorkStatus.Done, design.Id);
        w.T.Tasks.Create(w.Id, "d2", "", null, WorkStatus.NotStarted, design.Id);
        var p = w.T.Milestones.Progress(w.Id, today);
        Check.Near(40, p.Planned!.Value);
        Check.Near(20, p.Percent);
        Check.Near(20, p.Behind);
        Check.Equal("Late", MilestoneService.State(p.Milestones.Single(m => m.Milestone.Id == design.Id), today));
        Check.Equal("Not started", MilestoneService.State(p.Milestones.Single(m => m.Milestone.Id == build.Id), today));
        Check.Equal("Due soon", MilestoneService.State(p.Milestones.Single(m => m.Milestone.Id == build.Id), today.AddDays(20)));
        w.T.Milestones.Update(design.Id, "Design", 40, design.TargetDate, today);
        p = w.T.Milestones.Progress(w.Id, today);
        Check.Equal("Reached", MilestoneService.State(p.Milestones.Single(m => m.Milestone.Id == design.Id), today));
        Check.Near(0, p.Behind);
        w.T.Milestones.Update(build.Id, "Build", 60, null, null);
        w.T.Milestones.Update(design.Id, "Design", 40, null, today);
        Check.True(w.T.Milestones.Progress(w.Id, today).Planned is null, "no target dates, no plan");
    }),
    ("O1 The overview counts tasks, mails and files and lists what needs attention, most urgent first", w =>
    {
        var today = new DateOnly(2026, 12, 10);
        var late = w.T.Tasks.Create(w.Id, "Send drawings", "", today.AddDays(-3), WorkStatus.InProgress, null);
        w.T.Tasks.Create(w.Id, "Check glands", "", today.AddDays(2), WorkStatus.NotStarted, null);
        w.T.Tasks.Create(w.Id, "Far away", "", today.AddDays(40), WorkStatus.NotStarted, null);
        w.T.Tasks.Create(w.Id, "Finished", "", today.AddDays(-9), WorkStatus.Done, null);
        var m = w.T.Milestones.Add(w.Id, "Approval", 30, today.AddDays(-1));
        var ready = w.T.Milestones.Add(w.Id, "Ready one", 20, today.AddDays(60));
        w.T.Tasks.Create(w.Id, "r", "", null, WorkStatus.Done, ready.Id);
        var s = w.T.Summaries.Summary(w.Id, today);
        Check.Equal(3, s.OpenTasks);
        Check.Equal(1, s.OverdueTasks);
        Check.Equal(1, s.DueThisWeek);
        Check.Equal(2, s.DoneTasks);
        Check.Equal(m.Id, s.NextMilestone!.Milestone.Id);
        Check.Equal("Send drawings|Approval|Check glands|Ready one", string.Join("|", s.Attention.Select(a => a.What)));
        Check.Equal(late.Id, s.Attention[0].Id);
        Check.True(s.Attention.All(a => a.What != "Far away" && a.What != "Finished"));
    }),
    ("O2 With all projects, the overview lists what needs attention everywhere, general tasks included", w =>
    {
        var today = new DateOnly(2026, 12, 10);
        w.T.Tasks.Create(w.Id, "Send drawings", "", today.AddDays(-3), WorkStatus.InProgress, null);
        w.T.Tasks.Create(null, "Renew licence", "", today.AddDays(-1), WorkStatus.Waiting, null);
        w.T.Tasks.Create(null, "Someday", "", null, WorkStatus.NotStarted, null);
        var all = w.T.Summaries.All(today);
        Check.Equal("Demo", all.Projects.Single().Project.Name);
        Check.Equal(3, all.OpenTasks);
        Check.Equal(2, all.OverdueTasks);
        Check.Equal(2, all.OpenGeneralTasks);
        Check.Equal("Send drawings (Demo)|Renew licence (General)", string.Join("|", all.Attention.Select(a => $"{a.What} ({a.ProjectName})")));
        Check.True(all.Attention[1].ProjectId is null, "a general task has no project");
    }),
    ("K1 A task can be deleted: the deletion is on the timeline and its logged time stays", w =>
    {
        var t = w.T.Tasks.Create(w.Id, "Check gland sizes", "Cable glands of panel 2", new DateOnly(2026, 12, 20), WorkStatus.InProgress, null, group: "Site");
        w.T.Notes.Add(w.Id, TargetType.Task, t.Id, "asked the vendor");
        w.T.Time.Log(t.Id, null, "", new DateOnly(2026, 12, 10), 90);
        w.T.Tasks.Delete(t.Id);
        Check.True(!w.T.Tasks.Exists(t.Id), "the task is gone");
        Check.Throws(() => w.T.Tasks.Get(t.Id));
        var deleted = w.Events(EventKind.TaskDeleted).Single();
        Check.Equal("Check gland sizes", deleted.ItemName);
        Check.True(deleted.Details.Contains("Status: In progress") && deleted.Details.Contains("Group: Site")
            && deleted.Details.Contains("1 h 30 min (kept in the time log)") && deleted.Details.Contains("Cable glands of panel 2"), deleted.Details);
        var entry = w.T.Time.Entries(w.Id, new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31)).Single();
        Check.True(entry.TaskId is null && entry.TaskTitle == "Check gland sizes" && entry.Minutes == 90, "the time stays with its title");
        Check.Equal(1, w.T.Notes.For(TargetType.Task, t.Id).Count);
        Check.Equal(1, w.Events(EventKind.TaskCreated).Count);
    }),
    ("K2 Waiting and on hold are open statuses; general tasks belong to no project and have no milestones", w =>
    {
        var today = new DateOnly(2026, 12, 10);
        var g = w.T.Tasks.Create(null, "Renew licence", "", today.AddDays(-1), WorkStatus.NotStarted, null, group: "Admin", important: true);
        var p = w.T.Tasks.Create(w.Id, "Send drawings", "", null, WorkStatus.NotStarted, null);
        w.T.Tasks.SetStatus(g.Id, WorkStatus.Waiting);
        g = w.T.Tasks.Get(g.Id);
        Check.True(g.IsOpen && g.IsOverdueOn(today) && g.Important && g.ProjectId is null, "waiting is open");
        w.T.Tasks.SetStatus(g.Id, WorkStatus.OnHold);
        Check.True(w.T.Tasks.Get(g.Id).IsOpen, "on hold is open");
        Check.Equal("Renew licence", w.T.Tasks.General().Single().Title);
        Check.Equal(2, w.T.Tasks.All().Count);
        Check.Equal(1, w.T.Tasks.List(w.Id).Count);
        Check.Equal("Admin", string.Join(",", w.T.Tasks.GroupNames(null)));
        Check.Equal(0, w.T.Tasks.GroupNames(w.Id).Count);
        var m = w.T.Milestones.Add(w.Id, "Design", 40, null);
        Check.Throws(() => w.T.Tasks.SetMilestone(g.Id, m.Id));
        w.T.Tasks.SetMilestone(p.Id, m.Id);
        var edits = w.T.Timeline.List(null, kind: EventKind.TaskEdited);
        Check.Equal(2, edits.Count);
        Check.True(edits.Any(e => e.Details.Contains("Status: Waiting on others -> On hold")), "the status change is logged");
        Check.Equal(0, w.Events(EventKind.TaskEdited).Count(e => e.ItemName == "Renew licence"));
        Check.True(w.T.Timeline.List(null, everything: true).Count > w.T.Timeline.List(null).Count, "everything has both");
        Check.True(Enum.GetValues<WorkStatus>().Except(TaskService.Offered).SequenceEqual(new[] { WorkStatus.Cancelled }), "cancel is no longer offered");
    }),
    ("K3 The timer runs on one task at a time, sets it in progress and stops when the task is done", w =>
    {
        var a = w.T.Tasks.Create(w.Id, "Draw panel", "", null, WorkStatus.NotStarted, null);
        var b = w.T.Tasks.Create(null, "Timesheet", "", null, WorkStatus.NotStarted, null);
        var start = DateTime.UtcNow.AddHours(-2);
        w.T.Time.Start(a.Id, start);
        Check.Equal(WorkStatus.InProgress, w.T.Tasks.Get(a.Id).Status);
        Check.True(w.T.Tasks.Get(a.Id).StartedUtc is not null, "when it was started is kept");
        Check.Equal(1, w.Events(EventKind.TaskStarted).Count);
        Check.Equal(a.Id, w.T.Time.Running()!.TaskId);
        w.T.Time.Start(b.Id, start.AddMinutes(30));
        Check.Equal(30, w.T.Time.OfTask(a.Id).Single().Minutes);
        Check.Equal(b.Id, w.T.Time.Running()!.TaskId);
        Check.True(w.T.Time.Running()!.ProjectId is null, "a general task's time has no project");
        w.T.Tasks.SetStatus(b.Id, WorkStatus.Done);
        Check.True(w.T.Time.Running() is null, "done stops the timer");
        var logged = w.T.Time.OfTask(b.Id).Single().Minutes!.Value;
        Check.True(logged >= 89 && logged <= 91, $"about 90 minutes, got {logged}");
        Check.True(w.T.Tasks.Get(b.Id).CompletedUtc is not null, "when it was finished is kept");
        Check.Throws(() => w.T.Time.Start(b.Id));
        w.T.Time.Start(a.Id);
        Check.True(w.T.Time.Stop() is null, "less than a minute is not logged");
        Check.Equal(1, w.T.Time.OfTask(a.Id).Count);
        Check.Equal(1, w.Events(EventKind.TimeLogged).Count);
        Check.Equal(1, w.T.Timeline.List(null, kind: EventKind.TimeLogged).Count);
        Check.Throws(() => w.T.Time.Log(a.Id, null, "", new DateOnly(2026, 12, 10), 0));
        Check.Throws(() => w.T.Time.Log(null, null, "", new DateOnly(2026, 12, 10), 30));
        Check.Throws(() => w.T.Time.Log(null, null, "Too long", new DateOnly(2026, 12, 10), 25 * 60));
        var hand = w.T.Time.Log(null, w.Id, "Site meeting", new DateOnly(2026, 12, 10), 45, "with the client");
        w.T.Time.Delete(hand.Id);
        Check.True(w.Events(EventKind.TimeDeleted).Single().Summary.Contains("45 min"), "the deletion is on the timeline");
    }),
    ("K4 Time adds up by task and period; the capacity counts working days", w =>
    {
        var monday = new DateOnly(2026, 12, 14);
        var a = w.T.Tasks.Create(w.Id, "Draw panel", "", null, WorkStatus.NotStarted, null);
        w.T.Time.Log(a.Id, null, "", monday, 120);
        w.T.Time.Log(a.Id, null, "", monday.AddDays(2), 60);
        w.T.Time.Log(null, w.Id, "Site meeting", monday.AddDays(1), 45);
        w.T.Time.Log(null, null, "Admin", monday.AddDays(3), 30);
        w.T.Time.Log(null, null, "Admin", monday.AddDays(-7), 600);
        var week = TimeService.Periods(monday.AddDays(2)).Single(p => p.Name == "This week");
        Check.Equal((monday, monday.AddDays(6)), (week.From, week.To));
        var project = w.T.Time.Totals(w.Id, week.From, week.To);
        Check.Equal("Draw panel 180|Site meeting 45", string.Join("|", project.Select(t => $"{t.Title} {t.Minutes}")));
        Check.Equal(monday.AddDays(2), project[0].LastWorked);
        Check.Equal("Admin 30", string.Join("|", w.T.Time.Totals(null, week.From, week.To).Select(t => $"{t.Title} {t.Minutes}")));
        Check.Equal(255, w.T.Time.Totals(null, week.From, week.To, everything: true).Sum(t => t.Minutes));
        Check.Equal(180, w.T.Time.MinutesByTask(w.Id)[a.Id]);
        Check.Near(40, TimeService.Capacity(week.From, week.To, 40));
        Check.Near(24, TimeService.Capacity(monday, monday.AddDays(2), 40));
        var last = TimeService.Periods(new DateOnly(2026, 12, 19)).Single(p => p.Name == "Last month");
        Check.Equal((new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30)), (last.From, last.To));
        Check.Equal("45 min|2 h|3 h 20 min|1.5", $"{TimeService.Hours(45)}|{TimeService.Hours(120)}|{TimeService.Hours(200)}|{TimeService.Decimal(90)}");
        Check.Equal("90,90,90,45,135,120,90", string.Join(",", new[] { "1:30", "1.5", "1,5 h", "45 min", "2 h 15 min", "2", "90m" }.Select(TimeService.ParseMinutes)));
        Check.Throws(() => TimeService.ParseMinutes("soon"));
        Check.Throws(() => TimeService.ParseMinutes(""));
        Check.Near(40, w.T.HoursPerWeek);
        w.T.HoursPerWeek = 37.5;
        Check.Near(37.5, w.T.HoursPerWeek);
        Check.Throws(() => w.T.HoursPerWeek = 0);
        // The look: follows Windows until the user chooses, and a damaged setting means "follow Windows" again.
        Check.Equal(ThemeChoice.Windows, w.T.Theme);
        w.T.Theme = ThemeChoice.Dark;
        Check.Equal(ThemeChoice.Dark, w.T.Theme);
        File.WriteAllText(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(w.T.DatabaseFile))!, "theme.txt"), "purple");
        Check.Equal(ThemeChoice.Windows, w.T.Theme);
    }),
    ("K5 The timer can be discarded or started earlier; time of day is kept for a span", w =>
    {
        var a = w.T.Tasks.Create(w.Id, "Draw panel", "", null, WorkStatus.NotStarted, null);
        var now = DateTime.UtcNow;
        w.T.Time.Start(a.Id, now.AddMinutes(-20));
        w.T.Time.Discard();
        Check.True(w.T.Time.Running() is null && w.T.Time.OfTask(a.Id).Count == 0, "no time is logged");
        var discarded = w.Events(EventKind.TimeDeleted).Single();
        Check.True(discarded.Summary == "Timer discarded, no time logged" && discarded.Details.Contains("20 min"), discarded.Details);
        w.T.Time.Discard();
        Check.Equal(1, w.Events(EventKind.TimeDeleted).Count);

        var b = w.T.Tasks.Create(w.Id, "Check cables", "", null, WorkStatus.NotStarted, null);
        w.T.Time.Log(b.Id, null, "", DateOnly.FromDateTime(now.AddHours(-3).ToLocalTime()), 60, "", TimeOnly.FromDateTime(now.AddHours(-3).ToLocalTime()));
        w.T.Time.Start(a.Id);
        Check.Throws(() => w.T.Time.SetStart(now.AddMinutes(5)));
        Check.Throws(() => w.T.Time.SetStart(now.AddHours(-25)));
        Check.Throws(() => w.T.Time.SetStart(now.AddMinutes(-150)));
        var moved = w.T.Time.SetStart(now.AddMinutes(-90));
        Check.True(Math.Abs((moved.StartUtc!.Value - now.AddMinutes(-90)).TotalSeconds) < 1, "the start is moved");
        var logged = w.T.Time.Stop()!;
        Check.True(logged.Minutes is >= 89 and <= 91, $"about 90 minutes, got {logged.Minutes}");
        Check.True(w.Events(EventKind.TimeLogged).Any(e => e.Details.Contains("the start set by hand")), "the timeline says the start was moved");
        Check.Throws(() => w.T.Time.SetStart(now.AddMinutes(-10)));

        Check.Equal((90, (TimeOnly?)new TimeOnly(9, 0)), TimeService.ParseSpan("9:00-10:30"));
        Check.Equal((180, (TimeOnly?)new TimeOnly(9, 0)), TimeService.ParseSpan("9-12"));
        Check.Equal((180, (TimeOnly?)new TimeOnly(22, 0)), TimeService.ParseSpan("22:00 to 1:00"));
        Check.Equal((45, (TimeOnly?)new TimeOnly(13, 15)), TimeService.ParseSpan("13.15 – 14.00"));
        Check.Equal((90, (TimeOnly?)null), TimeService.ParseSpan("1:30"));
        Check.Throws(() => TimeService.ParseSpan("9:00-9:00"));
        Check.Throws(() => TimeService.ParseSpan("25:00-26:00"));
        var day = new DateOnly(2026, 12, 15);
        var span = w.T.Time.Log(null, w.Id, "Site meeting", day, 90, "", new TimeOnly(9, 0));
        Check.True(span.StartUtc!.Value.ToLocalTime() == day.ToDateTime(new TimeOnly(9, 0)) && span.EndUtc!.Value.ToLocalTime() == day.ToDateTime(new TimeOnly(10, 30)),
            "the span is kept");
        Check.True(!span.Running && span.Minutes == 90, "a span is not a running timer");
        Check.True(w.Events(EventKind.TimeLogged).Any(e => e.Details.Contains("09:00 to 10:30")), "the timeline shows the span");
    }),
    ("K6 The timesheet adds up by day, by row and by month", w =>
    {
        var monday = new DateOnly(2026, 12, 14);
        Check.Equal(monday, TimeService.Monday(new DateOnly(2026, 12, 20)));
        Check.Equal(monday, TimeService.Monday(monday));
        var a = w.T.Tasks.Create(w.Id, "Draw panel", "", null, WorkStatus.NotStarted, null);
        w.T.Time.Log(a.Id, null, "", monday, 120);
        w.T.Time.Log(a.Id, null, "", monday, 30);
        w.T.Time.Log(a.Id, null, "", monday.AddDays(4), 60);
        w.T.Time.Log(null, w.Id, "Site meeting", monday.AddDays(1), 45);
        w.T.Time.Log(null, w.Id, "Site meeting", monday.AddDays(7), 45);
        w.T.Time.Log(null, null, "Admin", new DateOnly(2026, 11, 3), 600);
        var now = DateTime.UtcNow;
        var all = w.T.Time.Entries(null, new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31), everything: true);
        var sheet = TimeService.Sheet(all, monday, 7, now);
        Check.Equal("Draw panel 150,0,0,0,60,0,0|Site meeting 0,45,0,0,0,0,0",
            string.Join("|", sheet.Select(r => $"{r.Title} {string.Join(",", r.Minutes)}")));
        Check.Equal(210, sheet[0].Total);
        var daily = TimeService.Daily(all, now);
        Check.Equal(150, daily[monday]);
        Check.Equal(600, daily[new DateOnly(2026, 11, 3)]);
        Check.Equal(23, TimeService.WorkingDays(new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31)));
        var year = TimeService.Year(2026, all, 40, now);
        Check.Equal(12, year.Count);
        var nov = year[10];
        var dec = year[11];
        Check.Equal((21, 168.0, 600), (nov.WorkingDays, nov.TargetHours, nov.Minutes));
        Check.Equal(300, dec.Minutes);
        Check.Near(100 * 5 / 184.0, dec.Percent);
        var target = year.Sum(m => m.TargetHours);
        Check.Near(100 * 15 / target, dec.YearPercent);
        Check.Equal(0, year[0].Minutes);
        Check.Equal("Today", TimeService.Periods(monday)[0].Name);
    }),
    ("X1 The timesheet goes to Excel with dates, hours and sums, and never overwrites a file", w =>
    {
        Check.Equal("A|Z|AA|AZ|ZZ|AAA", string.Join("|", new[] { 0, 25, 26, 51, 701, 702 }.Select(Xlsx.Column)));
        var monday = new DateOnly(2026, 12, 14);
        var a = w.T.Tasks.Create(w.Id, "Draw <panel> & cables", "", null, WorkStatus.NotStarted, null);
        w.T.Time.Log(a.Id, null, "", monday, 90, "", new TimeOnly(9, 0));
        w.T.Time.Log(a.Id, null, "", monday.AddDays(2), 60, "Second \u0001 go");
        w.T.Time.Log(null, null, "Admin", monday.AddDays(1), 30);
        var entries = w.T.Time.Entries(null, monday, monday.AddDays(6), everything: true);
        var names = w.T.Projects.List().ToDictionary(p => p.Id, p => p.Name);
        var book = TimesheetExport.Build(entries, names, "All projects", monday, monday.AddDays(6), 40, DateTime.UtcNow);
        Check.Equal("Summary|Entries|Grid|By task|By day", string.Join("|", book.Sheets.Select(s => s.Name)));
        var file = Path.Combine(w.Base, TimesheetExport.FileName("All projects", monday, monday.AddDays(6)));
        Check.Equal("Timesheet All projects 2026-W51.xlsx", Path.GetFileName(file));
        Check.Equal("Timesheet Site 2026-12.xlsx", TimesheetExport.FileName("Site", new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31)));
        Check.Equal("Timesheet A B 2026.xlsx", TimesheetExport.FileName("A/B", new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31)));
        book.Save(file);
        Check.Throws(() => book.Save(file));
        using (var zip = System.IO.Compression.ZipFile.OpenRead(file))
        {
            var parts = zip.Entries.Select(e => e.FullName).ToList();
            foreach (var part in new[] { "[Content_Types].xml", "_rels/.rels", "xl/workbook.xml", "xl/_rels/workbook.xml.rels", "xl/styles.xml", "xl/worksheets/sheet5.xml" })
                Check.True(parts.Contains(part), "the file has " + part);
            string Read(string part)
            {
                using var reader = new StreamReader(zip.GetEntry(part)!.Open());
                var xml = reader.ReadToEnd();
                System.Xml.Linq.XDocument.Parse(xml);
                return xml;
            }
            foreach (var part in parts) Read(part);
            var sheet = Read("xl/worksheets/sheet2.xml");
            Check.True(sheet.Contains("Draw &lt;panel&gt; &amp; cables") && sheet.Contains("Second  go"), "text is escaped and control characters left out");
            Check.True(sheet.Contains($"<v>{monday.DayNumber - new DateOnly(1899, 12, 30).DayNumber}</v>"), "dates are Excel dates");
            Check.True(sheet.Contains("<v>1.5</v>") && sheet.Contains("<v>0.375</v>"), "hours are numbers, and 9:00 is a time of day");
            Check.True(sheet.Contains("<f>SUM(G2:G4)</f>") && sheet.Contains("<autoFilter ref=\"A1:H4\"/>") && sheet.Contains("state=\"frozen\""), "a total, a filter and a frozen heading");
            var grid = Read("xl/worksheets/sheet3.xml");
            Check.True(grid.Contains("<f>SUM(C2:I2)</f>") && grid.Contains("Mon 14 Dec"), "the grid sums each row across the days");
            Check.True(Read("xl/workbook.xml").Contains("_xlnm._FilterDatabase"), "the filter ranges are named");
        }
        var year = TimesheetExport.Build(entries, names, "All projects", new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31), 40, DateTime.UtcNow);
        Check.Equal("Summary|Entries|By task|By day|By month", string.Join("|", year.Sheets.Select(s => s.Name)));
        Check.Equal(13, year.Sheets[4].Rows.Count - 1);
        Check.Equal(367, year.Sheets[3].Rows.Count);
    }),
    ("V1 A database from 2.9 opens in 3.0 with every task and timeline entry, and a copy of it is kept", w =>
    {
        var file = Path.Combine(w.Base, "old", "tracker.db");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        using (var old = new SqliteConnection(file))
        {
            old.Script("""
                CREATE TABLE Project(Id INTEGER PRIMARY KEY, Name TEXT NOT NULL, RootPath TEXT NOT NULL, Description TEXT NOT NULL,
                    ProjectType TEXT NOT NULL, CreatedRecordedAt TEXT NOT NULL, RemovedAt TEXT);
                CREATE TABLE Event(Id INTEGER PRIMARY KEY, ProjectId INTEGER NOT NULL REFERENCES Project(Id), TargetType TEXT NOT NULL,
                    TargetId INTEGER NOT NULL, Kind TEXT NOT NULL, TimeLabel TEXT NOT NULL, EventTimeUtc TEXT, EnteredDate TEXT,
                    RecordedAtUtc TEXT NOT NULL, ItemName TEXT NOT NULL, Summary TEXT NOT NULL, Details TEXT NOT NULL);
                CREATE TABLE Task(Id INTEGER PRIMARY KEY, ProjectId INTEGER NOT NULL REFERENCES Project(Id), Title TEXT NOT NULL,
                    Description TEXT NOT NULL, DueDate TEXT, Status TEXT NOT NULL, MilestoneId INTEGER, RecordedAtUtc TEXT NOT NULL);
                CREATE TRIGGER EventNoUpdate BEFORE UPDATE ON Event BEGIN SELECT RAISE(ABORT, 'Timeline entries cannot be edited'); END;
                CREATE TRIGGER EventNoDelete BEFORE DELETE ON Event BEGIN SELECT RAISE(ABORT, 'Timeline entries cannot be deleted'); END;
                """);
            old.Insert("INSERT INTO Project(Id,Name,RootPath,Description,ProjectType,CreatedRecordedAt) VALUES(7,'Old',?,'','Engineering',?)",
                Path.Combine(w.Base, "oldroot"), DateTime.UtcNow);
            old.Insert("INSERT INTO Task(Id,ProjectId,Title,Description,DueDate,Status,RecordedAtUtc) VALUES(12,7,'Old task','',?,?,?)",
                new DateOnly(2026, 12, 1), WorkStatus.Cancelled, DateTime.UtcNow);
            old.Insert("""
                INSERT INTO Event(Id,ProjectId,TargetType,TargetId,Kind,TimeLabel,RecordedAtUtc,ItemName,Summary,Details)
                VALUES(30,7,?,12,?,?,?,'Old task','Task created','')
                """, TargetType.Task, EventKind.TaskCreated, TimeLabel.RecordedAt, DateTime.UtcNow);
        }
        using var t = new Tracker(file);
        var task = t.Tasks.Get(12);
        Check.True(task.ProjectId == 7 && task.Title == "Old task" && task.Status == WorkStatus.Cancelled && task.GroupName == "" && !task.Important, "the task is kept");
        Check.Equal(30, t.Timeline.List(7).Single().Id);
        Check.Throws(() => t.Db.Execute("UPDATE Event SET Summary='x'"));
        Check.Throws(() => t.Db.Execute("DELETE FROM Event"));
        t.Tasks.Create(null, "General one", "", null, WorkStatus.NotStarted, null);
        Check.Equal(1, t.Timeline.List(null).Count);
        t.Time.Log(12, null, "", new DateOnly(2026, 12, 2), 30);
        t.Tasks.Delete(12);
        Check.Equal(1, t.Time.Entries(7, new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31)).Count);
        Check.True(System.IO.File.Exists(Path.Combine(w.Base, "old", "tracker-before-3.0.db")), "a copy of the old database is kept");
        Check.Equal(1, t.Db.Query("SELECT COUNT(*) AS N FROM Task WHERE ProjectId IS NULL", r => r.Long("N")).Single());
    }),
    ("D1 A wrong date is corrected, original kept", w =>
    {
        var id = w.T.Dates.Add(w.Id, "Outputs given", new DateOnly(2026, 12, 1), "first");
        w.T.Dates.Add(w.Id, "Outputs given", new DateOnly(2026, 12, 2), "", null, id);
        Check.Equal(2, w.T.Dates.List(w.Id).Count);
        Check.True(w.T.Dates.List(w.Id).Single(d => d.Id == id).IsCorrected);
        Check.Throws(() => w.T.Db.Execute("UPDATE DatedEvent SET Kind='x'"));
    }),
    ("X1 A template is copied; Correspondence becomes the mail folder with its sections", w =>
    {
        var template = Path.Combine(w.Base, "template");
        string In(string r) => Path.Combine(template, r.Replace('/', Path.DirectorySeparatorChar));
        foreach (var d in new[] { "5.1 Common/5.1.1 Correspondence/Partner-to-Us", "5.1 Common/5.1.1 Correspondence/Us-to-Partner", "5.3 Design Output/Empty" })
            Directory.CreateDirectory(In(d));
        System.IO.File.WriteAllText(In("5.1 Common/List .xlsx"), "starter");
        System.IO.File.WriteAllText(In("5.1 Common/~$List .xlsx"), "lock");
        System.IO.File.WriteAllText(In("5.3 Design Output/Thumbs.db"), "x");
        var root = Path.Combine(w.Base, "templated");
        Directory.CreateDirectory(Path.Combine(root, "5.1 Common"));
        var p = w.T.Projects.Create("Templated", root, "", "Engineering", "", template);
        w.T.Scans.Scan(p.Id);
        Check.Equal(6, w.T.Files.Folders(p.Id).Count);
        Check.True(!Directory.Exists(Path.Combine(root, "Inputs")), "no default folders with a template");
        Check.Equal("List .xlsx", w.T.Files.Files(p.Id).Single().FileName);
        Check.True(!System.IO.File.Exists(Path.Combine(root, "5.3 Design Output", "Thumbs.db")));
        Check.Equal("Partner-to-Us,Us-to-Partner", string.Join(",", w.T.Emails.Sections(p.Id).Select(s => s.Name)));
        Check.Equal("5.1.1 Correspondence", w.T.Emails.EmailsFolder(p.Id)!.Name);
        Check.Equal(0, w.T.Timeline.List(p.Id, kind: EventKind.FolderAdded).Count);
        System.IO.File.WriteAllText(Path.Combine(w.T.Emails.EmailsFolder(p.Id)!.CurrentPath, "Partner-to-Us", "q.msg"), "m");
        w.T.Scans.Scan(p.Id);
        Check.Equal("Partner-to-Us", w.T.Emails.List(p.Id).Single().SectionName);
        w.T.Emails.AddSection(p.Id, "Vendor");
    }),
    ("X2 Template never overwrites; a template without mails gets an Emails folder", w =>
    {
        var template = Path.Combine(w.Base, "t2");
        Directory.CreateDirectory(Path.Combine(template, "Drawings"));
        System.IO.File.WriteAllText(Path.Combine(template, "readme.txt"), "from template");
        var root = Path.Combine(w.Base, "p2");
        Directory.CreateDirectory(root);
        System.IO.File.WriteAllText(Path.Combine(root, "readme.txt"), "mine");
        var p = w.T.Projects.Create("Two", root, templatePath: template);
        Check.Equal("mine", System.IO.File.ReadAllText(Path.Combine(root, "readme.txt")));
        Check.Equal("Emails", w.T.Emails.EmailsFolder(p.Id)!.Name);
        Check.Throws(() => w.T.Projects.Create("Three", Path.Combine(template, "inside"), templatePath: template));
        Check.Throws(() => w.T.Projects.Create("Four", Path.Combine(w.Base, "p4"), templatePath: Path.Combine(w.Base, "nope")));
        Check.True(!Directory.Exists(Path.Combine(w.Base, "p4")));
    }),
    ("X2b An existing project folder is added as it is; its mail folder and sections are found", w =>
    {
        var root = Path.Combine(w.Base, "existing");
        string In(string r) => Path.Combine(root, r.Replace('/', Path.DirectorySeparatorChar));
        foreach (var d in new[] { "Drawings/Old", "Admin/7 Correspondence/From client", "Admin/7 Correspondence/To client" })
            Directory.CreateDirectory(In(d));
        System.IO.File.WriteAllText(In("Drawings/plan.txt"), "plan");
        System.IO.File.WriteAllText(In("Admin/7 Correspondence/From client/q.msg"), "m");
        var p = w.T.Projects.AddExisting("Existing", root, "about", "Engineering", "general");
        Check.True(!Directory.Exists(In("Inputs")) && !Directory.Exists(In("Emails")), "nothing is created on disk");
        Check.Equal(2, Directory.GetDirectories(root).Length);
        Check.Equal("7 Correspondence", w.T.Emails.EmailsFolder(p.Id)!.Name);
        Check.Equal("From client,To client", string.Join(",", w.T.Emails.Sections(p.Id).Select(s => s.Name)));
        w.T.Scans.Scan(p.Id);
        Check.Equal(6, w.T.Files.Folders(p.Id).Count);
        Check.Equal(2, w.T.Files.Files(p.Id).Count);
        Check.Equal("From client", w.T.Emails.List(p.Id).Single().SectionName);
        Check.Equal(1, w.T.Notes.For(TargetType.Project, p.Id).Count);
        Check.Throws(() => w.T.Projects.AddExisting("Again", root));
        Check.Throws(() => w.T.Projects.AddExisting("Inside", In("Drawings")));
        Check.Throws(() => w.T.Projects.AddExisting("Nowhere", Path.Combine(w.Base, "missing")));
        Check.True(!Directory.Exists(Path.Combine(w.Base, "missing")));
        Check.Throws(() => w.T.Projects.AddExisting("Demo", Path.Combine(w.Base, "other")));
    }),
    ("E4 A deleted mail folder does not hide the mails: a folder on disk named like one is used, or the one the user chooses", w =>
    {
        // As in a real project: the default Emails folder was deleted and the mails were saved into "Email".
        Directory.CreateDirectory(w.P("Email")); // made first, so that it cannot be taken for the old folder renamed
        Directory.Delete(w.P("Emails"), true);
        w.Write("Email/one.eml", "Subject: One\r\n\r\nbody");
        w.Scan();
        Check.Equal(ItemStatus.Missing, w.Folder("Emails").Status);
        Check.Equal("Email", w.T.Emails.EmailsFolder(w.Id)!.Name);
        Check.True(w.T.Emails.HasMailFolder(w.Id), "a mail folder on disk is found");
        Check.Equal(1, w.T.Emails.List(w.Id).Count);

        // Nothing named like a mail folder: the missing one is returned so that the app can say so.
        Directory.CreateDirectory(w.P("Letters"));
        w.Write("Letters/two.eml", "Subject: Two\r\n\r\nbody");
        System.IO.File.Move(w.P("Email/one.eml"), w.P("Letters/one.eml"));
        Directory.Delete(w.P("Email"));
        w.Scan();
        Check.True(!w.T.Emails.HasMailFolder(w.Id) && w.T.Emails.EmailsFolder(w.Id)!.Name == "Emails", "no mail folder on disk");

        w.T.Emails.ChooseMailFolder(w.Id, w.Folder("Letters").Id);
        Check.Equal("Letters", w.T.Emails.EmailsFolder(w.Id)!.Name);
        Check.Equal(2, w.T.Emails.List(w.Id).Count);
        Check.Equal(1, w.Events(EventKind.MailFolderChosen).Count);
        Check.Throws(() => w.T.Emails.ChooseMailFolder(w.Id, w.Folder("Emails").Id));
        w.Reopen();
        Check.Equal("Letters", w.T.Emails.EmailsFolder(w.Id)!.Name);
        Check.True(System.IO.File.Exists(w.P("Letters/one.eml")) && !Directory.Exists(w.P("Emails")), "nothing on disk is changed");
    }),
    ("M1 A tiny damaged .msg file is refused without using much memory", w =>
    {
        byte[] Outlook(int sectors)
        {
            var d = new byte[512 * (sectors + 1)];
            BitConverter.GetBytes(0xE11AB1A1E011CFD0UL).CopyTo(d, 0);
            d[0x1E] = 9; d[0x20] = 6;
            for (var i = 0; i < 109; i++) BitConverter.GetBytes(0xFFFFFFFF).CopyTo(d, 0x4C + i * 4);
            return d;
        }
        void U32(byte[] d, int at, uint value) => BitConverter.GetBytes(value).CopyTo(d, at);
        void Refused(string name, byte[] bytes)
        {
            var path = w.P(name);
            System.IO.File.WriteAllBytes(path, bytes);
            var before = GC.GetAllocatedBytesForCurrentThread();
            Check.Throws(() => MailReader.Read(path));
            Check.True(GC.GetAllocatedBytesForCurrentThread() - before < 5_000_000, name + " used too much memory");
        }
        // A list of table sectors that goes round in a circle.
        var circle = Outlook(1);
        U32(circle, 0x30, 0xFFFFFFFE); U32(circle, 0x3C, 0xFFFFFFFE); U32(circle, 0x44, 0);
        Refused("circle.msg", circle);
        // The same table sector listed many times.
        var twice = Outlook(1);
        U32(twice, 0x30, 0xFFFFFFFE); U32(twice, 0x3C, 0xFFFFFFFE); U32(twice, 0x44, 0xFFFFFFFE);
        for (var i = 0; i < 109; i++) U32(twice, 0x4C + i * 4, 0);
        Refused("twice.msg", twice);
        // A chain of sectors that goes round in a circle.
        var chain = Outlook(2);
        U32(chain, 0x30, 1); U32(chain, 0x3C, 0xFFFFFFFE); U32(chain, 0x44, 0xFFFFFFFE); U32(chain, 0x4C, 0);
        U32(chain, 512, 0xFFFFFFFD); U32(chain, 516, 1);
        Refused("chain.msg", chain);
    }),
    ("L1 What goes wrong is written once to a small file beside the data", w =>
    {
        var folder = Path.Combine(w.Base, "log");
        ErrorLog.Start(folder);
        try
        {
            var problem = new InvalidOperationException("something broke");
            ErrorLog.Write("Check of files", problem);
            ErrorLog.Write("Check of files", problem);
            var file = Path.Combine(folder, ErrorLog.FileName);
            var text = System.IO.File.ReadAllText(file);
            Check.Equal(1, text.Split("something broke").Length - 1);
            Check.True(text.Contains("Check of files"), "says what was being done");
            System.IO.File.AppendAllText(file, new string('x', 600_000));
            ErrorLog.Write("Backup", problem);
            Check.True(System.IO.File.Exists(Path.Combine(folder, ErrorLog.OldFileName)), "the full file is set aside");
            Check.True(new FileInfo(file).Length < 10_000, "a new file starts");
        }
        finally { ErrorLog.Start(null); }
    }),
    ("B1 Backups keep the newest few and one for each of the last days", w =>
    {
        var folder = Path.Combine(w.Base, "db", "backups");
        Directory.CreateDirectory(folder);
        string Copy(string name)
        {
            var path = Path.Combine(folder, name);
            System.IO.File.WriteAllText(path, "old");
            return path;
        }
        var days = Enumerable.Range(1, 19).Select(d => Copy($"tracker-202001{d:00}-120000-000.db")).ToList();
        var busy = Enumerable.Range(0, 16).Select(i => Copy($"tracker-20200120-1200{i:00}-000.db")).ToList();
        var own = Copy("tracker-before-the-move.db");
        var now = BackupService.Backup(w.T);
        Check.True(System.IO.File.Exists(now), "the new copy");
        Check.Equal(4, busy.Count(System.IO.File.Exists)); // the newest five are the new one and four of these
        Check.True(System.IO.File.Exists(busy[^1]), "the last copy of that day");
        // Fourteen days: today, 20 January, and 19 back to 8 January.
        Check.Equal(12, days.Count(System.IO.File.Exists));
        Check.True(System.IO.File.Exists(days[7]) && !System.IO.File.Exists(days[6]), "back to 8 January");
        Check.True(System.IO.File.Exists(own), "a file the app did not make stays");
    }),
    ("P2 The planned line rises on each target date, as behind and ahead are worked out", w =>
    {
        var (a, b, c) = (new DateOnly(2026, 1, 1), new DateOnly(2026, 2, 1), new DateOnly(2026, 3, 1));
        var curve = new List<PlanPoint> { new(a, 0), new(b, 40), new(c, 100) };
        Check.Equal(0d, ChartService.PlannedOn(curve, b.AddDays(-1)));
        Check.Equal(40d, ChartService.PlannedOn(curve, b));
        Check.Equal(100d, ChartService.PlannedOn(curve, c.AddDays(30)));
        var points = ChartService.Steps(curve, c.AddDays(10));
        Check.Equal(6, points.Count);
        Check.True(points[1] == new PlanPoint(b.AddDays(-1), 0) && points[2] == new PlanPoint(b, 40), "flat, then up");
        Check.True(points[^1] == new PlanPoint(c.AddDays(10), 100), "carried to the end");
        var today = DateOnly.FromDateTime(DateTime.Today);
        w.AddedOn(today.AddDays(-30));
        w.T.Milestones.Add(w.Id, "One", 30, today.AddDays(-3));
        w.T.Milestones.Add(w.Id, "Two", 70, today.AddDays(40));
        Check.Equal(w.T.Milestones.Progress(w.Id, today).Planned!.Value, ChartService.PlannedOn(w.T.Charts.PlannedCurve(w.Id), today));
    }),
    ("Q1 A read by the window never waits for a save running elsewhere", w =>
    {
        var db = w.T.Db;
        db.ReadWithoutWaiting(); // this test's thread stands for the window's thread
        var before = w.T.Projects.Get(w.Id).Name;
        using var saving = new ManualResetEventSlim();
        using var finish = new ManualResetEventSlim();
        // A save that takes long, holding what the save of a check holds.
        var check = new Thread(() =>
        {
            lock (db.FileGate)
                db.Transaction(() =>
                {
                    db.Execute("UPDATE Project SET Name=? WHERE Id=?", "Saved meanwhile", w.Id);
                    saving.Set();
                    finish.Wait(TimeSpan.FromSeconds(15));
                });
        });
        check.Start();
        saving.Wait();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var during = w.T.Projects.Get(w.Id).Name;
        var waited = clock.ElapsedMilliseconds;
        finish.Set();
        check.Join();
        Check.True(waited < 5000, "the read waited for the save: " + waited + " ms");
        Check.Equal(before, during); // what was last saved, nothing half done
        Check.Equal("Saved meanwhile", w.T.Projects.Get(w.Id).Name);
        // A read that is part of the window's own change sees that change.
        db.Transaction(() =>
        {
            db.Execute("UPDATE Project SET Name=? WHERE Id=?", "Own change", w.Id);
            Check.Equal("Own change", w.T.Projects.Get(w.Id).Name);
        });
        Check.Equal("Own change", w.T.Projects.Get(w.Id).Name);
    }),
    ("E5b A new mail is recorded once when a full check runs at the same moment", w =>
    {
        w.Scan();
        Directory.CreateDirectory(w.P("Emails"));
        w.Write("Emails/one.eml", "Subject: One\r\n\r\nbody");
        System.IO.File.SetLastWriteTimeUtc(w.P("Emails/one.eml"), DateTime.UtcNow.AddMinutes(-5));
        var look = new Thread(() => w.T.Actions.FindNewMails(w.Id));
        lock (w.T.Db.FileGate)
        {
            look.Start();
            Thread.Sleep(500); // the look has read the disk and waits to record
            w.Scan();
        }
        look.Join();
        w.Scan();
        Check.Equal(1, w.T.Files.Files(w.Id).Count(f => f.FileName == "one.eml"));
        Check.Equal(1, w.T.Emails.List(w.Id).Count);
        Check.Equal(1, w.Events(EventKind.FileAdded).Count);
    }),
    ("E5c The new-mail look records nothing while the app is moving files", w =>
    {
        w.Scan();
        Directory.CreateDirectory(w.P("Emails"));
        w.Write("Emails/one.eml", "Subject: One\r\n\r\nbody");
        using (w.T.Scans.Hold(w.Id)) Check.True(!w.T.Actions.FindNewMails(w.Id), "held");
        Check.True(w.T.Actions.FindNewMails(w.Id), "recorded afterwards");
        Check.Equal(1, w.T.Emails.List(w.Id).Count);
    }),
    ("E5d A mail header in a character set .NET cannot read still gives the other details", w =>
    {
        w.Scan();
        Directory.CreateDirectory(w.P("Emails"));
        w.Write("Emails/old.eml", "Subject: =?utf-7?Q?Cable_list?=\r\nFrom: a@example.com\r\n\r\nbody");
        var mail = MailReader.Read(w.P("Emails/old.eml"));
        Check.Equal("Cable list", mail.Subject);
        Check.Equal("a@example.com", mail.From);
    }),
    ("P1 A whole drive cannot be a project, and everything on a drive is inside it", w =>
    {
        var drive = Path.GetPathRoot(w.Base)!;
        Check.True(PathUtil.IsDrive(drive), "the drive");
        Check.True(!PathUtil.IsDrive(w.Base), "a folder");
        Check.True(PathUtil.IsUnder(w.Base, drive), "a folder is under its drive");
        Check.True(!PathUtil.IsUnder(drive, drive), "a drive is not under itself");
        Check.True(PathUtil.IsUnder(w.P("a"), w.Root), "a file is under its folder");
        Check.True(!PathUtil.IsUnder(w.Root + "2", w.Root), "a neighbour with a longer name is not");
        Check.Throws(() => w.T.Projects.AddExisting("Whole", drive));
        Check.Throws(() => w.T.Projects.LocateRoot(w.Id, drive));
    }),
    ("E5 New mails are recorded straight away without a full check; a moved mail is left to the check", w =>
    {
        w.Scan();
        Directory.CreateDirectory(w.P("Emails/Client"));
        w.Write("Emails/one.eml", "Subject: One\r\n\r\nbody");
        w.Write("Emails/Client/two.msg", "not really a msg");
        w.Write("Emails/note.txt", "not a mail");
        w.Write("Inputs/three.eml", "Subject: Three\r\n\r\nbody");
        Check.True(w.T.Actions.FindNewMails(w.Id), "mails found");
        Check.Equal(2, w.T.Emails.List(w.Id).Count);
        Check.Equal(2, w.T.Files.Files(w.Id).Count);
        Check.True(!w.T.Actions.FindNewMails(w.Id), "nothing new the second time");
        w.Scan();
        Check.Equal(4, w.T.Files.Files(w.Id).Count);
        Check.Equal(4, w.T.Files.Files(w.Id).Select(f => f.CurrentPath).Distinct().Count());
        Check.Equal(0, w.T.Matches.Pending(w.Id).Count);
        Check.Equal(2, w.T.Emails.List(w.Id).Count);
        Check.Equal("No section", w.T.Emails.List(w.Id).Single(e => e.FilePath.EndsWith("two.msg")).SectionName);
        // A mail moved into the mail folder keeps its record: the quick look leaves it to the full check.
        var three = w.File("three.eml").Id;
        w.T.Notes.Add(w.Id, TargetType.File, three, "keep me");
        w.Move("Inputs/three.eml", "Emails/three.eml");
        Check.True(!w.T.Actions.FindNewMails(w.Id), "a moved mail is not added as new");
        w.Scan();
        Check.Equal(w.P("Emails/three.eml"), w.T.Files.File(three).CurrentPath);
        Check.Equal(4, w.T.Files.Files(w.Id).Count);
        Check.Equal(3, w.T.Emails.List(w.Id).Count);
    }),
    ("M1c Missing items are hidden from the map unless the project shows them; their records stay", w =>
    {
        w.Write("Inputs/gone.txt", "x");
        Directory.CreateDirectory(w.P("Inputs/Old"));
        w.Write("Inputs/Old/old.txt", "y");
        w.Scan();
        System.IO.File.Delete(w.P("Inputs/gone.txt"));
        Directory.Delete(w.P("Inputs/Old"), true);
        Directory.Delete(w.P("Q&A"));
        w.Scan();
        static IEnumerable<MapBranch> All(MapBranch b) => b.Children.SelectMany(c => All(c).Prepend(c));
        var folds = new FoldState();
        var hidden = w.T.Browse.Map(w.Project, true, folds);
        Check.True(!All(hidden).Any(b => b.Entry.Missing), "no missing item on the map");
        Check.Equal(4, hidden.HiddenMissing);
        Check.True(All(hidden).Any(b => b.Entry.Name == "Inputs") && hidden.Inside == 4, "the rest is there");
        folds.ShowMissing.Add(w.Id);
        var shown = w.T.Browse.Map(w.Project, true, folds);
        Check.Equal(4, All(shown).Count(b => b.Entry.Missing));
        Check.Equal(0, shown.HiddenMissing);
        Check.Equal(4, w.T.Browse.Map(w.Project, false, new FoldState()).HiddenMissing);
        Check.Equal(4, w.T.Files.Folders(w.Id).Count(f => f.Status == ItemStatus.Missing) + w.T.Files.Files(w.Id).Count(f => f.Status == ItemStatus.Missing));
    }),
    ("X2c The projects folder chosen at install is kept with the settings", w =>
    {
        Check.Equal("", w.T.ProjectsFolder);
        var folder = Path.Combine(w.Base, "My projects");
        w.T.ProjectsFolder = folder + "  ";
        w.Reopen();
        Check.Equal(folder, w.T.ProjectsFolder);
        Check.Equal(Path.Combine(w.Base, "db", "projects-folder.txt"), Tracker.ProjectsFolderFile(w.T.DatabaseFile));
        Check.True(!Directory.Exists(folder), "setting it creates nothing");
        // Removing a project from the app leaves its folder alone.
        w.T.Projects.Remove(w.Id);
        Check.True(Directory.Exists(w.Root) && Directory.Exists(w.P("Inputs")) && w.T.Projects.List().All(p => p.Id != w.Id), "removed from the app only");
    }),
    ("X3 Switched-off template folders and their files are not created; the choice is remembered", w =>
    {
        var template = Path.Combine(w.Base, "t3");
        string Rel(string r) => r.Replace('/', Path.DirectorySeparatorChar);
        foreach (var d in new[] { "A/Correspondence/In", "A/Correspondence/Out", "B/B1/B2", "B/B3", "C" })
            Directory.CreateDirectory(Path.Combine(template, Rel(d)));
        System.IO.File.WriteAllText(Path.Combine(template, Rel("C/c.txt")), "c");
        System.IO.File.WriteAllText(Path.Combine(template, Rel("B/B3/b.txt")), "b");
        var plan = TemplatePlan.Read(template);
        var s = new FolderSelection(plan, Array.Empty<string>());
        s.Set("B", false); s.Set("C", false); s.Set("A", false); s.Set(Rel("A/Correspondence/Out"), false);
        Check.True(s.IsOn("A") && s.IsOn(Rel("A/Correspondence")) && s.IsLocked("A"), "mail folder stays");
        Check.True(!s.IsOn(Rel("B/B1/B2")), "children follow parent");
        s.Set(Rel("B/B1/B2"), true);
        Check.True(s.IsOn("B") && s.IsOn(Rel("B/B1")) && !s.IsOn(Rel("B/B3")), "parents follow child");
        w.T.SaveSkippedFolders(template, s.Skipped());
        w.Reopen();
        var skip = w.T.SkippedFolders(template);
        Check.Equal(string.Join(",", s.Skipped()), string.Join(",", skip));
        var root = Path.Combine(w.Base, "p3");
        var p = w.T.Projects.Create("Three", root, templatePath: template, skipFolders: skip);
        w.T.Scans.Scan(p.Id);
        Check.True(Directory.Exists(Path.Combine(root, Rel("B/B1/B2"))) && Directory.Exists(Path.Combine(root, Rel("A/Correspondence"))));
        foreach (var off in new[] { "C", "B/B3", "A/Correspondence/Out" }) Check.True(!Directory.Exists(Path.Combine(root, Rel(off))), off);
        Check.Equal(0, w.T.Files.Files(p.Id).Count);
        Check.Equal(0, w.T.Matches.Pending(p.Id).Count);
        Check.Equal("A" + Path.DirectorySeparatorChar + "Correspondence", w.T.Emails.EmailsFolder(p.Id)!.RelativePath);
        Check.True(Directory.Exists(Path.Combine(template, "C")), "template untouched");
    }),
    ("S1 Setup rules: duplicate name, overlap, missing path; existing folders are reused", w =>
    {
        Check.Throws(() => w.T.Projects.Create("demo", Path.Combine(w.Base, "other")));
        Check.Throws(() => w.T.Projects.Create("inner", w.P("Inputs/inner")));
        Check.Throws(() => w.T.Projects.Create("nowhere", Path.Combine(w.Base, "no", "such", "path")));
        var root = Path.Combine(w.Base, "existing");
        Directory.CreateDirectory(Path.Combine(root, "Inputs"));
        System.IO.File.WriteAllText(Path.Combine(root, "Inputs", "old.txt"), "old");
        var p = w.T.Projects.Create("Existing – ünïcode", root, "it's got 'quotes'", "Engineering", "general");
        w.T.Scans.Scan(p.Id);
        Check.Equal("old", System.IO.File.ReadAllText(Path.Combine(root, "Inputs", "old.txt")));
        Check.Equal(1, w.T.Files.Files(p.Id).Count);
        Check.Equal("Existing – ünïcode", w.T.Projects.Get(p.Id).Name);
        Check.Equal("", w.T.Projects.Create("empty", Path.Combine(w.Base, "empty")).Description);
    }),
    ("M1 The map holds a whole project: folders first, numbers in natural order, Missing last", w =>
    {
        foreach (var n in new[] { "5.10 Later", "5.2 Early" }) w.T.Projects.AddFolder(w.Id, w.P("Inputs"), n);
        w.Write("Inputs/file10.pdf", "ten"); w.Write("Inputs/file2.pdf", "two!"); w.Write("Inputs/gone.txt", "x");
        w.Write("Inputs/5.2 Early/deep.txt", "deep"); w.Scan();
        System.IO.File.Delete(w.P("Inputs/gone.txt")); w.Scan();
        w.T.Notes.Add(w.Id, TargetType.Folder, w.Folder("Inputs").Id, "what this is");
        var root = w.T.Browse.Map(w.Project, true);
        var inputs = root.Children.Single(c => c.Entry.Name == "Inputs");
        Check.Equal("5.2 Early|5.10 Later|file2.pdf|file10.pdf|gone.txt", string.Join("|", inputs.Children.Select(c => c.Entry.Name)));
        Check.True(inputs.Children[^1].Entry.Missing && inputs.Entry.Notes == 1);
        Check.Equal("deep.txt", inputs.Children[0].Children.Single().Entry.Name);
        Check.Equal(5, root.Children.Count);
        var closed = w.T.Browse.Map(w.Project, false);
        Check.True(closed.Children.Count == 0 && closed.Inside == root.Inside && root.Inside == 10, $"closed project counts, {closed.Inside}");
    }),
    ("M1b Big folders start closed, closed folders count what is inside, and the user's choice stays", w =>
    {
        for (var n = 0; n < 12; n++) w.Write($"Inputs/big{n}.txt", "x" + n);
        w.Write("Outputs/small1.txt", "a"); w.Write("Outputs/small2.txt", "b"); w.Scan();
        var folds = new FoldState();
        var root = w.T.Browse.Map(w.Project, true, folds);
        var inputs = root.Children.Single(c => c.Entry.Name == "Inputs");
        var outputs = root.Children.Single(c => c.Entry.Name == "Outputs");
        Check.True(!inputs.Open && inputs.Children.Count == 0 && inputs.Inside == 12 && inputs.CanFold, $"a folder of 12 starts closed, {inputs.Inside}");
        Check.True(outputs.Open && outputs.Children.Count == 2 && outputs.CanFold, "a folder of 2 stays open");
        Check.True(outputs.Inside == 2, $"an open folder also counts what is inside, {outputs.Inside}");
        Check.True(root.Children.Single(c => c.Entry.Name == "Q&A").Inside == 0, "an empty folder counts 0");
        folds.Closed.Remove(inputs.Entry.Id!.Value);
        Check.Equal(12, w.T.Browse.Map(w.Project, true, folds).Children.Single(c => c.Entry.Name == "Inputs").Children.Count);
        folds.Closed.Add(outputs.Entry.Id!.Value);
        var again = w.T.Browse.Map(w.Project, true, folds);
        Check.True(again.Children.Single(c => c.Entry.Name == "Outputs").Inside == 2, "a folder closed by the user shows its count");
        Check.True(again.Children.Single(c => c.Entry.Name == "Inputs").Open, "a folder opened by the user is not closed again");
        w.T.Projects.AddFolder(w.Id, w.P("Inputs"), "Deep");
        w.Write("Inputs/Deep/a.txt", "a"); w.Scan();
        folds.Closed.Add(again.Children.Single(c => c.Entry.Name == "Inputs").Entry.Id!.Value);
        var nested = w.T.Browse.Map(w.Project, true, folds).Children.Single(c => c.Entry.Name == "Inputs");
        Check.Equal(14, nested.Inside); // 12 files, the folder and its file
        Check.Equal(0, w.T.Browse.Map(w.Project, true).Children.Count(c => c.Entry.Name == "Inputs" && !c.Open));
    }),
    ("M2 Every record is on the map exactly once, including waiting and shared places", w =>
    {
        w.T.Projects.AddFolder(w.Id, w.P("Inputs"), "Old");
        w.Write("Inputs/Old/a.txt", "same content"); w.Scan();
        System.IO.File.Copy(w.P("Inputs/Old/a.txt"), w.P("Outputs/copy.txt"));
        System.IO.File.Delete(w.P("Inputs/Old/a.txt")); w.Scan(); w.Scan();
        Directory.Delete(w.P("Inputs/Old")); w.Scan();
        w.T.Projects.AddFolder(w.Id, w.P("Inputs"), "Old"); w.Write("Inputs/Old/b.txt", "new one"); w.Scan();
        var map = MapLayout.Arrange(new[] { w.T.Browse.Map(w.Project, true) });
        var shown = map.Nodes.Select(n => n.Branch.Key).ToList();
        Check.Equal(shown.Count, shown.Distinct().Count());
        foreach (var f in w.T.Files.Folders(w.Id)) Check.True(map.IndexOf(new MapKey(w.Id, TargetType.Folder, f.Id)) >= 0, "folder " + f.CurrentPath);
        foreach (var f in w.T.Files.Files(w.Id)) Check.True(map.IndexOf(new MapKey(w.Id, TargetType.File, f.Id)) >= 0, "file " + f.CurrentPath);
        Check.True(map.Nodes.Any(n => n.Branch.Entry.Waiting && n.Branch.Entry.Name == "copy.txt" && n.Branch.Entry.Id is null));
        var added = map.Nodes.Single(n => n.Branch.Entry.Name == "b.txt");
        Check.True(!map.Nodes[added.Parent].Branch.Entry.Missing, "new contents sit under the folder that is there");
    }),
    ("M3 Branches share the first row, stack below, and can be walked with the arrows", w =>
    {
        MapBranch B(long id, params MapBranch[] inside)
        {
            var b = new MapBranch(1, new BrowseEntry(true, id, "n" + id, "/p/" + id, null, null, null, FileKinds.Folder, 0, "", false, false), id == 1 || id == 9);
            b.Children.AddRange(inside);
            return b;
        }
        // 1 -> (2 -> (3, 4), 5 -> (6 -> 7), 8), then a second project 9
        var map = MapLayout.Arrange(new[] { B(1, B(2, B(3), B(4)), B(5, B(6, B(7))), B(8)), B(9) });
        Check.Equal("1:0,0 2:1,0 3:2,0 4:2,1 5:1,2 6:2,2 7:3,2 8:1,3 9:0,5",
            string.Join(" ", map.Nodes.Select(n => $"{n.Branch.Entry.Id}:{n.Column},{n.Row}")));
        Check.True(map.Rows == 6 && map.Columns == 4);
        Check.True(map.Nodes[0].LastChild == 7 && map.Nodes[1].LastChild == 3 && map.Nodes[2].LastChild == -1);
        Check.Equal((4, 7), map.InRows(2, 2));
        Check.Equal("1", string.Join(",", map.Above(3).Where(i => i == 0).Select(i => map.Nodes[i].Branch.Entry.Id)));
        Check.Equal(4, map.Down(1)); Check.Equal(1, map.Up(4)); Check.Equal(2, map.Right(1)); Check.Equal(0, map.Left(4));
        Check.Equal(8, map.Down(0)); Check.Equal(0, map.Left(0));
        var starts = map.ColumnStarts(n => 10 * (n.Column + 1), 5);
        Check.Equal("0|15|40|75", string.Join("|", starts));
        for (var i = 1; i < map.Nodes.Count; i++) Check.True(map.Nodes[i].Row >= map.Nodes[i - 1].Row, "rows never go back up");
    }),
    ("F1 Search finds names, notes and tasks across projects, all words", w =>
    {
        w.Write("Inputs/Cable schedule.xlsx", "x"); w.Write("Outputs/plain.txt", "y"); w.Scan();
        var other = w.T.Projects.Create("Second", Path.Combine(w.Base, "second"));
        System.IO.File.WriteAllText(Path.Combine(w.Base, "second", "cable notes.txt"), "z"); w.T.Scans.Scan(other.Id);
        Check.Equal(2, w.T.Search.Search("CABLE").Hits.Count);
        Check.Equal(1, w.T.Search.Search("cable", w.Id).Hits.Count);
        w.T.Notes.Add(w.Id, TargetType.File, w.File("plain.txt").Id, "Route lengths are wanted by the customer");
        var hit = w.T.Search.Search("plain lengths").Hits.Single();
        Check.True(!hit.ByName && hit.Match.Contains("Route lengths") && hit.Where == "Outputs");
        w.T.Tasks.Create(w.Id, "Check glands", "ask vendor", null, WorkStatus.NotStarted, null);
        Check.Equal(TargetType.Task, w.T.Search.Search("vendor").Hits.Single().Type);
        Check.Equal(0, w.T.Search.Search("cable nothing").Hits.Count);
        Check.Equal(0, w.T.Search.Search("   ").Hits.Count);
        var limited = w.T.Search.Search("s", limit: 2);
        Check.True(limited.More && limited.Hits.Count == 2);
        w.T.Projects.Remove(other.Id);
        Check.Equal(1, w.T.Search.Search("cable").Hits.Count);
    }),
    ("G1 Progress history: tasks count from the week they were marked done, and the last week is today's progress", w =>
    {
        var today = new DateOnly(2026, 12, 16); // a Wednesday
        string Line(List<ProgressPoint> points) => string.Join("|", points.Select(p => FormattableString.Invariant($"{p.Monday:MM-dd} {p.At:MM-dd} {p.Percent:0.#}")));
        var a = w.T.Tasks.Create(w.Id, "a", "", null, WorkStatus.Done, null);
        var b = w.T.Tasks.Create(w.Id, "b", "", null, WorkStatus.Done, null);
        w.T.Tasks.Create(w.Id, "c", "", null, WorkStatus.NotStarted, null);
        var cancelled = w.T.Tasks.Create(w.Id, "d", "", null, WorkStatus.Done, null);
        w.T.Tasks.SetStatus(cancelled.Id, WorkStatus.Cancelled);
        w.DoneOn(a.Id, new DateOnly(2026, 12, 1));
        w.DoneOn(b.Id, new DateOnly(2026, 12, 13)); // a Sunday: still that week
        // Done before 3.0, so without CompletedUtc: the timeline's "Task completed", or else the day it was recorded.
        var old = w.T.Tasks.Create(w.Id, "old", "", null, WorkStatus.NotStarted, null);
        var older = w.T.Tasks.Create(w.Id, "older", "", null, WorkStatus.NotStarted, null);
        w.T.Db.Execute("UPDATE Task SET Status=?, CompletedUtc=NULL WHERE Id IN (?,?)", WorkStatus.Done, old.Id, older.Id);
        w.T.Db.Execute("""
            INSERT INTO Event(ProjectId,TargetType,TargetId,Kind,TimeLabel,EventTimeUtc,EnteredDate,RecordedAtUtc,ItemName,Summary,Details)
            VALUES(?,?,?,?,?,?,?,?,?,?,?)
            """, w.Id, TargetType.Task, old.Id, EventKind.TaskCompleted, TimeLabel.RecordedAt, World.Noon(new DateOnly(2026, 12, 2)), null,
            World.Noon(new DateOnly(2026, 12, 2)), "old", "Task completed", "");
        w.T.Db.Execute("UPDATE Task SET RecordedAtUtc=? WHERE Id=?", World.Noon(new DateOnly(2026, 11, 24)), older.Id);

        var history = w.T.Charts.ProgressHistory(w.Id, new DateOnly(2026, 11, 25), new DateOnly(2027, 1, 31), today);
        Check.Equal("11-23 11-29 20|11-30 12-06 60|12-07 12-13 80|12-14 12-16 80", Line(history)); // no week after today's
        Check.Equal(w.T.Milestones.Progress(w.Id, today).Percent, history[^1].Percent);
        Check.True(history.All(p => p.Planned is null), "no milestones, no plan");
        Check.Equal("11-30 12-06 60|12-07 12-13 80", Line(w.T.Charts.ProgressHistory(w.Id, new DateOnly(2026, 12, 2), new DateOnly(2026, 12, 9), today)));
        Check.Equal(0, w.T.Charts.ProgressHistory(w.Id, today.AddDays(7), today.AddDays(30), today).Count);
        Check.Equal(0, w.T.Charts.ProgressHistory(w.Id, today, today.AddDays(-1), today).Count);
        var empty = w.T.Projects.Create("Empty", Path.Combine(w.Base, "empty"));
        Check.Equal("11-30 12-06 0|12-07 12-13 0|12-14 12-16 0", Line(w.T.Charts.ProgressHistory(empty.Id, new DateOnly(2026, 12, 1), today, today)));
    }),
    ("G2 Progress history with milestones: shares, reached dates and the plan, week by week", w =>
    {
        var today = new DateOnly(2026, 12, 16);
        string Line(List<ProgressPoint> points) => string.Join("|", points.Select(p => FormattableString.Invariant($"{p.Monday:MM-dd} {p.Percent:0.#}/{p.Planned:0.#}")));
        var design = w.T.Milestones.Add(w.Id, "Design", 40, new DateOnly(2026, 12, 4));
        var build = w.T.Milestones.Add(w.Id, "Build", 50, new DateOnly(2026, 12, 30));
        var docs = w.T.Milestones.Add(w.Id, "Documents", 10, null);
        void Done(string title, long? milestone, DateOnly day) => w.DoneOn(w.T.Tasks.Create(w.Id, title, "", null, WorkStatus.Done, milestone).Id, day);
        Done("d1", design.Id, new DateOnly(2026, 12, 1));
        Done("d2", design.Id, new DateOnly(2026, 12, 10));
        Done("b1", build.Id, new DateOnly(2026, 12, 15));
        for (var i = 2; i <= 4; i++) w.T.Tasks.Create(w.Id, "b" + i, "", null, WorkStatus.NotStarted, build.Id);
        Done("loose", null, new DateOnly(2026, 11, 25)); // with milestones, a task without one does not count
        var gone = w.T.Tasks.Create(w.Id, "gone", "", null, WorkStatus.NotStarted, build.Id);
        w.T.Tasks.SetStatus(gone.Id, WorkStatus.Cancelled);
        w.T.Milestones.Update(docs.Id, "Documents", 10, null, new DateOnly(2026, 12, 8));

        var history = w.T.Charts.ProgressHistory(w.Id, new DateOnly(2026, 11, 23), new DateOnly(2026, 12, 20), today);
        Check.Equal("11-23 0/0|11-30 20/40|12-07 50/40|12-14 62.5/40", Line(history));
        var p = w.T.Milestones.Progress(w.Id, today);
        Check.Equal(p.Percent, history[^1].Percent);
        Check.Equal(p.Planned, history[^1].Planned);
        // A reached date typed ahead counts from today, as it does today.
        w.T.Milestones.Update(docs.Id, "Documents", 10, null, new DateOnly(2026, 12, 18));
        history = w.T.Charts.ProgressHistory(w.Id, new DateOnly(2026, 11, 23), new DateOnly(2026, 12, 20), today);
        Check.Equal("11-23 0/0|11-30 20/40|12-07 40/40|12-14 62.5/40", Line(history));
        Check.Equal(w.T.Milestones.Progress(w.Id, today).Percent, history[^1].Percent);
    }),
    ("G3 The planned line starts on the day the project was added and rises to each milestone target date", w =>
    {
        string Line(List<PlanPoint> points) => string.Join("|", points.Select(p => FormattableString.Invariant($"{p.Date:yyyy-MM-dd} {p.Percent:0.#}")));
        w.AddedOn(new DateOnly(2026, 11, 2));
        Check.Equal(0, w.T.Charts.PlannedCurve(w.Id).Count); // no milestones
        w.T.Milestones.Add(w.Id, "Spare", 25, null);
        Check.Equal(0, w.T.Charts.PlannedCurve(w.Id).Count); // no target dates, no plan
        w.T.Milestones.Add(w.Id, "Kick-off", 20, new DateOnly(2026, 10, 20)); // before the project was added
        Check.Equal("2026-11-02 20", Line(w.T.Charts.PlannedCurve(w.Id)));
        w.T.Milestones.Add(w.Id, "Design", 30, new DateOnly(2026, 12, 4));
        w.T.Milestones.Add(w.Id, "Drawings", 25, new DateOnly(2026, 12, 4));
        var curve = w.T.Charts.PlannedCurve(w.Id);
        Check.Equal("2026-11-02 20|2026-12-04 75", Line(curve));
        foreach (var point in curve) Check.Equal(w.T.Milestones.Progress(w.Id, point.Date).Planned, point.Percent);
        Check.Near(20, w.T.Milestones.Progress(w.Id, new DateOnly(2026, 12, 3)).Planned!.Value);
    }),
    ("G4 Hours by day: every day of the period, zeros included; general work and everything as on the Timesheet", w =>
    {
        var monday = new DateOnly(2026, 12, 14);
        string Line(List<DayMinutes> days) => string.Join(",", days.Select(d => d.Minutes));
        var other = w.T.Projects.Create("Second", Path.Combine(w.Base, "second"));
        var gone = w.T.Projects.Create("Gone", Path.Combine(w.Base, "gone"));
        var a = w.T.Tasks.Create(w.Id, "Draw panel", "", null, WorkStatus.NotStarted, null);
        w.T.Time.Log(a.Id, null, "", monday, 120);
        w.T.Time.Log(a.Id, null, "", monday, 30);
        w.T.Time.Log(null, w.Id, "Site meeting", monday.AddDays(2), 45);
        w.T.Time.Log(null, other.Id, "Review", monday.AddDays(2), 60);
        w.T.Time.Log(null, null, "Admin", monday.AddDays(3), 15);
        w.T.Time.Log(null, gone.Id, "Old work", monday.AddDays(3), 600);
        w.T.Time.Log(null, w.Id, "Before", monday.AddDays(-1), 999);
        w.T.Projects.Remove(gone.Id);
        var week = w.T.Charts.HoursByDay(w.Id, monday, monday.AddDays(6));
        Check.Equal(7, week.Count);
        Check.True(week[0].Day == monday && week[^1].Day == monday.AddDays(6), "from the first day to the last");
        Check.Equal("150,0,45,0,0,0,0", Line(week));
        Check.Equal("0,0,0,15,0,0,0", Line(w.T.Charts.HoursByDay(null, monday, monday.AddDays(6))));
        Check.Equal("150,0,105,15,0,0,0", Line(w.T.Charts.HoursByDay(null, monday, monday.AddDays(6), everything: true)));
        Check.Equal(0, w.T.Charts.HoursByDay(w.Id, monday, monday.AddDays(-1)).Count);
        var start = monday.AddDays(4).ToDateTime(new TimeOnly(9, 0), DateTimeKind.Local).ToUniversalTime();
        w.T.Time.Start(a.Id, start);
        Check.Equal("150,0,45,0,90,0,0", Line(w.T.Charts.HoursByDay(w.Id, monday, monday.AddDays(6), nowUtc: start.AddMinutes(90))));
    }),
    ("G5 Hours by week and project: whole weeks, empty weeks included, projects in list order and general work last", w =>
    {
        var monday = new DateOnly(2026, 12, 7);
        var alpha = w.T.Projects.Create("Alpha", Path.Combine(w.Base, "alpha"));
        var gone = w.T.Projects.Create("Gone", Path.Combine(w.Base, "gone"));
        string Name(long? id) => id is null ? "General" : id == alpha.Id ? "Alpha" : id == w.Id ? "Demo" : "?";
        w.T.Time.Log(null, w.Id, "Drawings", monday, 120);
        w.T.Time.Log(null, alpha.Id, "Review", monday.AddDays(1), 60);
        w.T.Time.Log(null, null, "Admin", monday.AddDays(2), 30);
        w.T.Time.Log(null, w.Id, "Drawings", monday.AddDays(14), 45);
        w.T.Time.Log(null, gone.Id, "Old work", monday, 600);
        w.T.Projects.Remove(gone.Id);
        var weeks = w.T.Charts.HoursByWeekAndProject(monday.AddDays(2), monday.AddDays(15)); // a Wednesday to a Tuesday
        Check.Equal("12-07 Alpha 60, Demo 120, General 30|12-14 |12-21 Demo 45",
            string.Join("|", weeks.Select(x => $"{x.Monday:MM-dd} " + string.Join(", ", x.Projects.Select(p => $"{Name(p.ProjectId)} {p.Minutes}")))));
        Check.Equal("210,0,45", string.Join(",", weeks.Select(x => x.Total)));
        Check.Equal(0, w.T.Charts.HoursByWeekAndProject(monday, monday.AddDays(-1)).Count);
    }),
    ("G6 Mails by week: by message date, sent and received, mails without a date counted apart, missing files left out", w =>
    {
        var other = w.T.Projects.Create("Second", Path.Combine(w.Base, "second"));
        foreach (var name in new[] { "q.msg", "r.msg", "s.eml", "undated.msg", "gone.msg" }) w.Write("Emails/" + name, name);
        w.Scan();
        System.IO.File.WriteAllText(Path.Combine(w.Base, "second", "Emails", "x.msg"), "x"); w.T.Scans.Scan(other.Id);
        Email M(long project, string title) => w.T.Emails.List(project).Single(e => e.Title == title);
        var monday = new DateOnly(2026, 11, 30);
        w.T.Emails.SetDetails(M(w.Id, "q").Id, EmailDirection.Received, monday, null, null);
        w.T.Emails.SetDetails(M(w.Id, "r").Id, EmailDirection.Sent, monday.AddDays(6), null, null);
        w.T.Emails.SetDetails(M(w.Id, "s").Id, EmailDirection.Received, monday.AddDays(14), null, null);
        w.T.Emails.SetDetails(M(w.Id, "gone").Id, EmailDirection.Sent, monday.AddDays(1), null, null);
        w.T.Emails.SetDetails(M(other.Id, "x").Id, EmailDirection.Sent, monday.AddDays(7), null, null);
        System.IO.File.Delete(w.P("Emails/gone.msg")); w.Scan();
        string Line(MailWeeks m) => string.Join("|", m.Weeks.Select(x => $"{x.Monday:MM-dd} {x.Mails} {x.Sent}/{x.Received}")) + " without date " + m.WithoutDate;
        Check.Equal("11-30 2 1/1|12-07 0 0/0|12-14 1 0/1 without date 1", Line(w.T.Charts.MailsByWeek(w.Id, monday.AddDays(3), monday.AddDays(20))));
        Check.Equal("11-30 2 1/1|12-07 1 1/0|12-14 1 0/1 without date 1", Line(w.T.Charts.MailsByWeek(null, monday, monday.AddDays(14))));
        Check.Equal("11-30 0 0/0|12-07 1 1/0 without date 0", Line(w.T.Charts.MailsByWeek(other.Id, monday, monday.AddDays(7))));
        Check.Equal("01-04 0 0/0 without date 1", Line(w.T.Charts.MailsByWeek(w.Id, new DateOnly(2027, 1, 4), new DateOnly(2027, 1, 10))));
        Check.Equal(" without date 1", Line(w.T.Charts.MailsByWeek(w.Id, monday, monday.AddDays(-1))));
    }),
    ("G7 The schedule: one row per project from the day it was added to its last target date, milestones reached, late, due soon or coming", w =>
    {
        var today = new DateOnly(2026, 12, 16);
        w.AddedOn(new DateOnly(2026, 11, 2));
        var reached = w.T.Milestones.Add(w.Id, "Reached", 10, today.AddDays(-5));
        w.T.Milestones.Update(reached.Id, "Reached", 10, today.AddDays(-5), today.AddDays(-6));
        var late = w.T.Milestones.Add(w.Id, "Late", 10, today.AddDays(-1));
        w.T.Milestones.Add(w.Id, "Due today", 10, today);
        w.T.Milestones.Add(w.Id, "Due in 14 days", 10, today.AddDays(14));
        w.T.Milestones.Add(w.Id, "Coming", 10, today.AddDays(15));
        w.T.Milestones.Add(w.Id, "Undated", 10, null);
        w.T.Tasks.Create(w.Id, "m1", "", null, WorkStatus.Done, late.Id);
        var alpha = w.T.Projects.Create("Alpha", Path.Combine(w.Base, "alpha"));
        w.T.Tasks.Create(alpha.Id, "a1", "", null, WorkStatus.Done, null);
        w.T.Tasks.Create(alpha.Id, "a2", "", null, WorkStatus.NotStarted, null);
        var gone = w.T.Projects.Create("Gone", Path.Combine(w.Base, "gone"));
        w.T.Projects.Remove(gone.Id);

        var rows = w.T.Charts.Schedule(today);
        Check.Equal("Alpha|Demo", string.Join("|", rows.Select(r => r.Name)));
        var demo = rows[1];
        var p = w.T.Milestones.Progress(w.Id, today);
        Check.True(demo.ProjectId == w.Id && demo.Start == new DateOnly(2026, 11, 2) && demo.End == today.AddDays(15), "from added to the last target");
        Check.True(demo.Percent == p.Percent && demo.Planned == p.Planned, "done and planned as on the Overview");
        Check.Near(20, demo.Percent); Check.Near(30, demo.Planned!.Value); Check.Near(10, demo.Behind);
        Check.Equal("Reached Reached|Late Late|Due today DueSoon|Due in 14 days DueSoon|Coming Coming|Undated Coming",
            string.Join("|", demo.Milestones.Select(m => $"{m.Name} {m.State}")));
        Check.True(demo.Milestones.All(m => m.Share == 10) && demo.Milestones[0].ReachedDate == today.AddDays(-6), "shares and reached date");
        var plain = rows[0];
        Check.True(plain.End is null && plain.Planned is null && plain.Behind == 0 && plain.Milestones.Count == 0, "no milestones: open-ended, no plan");
        Check.Near(50, plain.Percent);
        // The day boundaries.
        Milestone On(DateOnly target, DateOnly? done = null) => new(0, w.Id, "x", 10, target, done);
        Check.Equal(MilestoneState.Late, ChartService.State(On(today.AddDays(-1)), today));
        Check.Equal(MilestoneState.DueSoon, ChartService.State(On(today), today));
        Check.Equal(MilestoneState.DueSoon, ChartService.State(On(today.AddDays(14)), today));
        Check.Equal(MilestoneState.Coming, ChartService.State(On(today.AddDays(15)), today));
        // The same words as the milestone list on the Progress tab.
        Check.Equal("Late", MilestoneService.State(new MilestoneProgress(On(today.AddDays(-1)), 0, 0, 0), today));
        Check.Equal("Due soon", MilestoneService.State(new MilestoneProgress(On(today.AddDays(14)), 0, 0, 0), today));
        Check.Equal(MilestoneState.Reached, ChartService.State(On(today.AddDays(-30), today.AddDays(-1)), today));
        Check.Equal(MilestoneState.Reached, ChartService.State(On(today.AddDays(30), today), today));
    }),
    ("G8 Task states: done, open, overdue and cancelled, for one project or every task in the app", w =>
    {
        var today = new DateOnly(2026, 12, 16);
        w.T.Tasks.Create(w.Id, "Done", "", today.AddDays(-3), WorkStatus.Done, null);
        w.T.Tasks.Create(w.Id, "Open", "", today, WorkStatus.NotStarted, null);
        w.T.Tasks.Create(w.Id, "Late", "", today.AddDays(-1), WorkStatus.Waiting, null);
        w.T.Tasks.Create(w.Id, "Someday", "", null, WorkStatus.OnHold, null);
        var cancelled = w.T.Tasks.Create(w.Id, "Cancelled", "", today.AddDays(-10), WorkStatus.NotStarted, null);
        w.T.Tasks.SetStatus(cancelled.Id, WorkStatus.Cancelled);
        w.T.Tasks.Create(null, "Licence", "", today.AddDays(-2), WorkStatus.InProgress, null);
        var gone = w.T.Projects.Create("Gone", Path.Combine(w.Base, "gone"));
        w.T.Tasks.Create(gone.Id, "Old", "", null, WorkStatus.NotStarted, null);
        w.T.Projects.Remove(gone.Id);
        var demo = w.T.Charts.TaskStates(w.Id, today);
        Check.Equal("Cancelled Cancelled|Done Done|Late Overdue|Open Open|Someday Open", string.Join("|", demo.Select(t => $"{t.Title} {t.State}")));
        Check.True(demo.All(t => t.ProjectId == w.Id) && demo[2].DueDate == today.AddDays(-1), "project and due date");
        var all = w.T.Charts.TaskStates(null, today);
        Check.Equal(6, all.Count);
        Check.True(all.Single(t => t.Title == "Licence") is { ProjectId: null, State: TaskState.Overdue }, "a general task is in, with no project");
        Check.True(all.All(t => t.Title != "Old"), "a removed project's tasks are left out");
        Check.Equal(TaskState.Open, w.T.Charts.TaskStates(w.Id, today.AddDays(-2)).Single(t => t.Title == "Late").State);
    }),
    ("G9 Top folders: each folder directly in the project folder with the files inside it, Missing ones counted apart", w =>
    {
        w.T.Projects.AddFolder(w.Id, w.P("Inputs"), "Vendor");
        w.T.Projects.AddFolder(w.Id, w.P("Inputs/Vendor"), "Deep");
        w.Write("Inputs/a.txt", "1"); w.Write("Inputs/Vendor/b.txt", "2"); w.Write("Inputs/Vendor/Deep/c.txt", "3"); w.Write("Inputs/Vendor/gone.txt", "4");
        w.Write("Outputs/d.txt", "5"); w.Write("Notes/e.txt", "6"); w.Write("loose.txt", "7");
        w.Scan();
        System.IO.File.Delete(w.P("Inputs/Vendor/gone.txt")); Directory.Delete(w.P("Notes"), true); w.Scan();
        var top = w.T.Charts.TopFolders(w.Id);
        Check.Equal("Emails 0/0/0|Inputs 4/1/2|Outputs 1/0/0|Q&A 0/0/0", string.Join("|", top.Select(f => $"{f.Name} {f.Files}/{f.Missing}/{f.Subfolders}")));
        var inputs = top[1];
        Check.True(inputs.Id == w.Folder("Inputs").Id && inputs.FullPath == w.P("Inputs") && inputs.Present == 3, "the folder's record");
        Check.Equal(ItemStatus.Missing, w.Folder("Notes").Status); // a folder that is gone is left out
        Check.Equal(0, w.T.Charts.TopFolders(w.T.Projects.Create("Empty", Path.Combine(w.Base, "empty")).Id).Sum(f => f.Files));
    }),
};

var failed = 0;
foreach (var (name, body) in tests)
{
    try
    {
        using var world = new World();
        body(world);
        Console.WriteLine("PASS  " + name);
    }
    catch (Exception e)
    {
        failed++;
        Console.WriteLine($"FAIL  {name}\n      {e.Message}\n{e.StackTrace}");
    }
}
Console.WriteLine($"\n{tests.Count - failed} of {tests.Count} passed.");
return failed == 0 ? 0 : 1;

/// <summary>Stands in for Windows in the tests: plain moves and copies, and a folder as the Recycle Bin.</summary>
sealed class PlainDisk : IDiskActions
{
    public string? Bin { get; set; } = "";
    public bool Cancel { get; set; }
    public Action? Meanwhile { get; set; }
    public int Done { get; private set; }
    public string? Last { get; private set; }

    private void Start() { if (Cancel) throw new OperationCanceledException(); Done++; }

    public void Copy(string source, string target)
    {
        Start();
        if (File.Exists(source)) { File.Copy(source, target); return; }
        Directory.CreateDirectory(target);
        foreach (var d in Directory.GetDirectories(source, "*", SearchOption.AllDirectories)) Directory.CreateDirectory(target + d[source.Length..]);
        foreach (var f in Directory.GetFiles(source, "*", SearchOption.AllDirectories)) File.Copy(f, target + f[source.Length..]);
    }

    public void Move(string source, string target)
    {
        Start();
        if (File.Exists(source)) File.Move(source, target);
        else Directory.Move(source, target);
        Meanwhile?.Invoke();
    }

    public bool HasRecycleBin(string path) => Bin is not null;

    public void Recycle(string path)
    {
        Start();
        Directory.CreateDirectory(Bin!);
        Last = Path.Combine(Bin!, Path.GetFileName(path));
        if (File.Exists(path)) File.Move(path, Last);
        else Directory.Move(path, Last);
    }
}

sealed class World : IDisposable
{
    public string Base { get; } = Directory.CreateTempSubdirectory("pft-").FullName;
    public string Root { get; }
    public Tracker T { get; private set; }
    public Project Project { get; }
    public long Id => Project.Id;

    public World()
    {
        Root = Path.Combine(Base, "demo");
        T = new Tracker(Path.Combine(Base, "db", "tracker.db"));
        Project = T.Projects.Create("Demo", Root);
    }

    public void Reopen() { T.Dispose(); T = new Tracker(Path.Combine(Base, "db", "tracker.db")); }
    public string P(string relative) => Path.Combine(Root, relative.Replace('/', Path.DirectorySeparatorChar));
    public void Write(string relative, string text) => System.IO.File.WriteAllText(P(relative), text);
    public void Move(string from, string to) => System.IO.File.Move(P(from), P(to));
    public void Scan() => T.Scans.Scan(Id);
    public Folder Folder(string name) => T.Files.Folders(Id).Single(f => f.Name == name);
    public TrackedFile File(string name) => T.Files.Files(Id).Single(f => f.FileName == name);
    public List<TimelineEntry> Events(EventKind kind) => T.Timeline.List(Id, kind: kind);
    public (DateTime, DateTime) Stamp(string relative) => (System.IO.File.GetCreationTimeUtc(P(relative)), System.IO.File.GetLastWriteTimeUtc(P(relative)));
    public static DateTime Noon(DateOnly day) => day.ToDateTime(new TimeOnly(12, 0), DateTimeKind.Local);
    /// <summary>Sets when a task was marked done, as if it had been marked done on that day.</summary>
    public void DoneOn(long taskId, DateOnly day) => T.Db.Execute("UPDATE Task SET CompletedUtc=? WHERE Id=?", Noon(day), taskId);
    /// <summary>Sets the day the project was added to the app.</summary>
    public void AddedOn(DateOnly day) => T.Db.Execute("UPDATE Project SET CreatedRecordedAt=? WHERE Id=?", Noon(day), Id);
    public void Dispose() { T.Dispose(); try { Directory.Delete(Base, true); } catch (IOException) { } }
}

static class Check
{
    public static void True(bool ok, string what = "condition") { if (!ok) throw new Exception("Expected: " + what); }
    public static void Equal<T>(T expected, T actual) { if (!EqualityComparer<T>.Default.Equals(expected, actual)) throw new Exception($"Expected {expected}, got {actual}"); }
    public static void Near(double expected, double actual) => True(Math.Abs(expected - actual) < 0.001, $"{expected}, got {actual}");
    public static void Throws(Action a) { try { a(); } catch { return; } throw new Exception("Expected an error"); }
    public static void Eventually(Func<bool> ok)
    {
        for (var i = 0; i < 80; i++) { if (ok()) return; Thread.Sleep(100); }
        throw new Exception("Timed out");
    }
}

/// <summary>
/// A minimal Outlook .msg: a compound file with 512-byte sectors, as Outlook writes them. Streams under 4096 bytes
/// go in the mini stream; larger ones in sectors of their own.
/// </summary>
static class Fake
{
    public static byte[] Msg(Dictionary<string, byte[]> streams)
    {
        const uint End = 0xFFFFFFFE, FreeSector = 0xFFFFFFFF, FatSector = 0xFFFFFFFD, NoEntry = 0xFFFFFFFF;
        var names = streams.Keys.ToList();
        var mini = new List<byte>();
        var miniFat = new List<uint>();
        var big = new List<(int Entry, byte[] Data)>();
        var starts = new uint[names.Count];
        for (var i = 0; i < names.Count; i++)
        {
            var data = streams[names[i]];
            if (data.Length >= 4096) { big.Add((i, data)); continue; }
            var first = miniFat.Count;
            var count = Math.Max(1, (data.Length + 63) / 64);
            for (var k = 0; k < count; k++) miniFat.Add(k == count - 1 ? End : (uint)(first + k + 1));
            mini.AddRange(data);
            mini.AddRange(new byte[count * 64 - data.Length]);
            starts[i] = (uint)first;
        }

        // Sectors: 0 the allocation table, 1-2 the directory, 3 the small-stream table, then the mini stream, then big streams.
        var sectors = new List<byte[]>();
        var fat = new List<uint> { FatSector, 2, End, End };
        byte[] Sector() { var s = new byte[512]; sectors.Add(s); return s; }
        for (var i = 0; i < 4; i++) Sector();
        uint Place(byte[] data)
        {
            var first = (uint)sectors.Count;
            var count = Math.Max(1, (data.Length + 511) / 512);
            for (var k = 0; k < count; k++)
            {
                var s = Sector();
                Array.Copy(data, k * 512, s, 0, Math.Min(512, data.Length - k * 512));
                fat.Add(k == count - 1 ? End : (uint)(first + k + 1));
            }
            return first;
        }
        var miniStart = Place(mini.ToArray());
        foreach (var (entry, data) in big) starts[entry] = Place(data);

        for (var i = 0; i < 128; i++) BitConverter.GetBytes(i < fat.Count ? fat[i] : FreeSector).CopyTo(sectors[0], i * 4);
        for (var i = 0; i < 128; i++) BitConverter.GetBytes(i < miniFat.Count ? miniFat[i] : FreeSector).CopyTo(sectors[3], i * 4);

        void Entry(int index, string name, byte type, uint right, uint child, uint start, long size)
        {
            var s = sectors[1 + index / 4];
            var at = index % 4 * 128;
            var n = System.Text.Encoding.Unicode.GetBytes(name + "\0");
            n.CopyTo(s, at);
            BitConverter.GetBytes((ushort)n.Length).CopyTo(s, at + 0x40);
            s[at + 0x42] = type;
            BitConverter.GetBytes(NoEntry).CopyTo(s, at + 0x44);
            BitConverter.GetBytes(right).CopyTo(s, at + 0x48);
            BitConverter.GetBytes(child).CopyTo(s, at + 0x4C);
            BitConverter.GetBytes(start).CopyTo(s, at + 0x74);
            BitConverter.GetBytes((uint)size).CopyTo(s, at + 0x78);
        }
        if (names.Count > 7) throw new ArgumentException("Up to 7 streams.");
        Entry(0, "Root Entry", 5, NoEntry, 1, miniStart, mini.Count);
        for (var i = 0; i < names.Count; i++)
            Entry(i + 1, names[i], 2, i + 1 < names.Count ? (uint)(i + 2) : NoEntry, NoEntry, starts[i], streams[names[i]].Length);

        var header = new byte[512];
        BitConverter.GetBytes(0xE11AB1A1E011CFD0).CopyTo(header, 0);
        BitConverter.GetBytes((ushort)0x3E).CopyTo(header, 0x18);
        BitConverter.GetBytes((ushort)3).CopyTo(header, 0x1A);
        BitConverter.GetBytes((ushort)0xFFFE).CopyTo(header, 0x1C);
        BitConverter.GetBytes((ushort)9).CopyTo(header, 0x1E);
        BitConverter.GetBytes((ushort)6).CopyTo(header, 0x20);
        BitConverter.GetBytes(1u).CopyTo(header, 0x2C);
        BitConverter.GetBytes(1u).CopyTo(header, 0x30);
        BitConverter.GetBytes(4096u).CopyTo(header, 0x38);
        BitConverter.GetBytes(3u).CopyTo(header, 0x3C);
        BitConverter.GetBytes(1u).CopyTo(header, 0x40);
        BitConverter.GetBytes(End).CopyTo(header, 0x44);
        for (var i = 0; i < 109; i++) BitConverter.GetBytes(i == 0 ? 0u : FreeSector).CopyTo(header, 0x4C + i * 4);
        return header.Concat(sectors.SelectMany(s => s)).ToArray();
    }
}
