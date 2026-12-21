# Project File Tracker: Build Specification

Version: 0.4 (V1 build). Sections 21 to 27 record the decisions made since 0.1 and overrides earlier text where they differ.
Audience: AI coding assistant building the app
Owner: Prajwal S (single user, one Windows PC)

## 0. How to use this document

Every requirement has a status tag:

[CONFIRMED] The user approved this directly.
[PROPOSED] Suggested in design discussion, not yet approved. Build it as written and flag it in your summary.
[OPEN] Undecided. Do not guess. Leave a TODO that cites the question number in section 20, and ask the user.

## 1. Purpose

A Windows desktop app for one person. It organizes work by project. Each project has a real folder on disk. The app links to the files and folders inside that folder. It does not copy them.

The user does file work (open, save, add, rename, move) in Windows File Explorer. The app notices those changes and records them. For each project, the app keeps in one place: file and folder links, user notes, emails, dated events, tasks, a timeline, and general project notes.

Main reason for the app: structured file management for each project. [CONFIRMED]

## 2. Scope

### 2.1 In scope for v1
- Create, open, and list projects.
- On project save, create the project root folder and default subfolders on disk.
- Show files and folders by path, with name, size, and Windows timestamps.
- Detect renames, moves, deletions, and content changes. Log each one with a message.
- Ask the user to confirm ambiguous matches.
- Append-only user notes on projects, folders, files, emails, tasks, and events.
- A per-project timeline.
- Email entries. The user saves Outlook messages into the Emails folder by hand.
- Tasks with due dates, status, and linked files. A task schedule view.
- Dated events: inputs received, outputs given, Q&A submitted.
- A general project notes area (for example VM details, guidelines).

### 2.2 Out of scope for v1
- Copying files into app-managed storage.
- Creating, editing, or previewing file contents inside the app.
- Live Outlook or Microsoft Graph integration.
- Multiple users, login, server, network sync, or cloud.
- Editing or deleting existing notes.
- Editing any file's or folder's Windows timestamps.
- Gantt charts, task dependencies, resource planning.
- Any feature that deletes or moves user files on disk.
- "Share" (not yet defined, see Q7).

## 3. Platform and technology

- OS: Windows 10 or 11 desktop. [PROPOSED]
- Language: C#, on .NET. [PROPOSED]
- Runtime: latest .NET LTS available at build time. [OPEN, Q2]
- UI framework: WPF. [PROPOSED, Q1. WinForms is the alternative.]
- Database: SQLite file in the user's AppData folder, via Microsoft.Data.Sqlite or EF Core with SQLite. [PROPOSED]
- Live change detection while the app runs: System.IO.FileSystemWatcher, with debounce. [PROPOSED]
- File identity: NTFS file ID (volume serial number plus file ID), read through Win32 (GetFileInformationByHandleEx with FILE_ID_INFO, or GetFileInformationByHandle). Works for folders too, using FILE_FLAG_BACKUP_SEMANTICS. [PROPOSED]
- Content fingerprint: SHA-256 of file bytes. [PROPOSED]
- No network calls. Works offline.

## 4. Decisions the user has made

Treat these as fixed.

- Link to files; never copy them. [CONFIRMED]
- One person, one machine. [CONFIRMED]
- Open, save, and add files in Windows File Explorer. The app reflects them. [CONFIRMED]
- Files and folders keep their Windows timestamps, read-only. [CONFIRMED]
- Only user notes get a timestamp, set when saved. [CONFIRMED]
- Any folder or file can have user notes. [CONFIRMED]
- Timeline shows: when each item was created, what happened, and user notes with their time. [CONFIRMED]
- Renames, moves, or deletions found by the app are logged with a message and stay identifiable. [CONFIRMED]
- Matching: file ID first, then content hash. Ask the user to confirm ambiguous matches. [CONFIRMED]
- Changes found at next launch are labeled "detected at", never "happened at". [CONFIRMED]
- Email: manual, classic desktop Outlook. The user saves the message and adds a note. [CONFIRMED]
- New Project: enter details, save, and the app creates the required folders at the local path given in the project details. [CONFIRMED]
- Each project has general notes (VM details, notes, guidelines). [CONFIRMED]
- Project timeline, task schedule, and tasks are needed. [CONFIRMED]

## 5. Core concepts

Project: a named unit with a root folder on disk, a description, general notes, dated events, tasks, and a timeline.
Folder: a real folder under the project root, tracked by path and file ID.
File: a real file, tracked by path, file ID, size, timestamps, and content hash. Never copied.
Note: text the user writes and attaches to a project, folder, file, email entry, task, or event. Has a timestamp set when saved.
Event: one entry on the timeline. Has a kind, a time, and a time label (section 9).
Email entry: a file in the project's Emails folder, plus direction (Sent or Received), message date, and a note.
Task: title, due date, status, linked files, and notes.
Dated event: a user-entered date for inputs received, outputs given, or Q&A submitted.

## 6. Creating a project

1. The user chooses New Project.
2. Fields:
   - Name: required, unique within the app.
   - Local root path: required. Must exist and be writable.
   - Description: optional.
   - Project type: [OPEN, Q4].
   - General notes: optional. Stored as a note with target type Project.
3. On Save:
   a. Validate the fields.
   b. Create the root folder if it is missing.
   c. Create the default folders under the root: Inputs, Outputs, Q&A, Emails, Notes. [PROPOSED, Q5]
   d. If a folder already exists, use it. Never overwrite or delete it.
   e. Save the project and its folders. Record a "Project created" event.
   f. Open the project.
4. The user can add more folders later. Each new folder is also created on disk. [PROPOSED]

Errors: path missing, path not writable, name already used, path too long. Show a plain message. If folder creation fails partway, show the error and list what was created. Do not delete created folders automatically.

## 7. Showing files and folders

- Everything under the project root appears automatically, including items added through File Explorer.
- Each file row shows: name, folder, full path, size, Windows created time, Windows last modified time, number of notes, and latest note.
- Each folder row shows: name, full path, Windows created time, and number of notes.
- Timestamp labels: "Windows created" and "Windows last modified". Read only. Never written.
- Actions [PROPOSED]: open file in default app; show in Explorer; add note; view history.
- [OPEN, Q9] Can a project include files outside its root folder? If yes, how are they added?

## 8. Change detection and matching

### 8.1 Data kept per tracked file
CurrentPath, VolumeSerial, FileId, SizeBytes, WindowsCreatedUtc, WindowsModifiedUtc, Sha256, Status (Present or Missing), LinkedAt, LastSeenAt.

### 8.2 When it runs
- Full scan at app launch, in a background thread. The UI stays responsive.
- While running: FileSystemWatcher events, debounced. Wait until the file is no longer being written before reading it.

### 8.3 Ignored names [PROPOSED, Q11]
- Names starting with "~$" (Office lock files).
- Names ending in ".tmp".
- Thumbs.db and desktop.ini.
Ignored items are not tracked and create no events.

### 8.4 Matching steps

Step A. Scan the project root recursively. Build the current list: path, VolumeSerial, FileId, size, last-write time.

Step B. For each stored file whose path is not on disk, look for a match:
1. Same VolumeSerial and FileId, and not already matched. If there is exactly one, treat it as renamed or moved. Update CurrentPath. Log "Renamed" (name changed) or "Moved" (folder changed), labeled "Detected at". No confirmation needed.
2. If there is no FileId match, find on-disk files with the same SHA-256. Compute hashes only for candidates, and only when needed. If there is exactly one candidate, do NOT auto-link. Create a MatchPrompt. [PROPOSED interpretation of "ambiguous", Q10]
3. If there is more than one candidate under either rule, create a MatchPrompt listing all candidates. Do not link any of them.
4. If there is no candidate, set Status = Missing. Log "Missing", labeled "Detected at". Keep the record. Never hard-delete it.

Step C. For each on-disk file that is not tracked: if it matches a Missing record under step B, handle that match. Otherwise create a new tracked file and log "Added", labeled "Detected at".

Step D. For each tracked file still at its stored path:
- If FileId changed but the path is the same, this is usually a save-by-replace from Word or Excel. Update FileId and hash. If content changed, log "Modified". Do not prompt.
- If last-write time or size changed, update the record and log "Modified" with the new Windows modified time, labeled "Detected at".
- If nothing changed, log nothing.

Step E. Folders follow the same rules, using FileId. Hash does not apply to folders. Ambiguous folder matches go to a MatchPrompt. [PROPOSED]

### 8.5 Edge cases
- Copy (new FileId, same content, original still present): the copy is Added. It is not linked to the original.
- Copy, then delete the original while the app is closed: the original is Missing, the copy is Added, and the hash match creates a MatchPrompt for the user to confirm.
- Move to another drive: VolumeSerial and FileId both change. Treat it as Missing plus Added. The hash match creates a MatchPrompt.
- Edit content in place: same path, same FileId. Log "Modified".
- Renamed while closed and then edited: FileId still matches (step B.1). Link it and log "Renamed" plus "Modified".
- File replaced by a save-as-new from Word or Excel: path is the same, FileId changes. Use step D.
- Locked file or access denied: skip it, log a warning event, retry at the next scan.

### 8.6 MatchPrompt flow
The dialog shows:
- The Missing record: old path, last seen time, size, Windows last modified time.
- The candidate list: path, size, Windows last modified time, and the reason it was suggested.
- Buttons: "Same file, link it", "Not the same, keep Missing", "Decide later".
The result is logged as "Match confirmed" or "Match rejected", labeled "Recorded at". Pending prompts stay in the list until answered.

## 9. Timeline

One ordered list per project. Newest first by default. Filter by item, by kind, and by date range.

Each entry shows: time, time label, kind, item, summary, and details (for example, old path and new path).

Time labels:
- "Detected at": the app found the change (renames, moves, deletions, modifications, and additions found by scanning).
- "Recorded at": the user did something in the app (note saved, task created, match confirmed).
- "Entered date": a date the user typed in (inputs received, outputs given, Q&A submitted).
- "Windows created" and "Windows modified": file system times, shown as facts.

Rule: never use "happened at" for a detected change.

Suggested event kinds: ProjectCreated, FolderAdded, FolderRenamed, FolderMoved, FolderMissing, FileAdded, FileRenamed, FileMoved, FileModified, FileMissing, MatchPrompted, MatchConfirmed, MatchRejected, NoteAdded, NoteCorrected, EmailAdded, TaskCreated, TaskEdited, TaskCompleted, DateEntered, ScanWarning.

Timeline entries are never edited or deleted. [PROPOSED]

## 10. Notes

[PROPOSED, Q3. The user has not yet explicitly confirmed this.]

- Notes are append-only: no edit and no delete in v1.
- A note's time is set when it is saved. It is labeled "Recorded at".
- A correction is a new note with CorrectsNoteId set to the original. It displays as "Correction to note from {date}". The original stays visible.
- Notes can attach to: project, folder, file, email entry, task, or dated event.
- Notes appear on their item and on the timeline.

## 11. Emails (manual in v1)

Workflow:
1. In classic Outlook, the user saves the message (.msg or .eml) into the project's Emails folder.
2. The app detects the file and creates an email entry.
3. The user sets the direction: Sent or Received. [PROPOSED]
4. Message date: read from the file if possible, otherwise entered by the user. [OPEN, Q6]
5. The user adds a note, for example a summary.
6. Email entries appear in the Emails tab and on the timeline.

Parsing notes:
- .eml is plain text. Headers (Date, From, To, Subject) can be read directly.
- .msg is an OLE compound file. Parsing it needs a library such as MsgReader. Add the library only if Q6 is answered yes.

The app never sends email in v1.

## 12. Tasks and task schedule

Task fields: Title (required), Description, Due date (optional), Status (Not started, In progress, Done) [PROPOSED], Linked files (zero or more), Recorded at, and Notes.

Task edits are allowed. Each change logs a "TaskEdited" event showing the old and new values. [PROPOSED, Q14]

Task schedule view: all project tasks sorted by due date. Overdue tasks are highlighted. Filter by status. [PROPOSED]

No dependencies and no Gantt chart in v1.

## 13. Dated events and progress

The user tracks three dates: Inputs received, Outputs given, and Q&A submitted.

Store each one as an event with: kind, entered date, recorded-at time, optional note, and optional linked file.

[OPEN, Q4] Fixed milestone fields (tender) or a flexible event log (engineering)? Until answered, build a flexible dated-event list. [PROPOSED]

Progress [OPEN, Q8]: the user has not defined it. Options include percentage of tasks done, a manual percentage, or a stage list. Do not build it until answered.

## 14. Data model (suggested)

Names are suggestions. Store all times in UTC and display local time.

Project: Id, Name, RootPath, Description, ProjectType (nullable), CreatedRecordedAt
Folder: Id, ProjectId, RelativePath, CurrentPath, VolumeSerial, FileId, Role (Default or Custom), Status (Present or Missing), LinkedAt
TrackedFile: Id, ProjectId, FolderId, CurrentPath, FileName, VolumeSerial, FileId, SizeBytes, WindowsCreatedUtc, WindowsModifiedUtc, Sha256, Status (Present or Missing), LinkedAt, LastSeenAt
EmailEntry: Id, TrackedFileId, Direction (Sent or Received), MessageDateUtc (nullable), DateSource (Parsed or UserEntered)
Note: Id, ProjectId, TargetType, TargetId, Body, RecordedAtUtc, CorrectsNoteId (nullable)
Event: Id, ProjectId, TargetType, TargetId, Kind, TimeLabel (DetectedAt, RecordedAt, EnteredDate), EventTimeUtc, RecordedAtUtc, Summary, DetailsJson
MatchPrompt: Id, ProjectId, MissingTrackedFileId, CandidatePath, CandidateVolumeSerial, CandidateFileId, CandidateSha256, Reason, Status (Pending, Confirmed, Rejected), CreatedAt, ResolvedAt
Task: Id, ProjectId, Title, Description, DueDateUtc (nullable), Status, RecordedAtUtc
TaskFileLink: TaskId, TrackedFileId

Rule: notes and events are never updated or deleted.

## 15. Screens

Main window:
- Left: project list and a New Project button.
- Right: the selected project, with tabs:
  - Overview: description, general notes, dated events, progress (once defined).
  - Files: folder tree and file list, with columns as in section 7.
  - Emails: email entries.
  - Tasks: task schedule.
  - Timeline.
- Detail pane for the selected file or folder: path, Windows times, notes, an add-note box, and a Correct button on each note.
- Pending match prompts: a badge or banner on the project.

Dialogs: New Project; Match confirmation (section 8.6); Add or correct note; Add dated event; Add or edit task.

## 16. Safety rules

- Never write to, rename, move, or delete a user file or folder. Exception: create the default and custom folders during project setup and when the user adds a folder in the app. [PROPOSED]
- Never change a file's or folder's Windows timestamps.
- Removing a project from the app never deletes files on disk. Only the app's record is archived or removed. [PROPOSED, Q12]
- Missing records are kept and never hard-deleted.
- Notes and timeline entries are never edited or deleted.
- Locked or unreadable files: skip, log a warning, retry at the next scan. Never crash.
- Handle paths longer than 260 characters. Enable long path support. [PROPOSED]
- If the project root is on a network drive, show a warning that file identity may be unreliable. [PROPOSED]
- The database is unencrypted in v1, and project notes such as VM details may contain passwords. Show a note in the UI about this. Ask before adding encryption. [OPEN, Q13]

## 17. Acceptance tests

Write a unit test for each case.

1. Creating a project creates the root and the five default folders at the given path, and logs a "Project created" event.
2. A file added in File Explorer appears after the next launch scan, and within a short delay while the app is running.
3. With the app closed, rename a file. On next launch: the file shows the new name, its notes are kept, and the timeline shows "Renamed", labeled "Detected at".
4. With the app closed, move a file to another folder on the same drive. Same result, logged as "Moved".
5. With the app closed, delete a file. On next launch: Status is Missing, the timeline shows "Missing", labeled "Detected at", and the record is still there.
6. With the app closed, copy a file to a new name and delete the original. A prompt appears, and nothing is linked until the user confirms.
7. Save a Word document in place. The file stays linked, the timeline shows "Modified", and no note is created automatically.
8. Add a note: the time is set and shown, and no edit control exists. A correction creates a new note linked to the old one, and both are visible.
9. After any app action, no file's or folder's Windows timestamps have changed. Verify by reading the times before and after.
10. An ambiguous match creates a prompt and changes no link until the user answers.
11. The timeline shows the correct label on every entry type, and no entry says "happened at".
12. An email saved in the Emails folder appears as an entry, and its direction and note can be set.
13. Removing a project does not delete any file on disk.

## 18. Build order

Phase 1: project model, SQLite, New Project, default folders, read-only file and folder list.
Phase 2: append-only notes, and the timeline for project, folder, and note events.
Phase 3: file ID and hash storage; launch scan; rename, move, delete, and modified detection with "Detected at" labels.
Phase 4: MatchPrompt flow.
Phase 5: FileSystemWatcher live updates.
Phase 6: email entries.
Phase 7: tasks and task schedule.
Phase 8: dated events; progress and project type once answered.
Phase 9: share, once defined.

## 19. Coding notes

- Keep services small and separate: ProjectService, ScanService, MatchService, NoteService, TimelineService, TaskService.
- Keep all matching logic in one class. Test each rule in section 8.4 and each edge case in section 8.5.
- Do not add a NuGet package unless it is named in your summary.
- For any OPEN item, leave a TODO that cites its question number.
- Use plain UI text. Avoid jargon in labels.
- Do not add features that are not listed here. Ask first.

## 20. Open questions

Answer these before building the affected part. Numbers match the tags above.

Q1. WPF or WinForms? (Proposed: WPF)
Q2. Which .NET version? (Proposed: latest LTS)
Q3. Confirm that notes are append-only, with no edit and no delete.
Q4. Project type: tender, engineering, or other? Dated events: fixed milestones or a flexible log?
Q5. Confirm the default folders: Inputs, Outputs, Q&A, Emails, Notes.
Q6. Email: read the date and direction from .msg or .eml files automatically, or enter them by hand?
Q7. What does "share" mean: export a project package, or send files out?
Q8. How is progress measured?
Q9. Can a project include files outside its root folder?
Q10. Confirm: a hash-only match always needs user confirmation.
Q11. Confirm the ignored names in section 8.3.
Q12. Confirm: removing a project never deletes files on disk.
Q13. Is an unencrypted notes database acceptable, given that VM details may contain passwords?
Q14. Confirm: task edits are logged to the timeline.

## Version history
0.1: First draft, compiled from design discussion. Update after open questions are answered.
0.2: Added section 21.

## 21. Decisions for V1

### 21.1 Answered by the user
- Q4: Project type is Engineering.
- Q5: Folders exist in File Explorer. The app holds reference notes saying what each is and its related info.
- Email: many mails per project, split into sections, shown with replies as a timeline.
- Q6: Mail details are not read automatically. They are entered by hand and stored with a note.
- Q7: Share is deferred.
- Q8: Progress is a percentage, from tasks and milestones.

### 21.2 Defaults used in the build, not yet confirmed [PROPOSED]
- Q1 WPF. Q2 .NET 10.
- Q3 All notes, including general and folder notes, are append-only with corrections. The latest note is shown as "About this folder".
- Q5 The default Notes folder is still created.
- Q8 A milestone has a share of the project. It earns that share in proportion to its finished tasks, or all of it when marked reached. With no milestones, progress is the share of tasks done.
- Email sections are defined per project, each with a folder under Emails. A section can also be picked by hand; the file is never moved.
- Replies are linked by hand ("Reply to"). The app does not send mail.
- Q9 Only items inside the project folder. Q10, Q11, Q12, Q14: yes.
- Q13 Database not encrypted; the screen says not to store passwords in notes.
- If a file is renamed and a new one takes the old name, the app asks before notes move.
- If the project folder is not found, nothing changes; the user can locate it.
- Items waiting for a match answer are not tracked and cannot have notes yet.
- A missing item whose name reappears at the old path also asks.
- Wrong dated events are corrected by a new entry; the original stays.
- Typed dates are stored as plain dates.
- The database is backed up at each launch; the 14 newest copies are kept.
- Files stored only in the cloud (online-only) are not hashed, so nothing is downloaded.

### 21.3 Technical
- No NuGet packages. SQLite is used through winsqlite3.dll, included in Windows 10 and 11. Tests use a small console runner instead of a test framework.

### 21.4 Not in V1
- Share (Q7).

## 22. Project template (0.3)

Requested by the user: every project is created from a standard folder template. [CONFIRMED]

Build choices [PROPOSED]:
- The template is a folder the user picks in New Project; the last one used is remembered. It can be edited without changing the app.
- Its folders and files are copied into the new project. Names are kept exactly. Existing files are never overwritten. Lock files and Thumbs.db are not copied.
- With a template, the five default folders are not created.
- The highest folder whose name ends in "Correspondence" (or is "Emails" or "Mails") is the mail folder. Its subfolders become email sections. If there is none, an Emails folder is added.

## 23. Switching template folders on and off (0.4)

Requested by the user: most projects do not need all folders, so there must be a setting to enable and disable folders. [CONFIRMED]

Build choices [PROPOSED]:
- "Template folders" stores the usual choice per template. New Project can change it for one project, with an option to remember it.
- Switching a folder off also leaves out its subfolders and files. Switching one on also switches on the folders above it.
- Folders new to the template are on by default.
- The mail folder and the folders above it are always created.
- The choice applies when a project is created. It never removes folders from existing projects.

## 24. V2: the project file explorer (0.5)

Requested by the user: the final goal is a file explorer for projects. Start V2, with a simple and beautiful interface. [CONFIRMED]

Build choices [PROPOSED]:
- The main screen is a file explorer: projects and folders on the left, back, forward, up and an address bar, a file list, and a panel with facts, notes and history for the selected item.
- Overview, Emails, Tasks, Progress and Timeline stay as tabs beside Files.
- Search covers names of projects, folders and files, notes, mails, tasks, milestones and dates. It does not read inside files.
- Right-click offers open, show in Windows Explorer, copy path or name, notes, history, new folder and match review.
- V2 only browses. Section 16 is unchanged: the app does not rename, move or delete user files. Doing so in the app is a later stage (V3) and needs the user's decision.
- The database is unchanged from V1.

## 25. The mind map (0.6)

Requested by the user, with a picture of a tree drawn as branches: simpler than File Explorer; the file explorer as a mind map with branches; no "+" buttons; only the main project opens and closes; all files and folders visible; a left panel with all details and notes. [CONFIRMED]

Build choices [PROPOSED]:
- The mind map replaces the file list of section 24. Back, forward, up, the address bar and the project tree are removed.
- Projects are stacked in name order. The first is open at start; the others are closed and show how many items they hold.
- Inside an open project every folder and file is on the map, folders first. Missing items are faded and listed last.
- The left panel shows the selected item: details, actions, notes and history.
- A box above the tabs chooses the project for Overview, Emails, Tasks, Progress and Timeline.
- The database is unchanged. Section 16 is unchanged.

## 26. File tools (0.7)

Requested by the user with a picture of File Explorer's toolbar: tools across the top. Ticked: New, the cut/copy/paste group, Details. Crossed out: Sort, View, the "…" menu. [CONFIRMED]

This replaces, for these tools only, the rule in section 16 that the app never writes to, renames, moves or deletes a user file or folder, and the matching items in section 2.2.

Build choices [PROPOSED]:
- New (folder, Word, Excel, text file, project), Cut, Copy, Paste, Rename, Delete and Details.
- Nothing is written over. A taken name gets a new one.
- Delete moves to the Windows Recycle Bin after a question. Drives without a Recycle Bin are refused.
- Renames and moves made in the app move the records too, so notes and history stay. Timeline entries say "in the app".
- Moving between projects is refused, because notes belong to one project. A project's own folder cannot be renamed, moved or deleted.
- File contents are still never edited, timestamps never changed, and records, notes and timeline entries never deleted.
- Share is not built (open question Q7).

## 27. Overview, tasks and progress (0.8)

Requested by the user: improve the Overview, Tasks and Progress tabs after research. [CONFIRMED]

Build choices [PROPOSED]:
- Overview: four tiles (progress, open tasks, next milestone, mails) and a "Needs attention" list: open tasks late or
  due within 7 days, late milestones, milestones whose tasks are all done, and mails without date or direction.
- Tasks: a quick box adds a task from its title. The list is grouped Overdue, Today, Next 7 days, Later, No due date,
  Done, Cancelled. A tick box marks a task done. Status changes are logged as task edits.
- A task can be cancelled instead of deleted. It stays in the records and the history, does not count for progress,
  is never overdue, and can be restored.
- Progress: "planned by today" is the sum of the shares of milestones whose target date has come. The project is
  behind when progress is lower than that. With no target dates there is no plan. A milestone is Late when its target
  date has passed and it is not reached. Q8 is unchanged: partial credit from finished tasks.
- Gantt charts, dependencies and resource planning stay out of scope (section 2.2).

## 28. Simpler tasks, time logging and all projects (0.9)

Requested by the user after using 2.9 [CONFIRMED]:
- Changing a task's status must be easy, without an edit button and a popup window.
- A task can be deleted outright instead of cancelled. The deletion is shown on the timeline.
- The "More…" button on the Tasks tab is removed.
- Tasks can be grouped, and there are more statuses. Features stay light.
- Time logging: a task is started and ended, the start and finish times are noted, and the hours are logged in the
  project. The Overview shows the tasks worked on this week or month, and the hours spent, for the selected project or
  for all. A task made with no project selected is logged in the overall list (general tasks). A web timesheet and
  utilization tool the user built before is the reference.

This replaces, for tasks and time entries only, the rule that records are never hard-deleted (section 2.2 and
section 27, "A task can be cancelled instead of deleted").

Build choices [PROPOSED]:
- Statuses: Not started, In progress, Waiting on others, On hold, Done. Waiting and On hold are open. Tasks cancelled
  in 2.9 keep their status, are shown under Cancelled and can be deleted; Cancelled is no longer offered.
- The task list works like a to-do app: a quick box, a tick box, a status chip that opens the statuses with one click,
  a star for important tasks, and a play button. Groups (Due date, Status, Group, Milestone or Project, None) fold;
  Done folds by default. The panel on the right changes the selected task in place and saves at once.
- A group is a free name on a task, with the names used so far offered.
- General tasks have no project, no milestone and no linked files. Notes need a project, so a general task uses its
  description. They are shown, and added, when the project box says All projects.
- Delete asks first. The task's file links go; its notes, timeline entries and logged time stay. The timeline entry
  records what the task was: status, due date, group, description and the time logged on it.
- The timer runs on one task at a time. Starting it sets the task in progress and stops a timer on another task.
  Done, Waiting, On hold or Not started stops it. A run under a minute is not logged. A run over 10 hours asks for the
  real end time. The timer keeps running when the app is closed. When a task is first started and when it is done are
  stored on the task.
- Time can also be entered by hand: for a task, for a project without a task, or for general work. An entry can be
  deleted; the deletion is on the timeline. Logging and deleting time are timeline entries ("Time logged").
- Utilization is the time logged divided by the working time of the period: the hours of a working week (40 unless
  changed) spread over Monday to Friday. Periods: this week (Monday start), last week, this month, last month.
- The Overview has a fifth tile (time this week) and a Time spent card: total, utilization bar, time per task, Log time,
  and Copy, which copies one row per entry (date, project, task, hours, note) for Excel or a timesheet.
- With All projects, the Overview shows tiles across everything, what needs attention in every project, each
  project's progress and the time across everything; the Tasks and Timeline tabs show every project and general tasks.
- Progress shows the time logged per milestone; tasks can be ticked off and added from the milestone panel.
- The database is upgraded on first start of 3.0 (the Task and Event tables accept no project). A copy of the old
  database is kept next to it as `tracker-before-3.0.db`.
- Billing, rates, approvals and invoices stay out of scope.

## 29. Timesheet (1.0)

Requested by the user after using 3.0 [CONFIRMED]: use the timesheet and utilization tool the user built before (a web
app, uploaded as a zip) as the reference for task and time logging.

What the reference has, and what was taken [PROPOSED]:
- A timer that can be discarded and given an earlier start: taken. Discarding asks first and is a timeline entry.
  An earlier start cannot be in the future, more than 24 hours ago, or inside time already logged with a start and end.
- Manual entries with a start and end time: taken, as a span typed in the time field (9:00-10:30, past midnight too).
- A month calendar with the hours of each day and the entries of the chosen day: taken (Timesheet tab, Month).
- A year grid of days coloured by the hours logged, and a table of each month's working days, target hours, hours
  logged, utilization and accumulated utilization: taken (Timesheet tab, Year). Target hours come from the working
  week (Monday to Friday), not from fixed working days per month.
- A week view: taken as a classic timesheet, tasks by day with day totals and working time.
- History with a date and project filter, and delete: the Timesheet's entry list, filtered by period and day, with
  the project from the project box.
- CSV export: covered by Copy (tab-separated rows paste into Excel in any language). No file is written.
- Not taken: project codes and activity codes, billable or internal, JSON backup and import (the app keeps its own
  database and backups), and the AI assistant (the app makes no network calls).
- Holidays and leave are not taken off the working time. Open whether they are needed.

## 30. Excel export and the look (1.1)

Requested by the user after using 3.1 [CONFIRMED]: export the timesheet to Excel, as the reference tool exported its
time; follow the Windows light or dark setting; a full upgrade of the look, with a style document.

- Export [PROPOSED]: the reference wrote CSV of this week, of everything, or of a range. The app writes an .xlsx
  workbook instead, so that dates, hours and sums arrive as real values in any language of Excel. Periods: the week,
  month or year shown, the chosen day, all time logged, or two dates chosen. Sheets: Summary, Entries, Grid (tasks by
  day, up to 31 days), By task, By day, By month (when more than one month). Written by the app itself (no package).
  Saved where the user says, starting in Documents; a name already taken is refused, because the app never overwrites
  a file. Copy as tab-separated rows stays, in the Export menu.
- Light and dark [CONFIRMED]: follows the Windows app mode, live. A choice of as Windows is set, light or dark, kept
  in `theme.txt` next to the database. The title bar follows. The date box and its calendar are the app's own and
  follow too; message boxes and the Save as window keep the Windows look.
- The look [PROPOSED]: first "Drafting table". The user then shared pictures of their saved pins and asked for
  something neater and cleaner, so it became "Drawing office" (paper, graphite, a red pen, a serif). The user then
  said white was right but the warm, brown look felt like an old tool, and asked for an engineer's feel: solid,
  like a steam plant or a pipeline, with more fonts, card styles and folder looks. So it became "Pipeline": a steel
  rail, white panels on cool grey (slate in dark), one process blue, colour kept for state as on a control-room
  screen, Barlow (sign and gauge fonts) and IBM Plex Mono shipped with the app under the SIL Open Font License,
  the map drawn as a pipe network with the way to the chosen item lit, progress as a pipeline of milestones, gauge
  tiles with an alarm band, new folder and file pictures. Described in `docs/ui_style.md` with every colour in both
  themes, the type scale, spacing, corners, parts and rules. Text meets 4.5 to 1 in both themes. The same guide is
  kept as a design system page.
- Sidebar [PROPOSED]: the screens move from tabs to a sidebar with a count on each (Ctrl+1 to Ctrl+7). Places hides
  itself below 1240 pixels of window width so the map keeps its room.
- Still open: whether holidays and leave come off the working time; whether exports need project or activity codes.
