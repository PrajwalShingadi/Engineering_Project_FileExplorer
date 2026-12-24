# Changes

The version is set once, in `Directory.Build.props`, and shown in the window title.
Every change merged into `v2` raises it: 2.1, 2.2, 2.3 and so on.

## 3.8 (24 December 2026)
- The app has its own icon, in the Start menu, on the taskbar, on the desktop and in Settings: a dark glass folder,
  with orange steps glowing through it.
- The front page says who maintains the code: one person, no pull requests, ideas and problems as issues.
- A Sponsor button on the GitHub page, for people who want to support the app.

## 3.7 (24 December 2026)
- **The front page on GitHub moves.** It opens with a short film of the app, and the pictures are in dark mode.
- **Round corners stay round.** On the mail timeline and the map, a square between the two scroll bars cut the corner
  of the card.
- Short films of the app are made from the real program with made-up projects: `tools/film.py`.

## 3.6 (24 December 2026)
- **A ready-to-run download.** Each release now carries a .zip with one program in it. Nothing has to be installed first
  and nothing has to be built.
- **A new front page on GitHub**, with pictures. The full manual moved to `docs/guide.md`.
- **The code is under the MIT licence.** The Geist fonts keep their own, the SIL Open Font License.
- **Mail notes always have room.** In a low window, the details of a mail pushed the note box out of sight.
- A release whose name does not match the version of the code gets no download, and GitHub says why.

## 3.5 (22 December 2026)
- **The window no longer stops while results are saved.** After a big copy, or when a big project is first checked,
  the window stopped answering until the save ended. On a slow or busy disk that could be many seconds. The map and
  every tab can now be used while a save runs; they show the records as they were last saved.
- Saving something yourself (a new folder, a note, a task) during a big save still waits until that save ends.
- Reading file fingerprints in the background no longer holds the records at very low priority.

## 3.4 (22 December 2026)
The rest of the fixes from the code review.
- **A damaged mail file cannot fill the memory.** A tiny broken .msg file could make the app take 2 GB or more.
- **An error log.** What goes wrong is written to `errors.log` beside your data. It stays on your PC.
- **Better backups.** The newest five are kept, and one for each of the last 14 days you used the app. Before, opening
  the app 14 times in one day left only that day.
- **Safer start of Windows parts.** The app loads Windows' own libraries and programs from Windows' folder, so a file of
  the same name beside the app is not used instead.
- **The planned line on the Overview** rises on each milestone's target date, so its gap to the done line matches
  "behind" or "ahead". The small charts on All do the same.
- **Closing during a file operation** no longer says to press Cancel in a window that may not be there.

## 3.3 (22 December 2026)
Four fixes from a review of the whole code.
- **A new mail is recorded once.** When the check for new mails ran at the same moment as the check of the whole
  project, a mail could be recorded twice.
- **Many new mails no longer take long.** On a project with 20,000 files, recording 200 new mails went from 21 seconds
  to under half a second. A new file or folder no longer waits while the app reads the mails.
- **Mails in an old character set** (UTF-7) no longer stop the details window from opening.
- **A whole drive (such as D:\) is refused as a project**, with a message. The app used to accept it and then treat
  nothing as inside it.

## 3.2 (20 December 2026)
- **Excel export.** On the Timesheet, **Export** saves the week, month or year shown, the day chosen, all time logged,
  or dates you choose, as an Excel workbook (.xlsx). It has a summary, every entry, the tasks by day (for up to a
  month), and the time per task, per day and per month. Hours are numbers and totals are formulas, so the workbook
  can be sorted, filtered and summed. The app asks where to save it, starting in Documents, and never overwrites a
  file. **Copy** moved into the same menu.
- **Light and dark.** The app follows the Windows setting for apps, and switches at once when Windows does. The
  button at the right of the top bar chooses: as Windows is set, light or dark. The title bar follows too.
- **New look** ("Instrument", see `docs/ui_style.md` and `docs/ui_plan.md`): built like a good measuring instrument.
  One family of quiet surfaces, near white in light and near black in dark, and colour only where it means
  something: orange for late, behind or running, amber for due soon, ice blue for today, green for ahead. Every
  figure is shown against something: planned, working time, last week. Surfaces have smooth squircle corners and
  controls are capsules; no sharp, bevelled or plain round corners. Text colours meet 4.5 to 1 in both themes.
- **Tabs at the top.** The sidebar is gone. The screens are capsule tabs in the top bar, with a knob that slides to
  the open one and each tab's count beside its name; a count that needs you is orange. Ctrl+1 to Ctrl+7 still open
  them. The timer, search (Ctrl+F) and the light or dark button are on the right.
- **Project bar.** The first card on every tab says which project is shown and opens the list of projects, with All
  projects at the top. Under the name are the project's facts; a notice and its action show when something needs a
  look. The tab's own buttons are on its right: on the map, the file tools.
- **Fonts.** Geist for text, names and headings, and Geist Mono for counts, times, dates and paths. Both come with
  the app (SIL Open Font License), so nothing needs installing. Big figures are drawn as dot-matrix read-outs.
- **Charts.** A small set of charts made for the app: dot-matrix figures and columns, task blocks, a milestone
  track, progress against plan, hours by day, hours by week and project, a schedule of all projects, activity by
  week, small progress lines, and drawn folders. The data comes from one place in the logic (`ChartService`), which
  the tests check.
- **Narrow window.** Below 1240 pixels only the open tab keeps its name, search becomes a button, and Places hides
  itself, so the map keeps its room.
- **Timesheet.** The days of the week share the width and are tinted by how full they were. The year fills the card.
- **Fixed:** the Time this week tiles on the Overview had shown today's time since 3.1.

## 3.1 (20 December 2026)
- **Timesheet tab.** The time log of the selected project, or of everything with All projects. **Week**: one row per
  task, one column per day, with the totals of each day and the working time to compare. **Month**: a calendar with
  the hours of each day, coloured by how full the day was. **Year**: every day of the year as a small square, and the
  utilization of each month: working days, working time, time logged, the share, and the year so far. Click a day to
  see its entries below; delete a wrong one there. **Log time…** logs on the day chosen. **Copy** puts the entries on
  the clipboard for Excel or a timesheet, now with start and end.
- **Timer.** The top bar has two new buttons: change when the timer started (if you began before pressing play), and
  discard the timer (no time is logged; the timeline notes it).
- **Log time** lets you choose a task, or type what else the time was spent on. Time can be entered as a span of the
  day, such as 9:00-10:30; the start and end are kept.
- **Overview.** The Time spent card has Today, and a Timesheet button. Click the Time this week tile to open the
  timesheet.

## 3.0 (19 December 2026)
- **Tasks, as simple as a to-do list.** Click a task's status to change it: one click, no window. New statuses:
  Waiting on others and On hold. Click the star to mark a task important. The panel on the right changes the task
  in place and saves as you go: title, status, due date, group, milestone, description, linked files. The "More…"
  button is gone.
- **Delete a task.** Delete task (or the Delete key) removes it after a question. The deletion is on the timeline
  with what the task was. Its notes, history and logged time stay. Cancel is no longer offered; tasks cancelled in
  2.9 can be deleted.
- **Groups.** Give a task a group (any name, such as Site or Drawings). Group the list by due date, status, group,
  milestone or project. Click a group to fold it; Done is folded.
- **Time logging.** Press play on a task to start the timer and stop it when you finish. Start and end are kept and
  the time is logged. One timer runs at a time; the top bar shows it with a Stop button. A timer left running for
  over 10 hours asks when you really stopped. **Log time…** enters time by hand, for a task, a project or general work.
- **Time on the Overview.** A "Time this week" tile and a Time spent card: hours this or last week or month, how much
  of your working week that is (40 hours unless changed), time per task, and **Copy** for Excel or a timesheet.
- **All projects.** With All projects in the project box, the Overview shows every project's progress, what needs
  attention anywhere and the time across everything. Tasks and Timeline show every project.
- **General tasks.** Tasks that belong to no project, made in the Tasks tab while All projects is chosen.
- **Progress** shows the time logged on each milestone, and its tasks can be ticked off or added in its panel.
- **Upgrade.** The database is upgraded on first start. A copy of the old one is kept as `tracker-before-3.0.db`.

## 2.9 (19 December 2026)
- **Overview at a glance.** The project's name, facts and buttons at the top, then four tiles: progress, open tasks,
  the next milestone and mails. Click a tile to open its tab. **Needs attention** lists late and near tasks, late
  milestones, milestones whose tasks are all done, and mails without details, most urgent first. Click to open.
- **Tasks.** Add a task by typing its title and pressing Enter, with an optional due date. The list is grouped by
  what needs doing first: Overdue, Today, Next 7 days, Later, No due date, Done, Cancelled. Each task shows when it
  is due in words ("2 days late", "In 3 days"). Tick its box or press Space to mark it done. Right-click to set
  In progress or to edit. Filter by status and by milestone. The panel on the right has Mark done, Start and Edit.
- **Cancel a task.** A task is never deleted. Cancelling keeps it under Cancelled and in the history; it no longer
  counts for progress and is never overdue. It can be restored.
- **Progress.** Each milestone is a card with its own bar, its share, its tasks and where it stands: Not started,
  Under way, Due soon, Late, Ready to mark reached or Reached. **Mark reached today** is one click. When milestones
  have target dates, the big bar shows what was planned by today and the app says whether the project is on track
  or how far behind. The milestone panel lists its tasks; click one to open it.

## 2.8 (19 December 2026)
- **Mail colours.** A mail in a section now has its dot on the timeline, its stem and its bubble in the section's
  colour. Mails without a section stay green for sent and blue for received.
- **Places panel.** The places are left-aligned. Each drive shows how much is free, with a bar of how full it is
  (red when nearly full). The list stays empty until a place is clicked, and the chosen place is marked.

## 2.7 (19 December 2026)
- **Places panel.** A new panel on the left lists Desktop, Downloads, Documents, Pictures and the drives, and what is
  in them, newest files first. Drag a file, such as a downloaded datasheet, onto a folder of the map to copy it there,
  or right-click it and choose **Copy into** the selected folder. The original stays where it is. Files dragged in
  from File Explorer are copied the same way. **Places** in the toolbar (Alt+Shift+L) shows or hides the panel.
- **Side panels on the map only.** The details on the right and the places on the left show only on the Map tab.
  The other tabs get the whole width. **Template folders…** and **Projects folder…** are now also in the **New** menu.
- **Windows menu fixed.** **Show more options** now opens File Explorer's menu (Send to, 7-Zip, Copy as path,
  Properties and the rest) and keeps it open. Before, it could close at once. Shift+right-click or Shift+F10 opens
  it straight away. **Properties** and **Copy as path** are also in the app's own menu.
- **Sent or received.** The mail details now offer Sent for a mail in a section or folder named Sent, Sent items or
  Outbox, and Received for Inbox or Received. A mail from your own address is offered as Sent. Changing the section
  offers again, unless you chose by hand. Check it before saving.
- **Reply to** now says what it is: the earlier mail this one answers. It links the two on the timeline.
- **Section colours.** Pick one of 12 colours when you add a mail section, or later under More → **Section colour…**.
  Each mail shows its section in that colour on the timeline.

## 2.6 (18 December 2026)
- **Faster checking.** A check no longer reads every new or changed file whole before it shows anything.
  It records the changes first, from the size, date and Windows file ID, so new and changed files appear on the map
  straight away, even in a big project. Then it reads the files in the background, smallest first, to make the
  fingerprint that recognises copied files. That reading has low priority, as Windows search indexing does, so the
  window and the next check never wait for it.
- On Windows a folder is now read in one go, with the file ID of every item in it, instead of opening each file
  to ask for its ID.
- A check no longer writes every record just to note that it was seen. "Last seen" is now right to within
  ten minutes.
- The database saves through a write-ahead log: one write to the disk per save instead of several. Nothing saved
  is lost if the computer stops, and backups include everything.
- Matching thousands of files after a check is faster, and so is finding new mails in the records.
- The speed test now also times a full check of a 4,100-item project.
- **Faster copying.** Paste copies a folder of many small files (up to 1 GB) several files at a time instead of one
  after another, and counts the files on the line at the bottom. Larger copies still use Windows' copy with its
  progress window. A file that cannot be copied goes to Windows' copy, which asks what to do. Nothing is written over.
- **Windows menu.** Right-click → **Windows menu…** opens File Explorer's own right-click menu for the selected items:
  Open with, Send to, Properties and what other programs add. Cut, Paste, Rename, Delete and Share are left out.
- **Preview.** A third tab in the details panel shows the selected file with the preview programs of Windows, as in
  File Explorer's preview pane. Web pages and shortcuts are not previewed, since their previews may go online.

## 2.5 (16 December 2026)
- **Drag and drop on the map.** Drag a file or folder, or several selected ones, onto a folder of the same project
  to move them there. Hold Ctrl to copy instead. The folder under the mouse lights up; where a drop is not possible
  the cursor says no and the line at the bottom says why. Esc cancels. Moving into another project is refused, as with
  Paste. Dragging empty space still moves the view.

## 2.4 (16 December 2026)
- Mails saved into the mail folder now appear on the Emails tab within a few seconds, even while the app is still
  checking a big project. Before, they waited for the check of every file in the project.
- A mail file that another program keeps open (Outlook, for example) could not be read, so it was never added:
  not on the map and not on the Emails tab. Now a file that is no longer being written is added anyway and read
  later. The Emails tab names any mail it cannot read, with the reason.
- **Add mail…** no longer waits for that check either, so the Emails tab no longer stays greyed out after adding mails.
- The Emails tab is simpler: **Add mail…**, **Open mail folder** and **More** (Set mail details, New section,
  Choose mail folder). The list of sections only shows when the project has sections, and New section explains
  what a section is. Add mail only asks where to put the mail when there are sections.

## 2.3 (15 December 2026)
- **Install and uninstall like other software.** Starting `publish\ProjectFileTracker.exe` offers to install the app
  for you (no administrator rights), with a Start menu entry, an optional desktop shortcut and an entry in
  Settings → Apps to uninstall it. Uninstalling keeps your projects and the app's notes and history.
  **Run without installing** still opens the app from where it is.
- The installer asks for a **Projects folder**: new projects are created there. Projects opened from an existing
  folder keep their own place. **Projects folder…** at the bottom of the window changes it later.
- **Remove project from app…** on the project's right-click menu and in its details. The project folder and its
  files stay on disk.
- Mails were not found when the mail folder had been deleted and the mails were in another folder, such as `Email`.
  A mail folder on disk now always wins over a missing one, `Email` and `Mail` count as mail folder names, and
  **Choose mail folder…** on the Emails tab picks any folder of the project. "Open mail folder" no longer fails.
- Items deleted outside the app are hidden from the map. Right-click a project → **Show missing items** shows them.

## 2.2 (10 December 2026)
- The map shows only the project chosen in the box at the top. Choose **All projects** in that box to see every project.
  Opening something in another project, for example from search, shows that project.
- Every folder on the map shows how many items are inside it, open or closed.
- **Emails** is now a timeline: sent mails are green bubbles above the line, received mails blue bubbles below it.
  Each bubble has the date and subject above it and your latest note inside. Click a bubble to open the mail;
  its details and notes show on the right.
- **Set mail details** reads the subject, date, sender and receiver from the mail itself (.msg and .eml), for you to check.
  A mail from an address you marked Sent before is offered as Sent.
- **Add mail…** copies mails saved anywhere into the mail folder or a section, then asks for their details.

## 2.1 (9 December 2026)
- The details, notes and history panel is on the right of the map.
- **New → Existing project folder…** adds a project folder that is already on disk, as it is.
  Nothing is created, copied or changed. Its mail folder and mail sections are found by name.
- Select several files and folders with Ctrl+click, Shift+click, Shift+Up/Down and Ctrl+A.
  Cut, Copy and Delete act on all of them.
- The version is shown in the window title.

## 2.0 (5 to 9 December 2026)
- V2: the project file explorer with a new look. Projects are shown as a mind map.
- Toolbar like File Explorer: New, Cut, Copy, Paste, Rename, Delete and Details.
- Every folder on the map can be opened and closed.
- Faster search, and fixes for small windows and for pauses while files are checked.

## 1.0 (5 December 2026)
- V1: projects, notes, emails, tasks, milestones and the timeline.
