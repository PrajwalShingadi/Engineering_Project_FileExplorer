# Engineering_Project_FileExplorer
Makes, tracks and handles project files and folders for local management.

## Project File Tracker

A Windows app for one person. It links to the files in each project folder and records what happens to them.
It never copies, moves or deletes your files.

## Build and start
1. Install the **.NET 10 SDK** (x64) if it is not installed.
2. Double-click `build.cmd`. It runs the tests, then builds the app.
3. Start `publish\ProjectFileTracker.exe`.

If the build fails, send `build-log.txt`.

## First use
1. **New project**: name it, choose its folder, and choose the **template folder** (unzip it first).
   The template's folders and starter files are copied, and the app remembers the template for next time.
   Its `... Correspondence` folder holds the mails, and that folder's subfolders become the mail sections.
   **Template folders…** (bottom left) sets which folders you normally need. **Choose folders…** in the
   New project window changes it for one project. The mail folder is always created.
   Without a template you get Inputs, Outputs, Q&A, Emails and Notes.
2. **Files**: work in File Explorer as usual. Select a folder and add a note saying what it is.
3. **Emails**: add sections, save mails from Outlook into the section folder inside the mail folder, then use **Set mail details**
   (Received or Sent, date, "Reply to").
4. **Progress**: add milestones with a share in percent, then give tasks a milestone.
5. **Review matches** appears at the top when the app is not sure two files are the same.

## Where your data is
`%LOCALAPPDATA%\ProjectFileTracker\tracker.db`, with backups in the `backups` folder beside it.
It is not encrypted, so do not put passwords in notes.

## Good to know
- Programs that rename the old file to a backup on every save (for example `.bak` files) can raise a match question.
- Renames are recognised on NTFS drives. Network and USB (FAT/exFAT) drives may be unreliable.
- Share is not part of V1.

## Code
- `src/Core`: logic and database. All matching rules are in `Matcher.cs`.
- `src/App`: WPF screens.
- `tests/Tests`: tests, run with `dotnet run --project tests/Tests`.
- No NuGet packages are used. SQLite comes from Windows (`winsqlite3.dll`).
