# Engineering_Project_FileExplorer
Makes, tracks and handles project files and folders for local management.

## Project File Tracker

A Windows app for one person. It links to the files in each project folder and records what happens to them.
It changes your files only when you ask it to with the toolbar: nothing is ever written over, and deleting
goes to the Recycle Bin.

Version 3.2. What each version changed is in `CHANGELOG.md`; the version is shown in the window title.

## Build and install
1. Install the **.NET 10 SDK** (x64) if it is not installed.
2. Double-click `build.cmd`. It runs the tests, then builds the app.
3. Start `publish\ProjectFileTracker.exe`. It offers to install the app:
   - It is installed for you only, so no administrator rights are needed
     (into `%LOCALAPPDATA%\Programs\Project File Tracker`).
   - Choose the **Projects folder**: new projects are created there. A project you open from an existing folder
     stays where it is. You can change it later with **Projects folder…** at the bottom of the window.
   - A Start menu entry is added, and a desktop shortcut if you tick it.
   - **Run without installing** opens the app from where it is, as before.
4. From then on, start the app from the Start menu or the desktop.

To update, build again and start `publish\ProjectFileTracker.exe`: it installs the new version in place of the old one.
Close the app first. To uninstall, use Windows **Settings → Apps → Installed apps → Project File Tracker → Uninstall**.
Uninstalling removes only the program: your project folders and the app's notes, history and settings are kept, so they
come back if you install it again.

If the build fails, send `build-log.txt`.

## First use
1. **New project**: name it, choose its folder, and choose the **template folder** (unzip it first).
   The template's folders and starter files are copied, and the app remembers the template for next time.
   Its `... Correspondence` folder holds the mails, and that folder's subfolders become the mail sections.
   **Template folders…** (bottom right) sets which folders you normally need. **Choose folders…** in the
   New project window changes it for one project. The mail folder is always created.
   Without a template you get Inputs, Outputs, Q&A, Emails and Notes.
   **Already have a project folder?** Use **New → Existing project folder…** (or **Open existing project folder…**
   on the welcome screen). Choose the folder and a name; nothing on disk is created, copied or changed. Its folders
   and files appear on the map after the first check. A folder called `... Correspondence`, `Emails`, `Email`, `Mails`
   or `Mail` becomes the mail folder, and its subfolders the mail sections.
2. **Map**: the main screen shows your projects as a mind map (see below). Select a folder and write a note saying what it is.
3. **Emails**: a timeline of the project's mails. Sent mails are green bubbles above the line, received mails teal
   bubbles below it, with the date and subject above each bubble and your latest note inside. Click a bubble to open
   the mail; its details and notes show on the right.
   - **Getting mails in**: save them from Outlook into the mail folder (usually `Emails`). They appear by themselves
     within a few seconds. Or use **Add mail…** to copy saved mails in.
   - **Mail details**: the app reads the subject, date, sender and receiver from the mail (.msg and .eml) for you to
     check, and you set Sent or Received. Use **Set mail details…** in the panel on the right, or under **More**.
   - **Sections** (optional): sort mails by topic or by who they are with, for example Client or Supplier. Each section
     is a folder inside the mail folder. **More → New section…** makes one; the list at the top left then shows one
     section at a time. Without sections, all mails are shown together. Each section has one of 12 colours, chosen
     when it is made or later under **More → Section colour…**; a mail's dot and bubble on the timeline take its
     section's colour.
   - **Sent or received** is offered from the section or folder name (Sent, Sent items, Outbox → Sent; Inbox,
     Received → Received) or from your own address. Check it before saving. **Reply to** links a mail to the
     earlier mail it answers.
   - If the mail folder was deleted or renamed outside the app, a folder on disk called `Email`, `Emails`, `Mail`,
     `Mails` or `... Correspondence` is used instead. **More → Choose mail folder…** points the app at any other folder.
4. **Overview**: the project at a glance. Five tiles show progress, open tasks, the next milestone, mails and the
   time spent this week; click one to open its screen. **Needs attention** lists tasks that are late or due within a
   week, late milestones, milestones whose tasks are all done, and mails without details. Click a line to open it.
   **Time spent** shows the hours logged this week, last week, this month or last month, how much of your working
   time that is, and on which tasks. **Timesheet** opens the Timesheet screen (see 7). General
   notes and dates (inputs received, outputs given) are below. With **All projects** in the project bar, the
   Overview shows every project, what needs attention anywhere and the time across everything.
5. **Tasks**: type a title in the box at the top and press Enter (Ctrl+N goes to the box). Tick a task's box (or
   press Space) when it is done. Click its status to change it: Not started, In progress, Waiting on others, On hold
   or Done. Click the star to mark it important. Group the list by due date, status, group, milestone or project;
   click a group's name to fold it. The panel on the right changes the selected task as you type: title, status,
   due date, group, milestone, description, linked files and notes. **Delete task** removes a task after a question;
   the deletion stays on the timeline and its logged time stays.
   - **Time**: press the play button on a task to start the timer, and stop it when you are done. The time is
     logged on the task with its start and end. Only one timer runs at a time, and the top bar shows it wherever you
     are, with buttons to stop it, to change when it started, and to discard it. **Log time…** enters time by hand,
     also for a meeting that is not a task. Enter a length (1:30, 1.5 h, 45 min) or a span of the day (9:00-10:30).
   - **General tasks**: with **All projects** in the project bar, the list shows every project's tasks and the
     general tasks, which belong to no project (a timesheet, a course). New tasks there go to General unless you
     choose a project.
6. **Progress**: add milestones with a share in percent, then give tasks a milestone. Each milestone has a card
   with its own bar, the time logged on its tasks and where it stands: Not started, Under way, Due soon, Late, Ready
   to mark reached or Reached. Tick or add its tasks in the panel on the right.
   When milestones have target dates, the big bar has a mark for what was planned by today (the shares of
   the milestones due by then), and the app says whether the project is on track or how far behind.
7. **Timesheet**: the time logged, as a week (tasks by day, with the totals of each day), a month (a calendar with
   the hours of each day) or a year (every day as a small square, and the utilization of each month: time logged
   against the working time, also for the year so far). The arrows and **Today** move between periods. Click a day to
   see its entries below, and delete a wrong one there. **Log time…** logs on the chosen day. **Export** saves the
   period, the chosen day, all time or dates you choose as an Excel workbook (summary, entries, tasks by day, and
   time per task, day and month); it never overwrites a file. Export also copies the entries as rows for pasting.
   Working time is your working week spread over Monday to Friday; holidays and leave are not taken off.
8. **Review matches** appears at the top when the app is not sure two files are the same.

## Light and dark
The app follows Windows (Settings, Personalization, Colors, "Choose your app mode") and switches when Windows does.
To choose yourself, click the button at the right of the top bar (sun or moon): as Windows is set, light or dark.
The look is described in `docs/ui_style.md`.

## The toolbar
- **New**: a folder, Word document, Excel workbook or text document in the selected folder, a new project, or an existing project folder.
- **Cut, Copy, Paste**: act on everything selected, and work with File Explorer too, so you can copy in one and paste in the other.
  A name already in use gets a new one ("name - Copy", "name (2)"). A folder of many small files (up to 1 GB) is
  copied several files at a time, which is much faster; the line at the bottom counts the files. Larger copies use
  Windows' own copy with its progress window. A file that cannot be copied (open in another program, say) is handed
  to Windows' copy, which asks what to do.
- **Rename** (one item) and **Delete** (one or several): for files and folders. Notes and history stay with the item.
  Delete uses the Recycle Bin; on network and USB drives, which have none, the app will not delete.
- Moving between two projects is not allowed, because notes belong to one project. Copying is.
- **Details**: shows or hides the panel on the right. **Places** (Alt+Shift+L) shows or hides the Places panel.
  Both show on the Map screen only. Places hides itself when the window is narrower than 1240 pixels, so the map
  keeps its room.

## Tabs and the project bar
- The screens are tabs at the top: Map, Overview, Emails, Tasks, Progress, Timesheet and Timeline. Ctrl+1 to
  Ctrl+7 open them. In a window narrower than 1240 pixels only the open tab shows its name.
- Each tab shows a count: matches to confirm on the Map, mails on Emails, open tasks on Tasks, how far the
  project is on Progress. A count is orange when something needs you (late tasks, mails without details, behind plan).
- The timer, search (Ctrl+F) and the light or dark button are on the right of the top bar. "In all projects" or
  "In this project" shows while you search.
- The project bar is the first card on every tab. It names the project shown; click the name to choose another
  project, or **All projects** at the top of the list. Under the name are the project's facts, and a notice when
  something needs a look (a folder not found, matches to confirm). The tab's own buttons are on its right: on the
  map, the toolbar.

## Places
- The panel on the left lists Desktop, Downloads, Documents, Pictures and the drives, with how much each drive has
  free. Click one to see what is in it:
  folders first, then files with the newest first. Double-click a folder to go in, ↑ to go up, a file to open it.
- Drag a file or folder from it onto a folder of the map to copy it there. Or select a folder on the map, then
  right-click the file → **Copy into "folder"**. The original stays where it is, and nothing is written over.
- Files dragged in from File Explorer onto a folder of the map are copied the same way.

## The mind map
- Every project is a branch. Inside an open project, all its folders and files are shown; folders have no open or close buttons.
- Click a closed project to open it. Click it again, or click its arrow, to close it.
- Click a folder or file to see its details, **Notes**, **History** and **Preview** on the right. Double-click opens it in Windows.
- **Preview** shows the selected file as File Explorer's preview pane does, with the preview programs installed in
  Windows (Word, Excel, PDF, pictures, text). Web pages and shortcuts are not previewed. The file is only read, and it
  is let go before the app renames, moves or deletes anything.
- Right-click for Open, Show in Windows Explorer, Copy path, Add note, View history and New folder.
- Right-click → **Show more options** (or Shift+right-click, or Shift+F10) opens File Explorer's own right-click menu
  for the selected items of one folder: Open with, Send to, Copy as path, Properties, and what other programs add,
  such as 7-Zip. **Properties** and **Copy as path** are also in the app's own menu. Those are done by
  Windows and those programs. Cut, Paste, Rename, Delete and Share are left out of it: the app does the first four
  itself, so that notes stay with their items, and it does not share.
- Items deleted outside the app are hidden from the map; the project shows "N missing hidden". Right-click the project →
  **Show missing items** to see them again, with their notes and history. **Hide missing items** hides them.
- **Remove a project from the app**: right-click the project → **Remove project from app…** (also in the details panel
  and on the Overview screen). The project folder and its files stay on disk; the project is only no longer shown in the app.
- **Drag and drop**: drag a file or folder (or several selected ones) onto a folder of the same project to move it
  there. Hold **Ctrl** while dropping to copy instead. The folder under the mouse lights up; where a drop is not
  possible, the cursor shows a no-entry sign and the line at the bottom says why. **Esc** cancels. As with Paste,
  Windows does the move, nothing is written over, and notes and history go with the item. Moving into another project
  is refused (copy with Ctrl instead).
- Drag empty space to move around. The wheel scrolls, Shift+wheel scrolls sideways, Ctrl+wheel zooms.
- The project bar chooses the project: the map shows only that project, and the other screens show it too.
  Choose **All projects** at the top of its list to see every project on the map.
- Search looks through file names, folder names and notes, in all projects or this one. It does not read inside files.
- **Select several**: Ctrl+click adds or removes one file or folder; Shift+click selects everything from the last
  clicked item to this one (Ctrl+Shift+click adds that range). Shift+Up/Down extends from the keyboard, Ctrl+A selects
  every file and folder of the project, Esc goes back to one. Items of one project only. Cut, Copy and Delete act on
  all of them; the details panel shows how many are selected.

| Key | Does |
|---|---|
| Arrow keys | Move along the branches |
| Space or Enter on a project | Open or close it |
| Enter on a file or folder | Open it |
| Ctrl+click, Shift+click | Select several files and folders |
| Shift+Up, Shift+Down | Extend the selection |
| Ctrl+A | Select every file and folder of the project |
| Esc | Back to one selected item |
| Ctrl+X, Ctrl+C, Ctrl+V | Cut, copy, paste |
| Drag onto a folder, Ctrl+drag | Move there, copy there |
| F2, Delete | Rename, delete to the Recycle Bin |
| Ctrl+Shift+N | New folder |
| Alt+Shift+P | Show or hide details |
| Ctrl+F | Search |
| Ctrl+0 | Normal size |
| F5 | Check files now |
| Ctrl+Shift+C | Copy the path (of every selected item) |
| Ctrl+Enter | Add the note you are writing |

## Where your data is
`%LOCALAPPDATA%\ProjectFileTracker\tracker.db`, with backups in the `backups` folder beside it.
It is not encrypted, so do not put passwords in notes.

A backup is made at every start. The newest five are kept, and one for each of the last 14 days you used the app.
To go back to one: close the app, move `tracker.db` somewhere else (with `tracker.db-wal` and `tracker.db-shm`, if they
are there), then copy the backup into the folder and name it `tracker.db`.

If something goes wrong, `errors.log` in the same folder says what, with file names. Nothing is sent anywhere.

## Good to know
- A project is a folder. A whole drive (such as `D:\`) cannot be a project.
- Programs that rename the old file to a backup on every save (for example `.bak` files) can raise a match question.
- Renames are recognised on NTFS drives. Network and USB (FAT/exFAT) drives may be unreliable.
- Share is not built yet.

## Code
- `src/Core`: logic and database. All matching rules are in `Matcher.cs`.
- `src/App`: WPF screens. The mind map is `src/App/Views/MapView.cs`; its layout is `src/Core/MindMap.cs`.
- `src/App/Theme.xaml`: colours and the look of every control.
- `tests/Tests`: logic tests, run with `dotnet run --project tests/Tests`.
- `tests/Screens`: opens each screen on Windows with made-up data and saves pictures. GitHub runs both on every push to `v2`.
- No NuGet packages are used. SQLite comes from Windows (`winsqlite3.dll`).
