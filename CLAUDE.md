# Project File Tracker

A Windows desktop app for one person (Prajwal). Final goal: a file explorer for engineering projects.
Folders stay in Windows File Explorer. The app keeps notes about them, sorts project mails into sections
with a reply timeline, shows progress as a percentage from tasks and milestones, and creates new projects
from a folder template with folders that can be switched off.

`README.md` is the front page for visitors (pictures in `docs/images`, made-up data only). Read `docs/guide.md` for how
the app is used and `docs/project_file_tracker_spec_v0.4.md` for the spec (sections 24 to 26
cover V2, the mind map, and the file toolbar).

## Build and test
- C# on .NET 10, WPF. UI is written in C# code, with one `src/App/Theme.xaml`. SQLite is called directly from
  winsqlite3.dll. **No NuGet packages.** Do not add one.
- `dotnet run --project tests/Tests` runs the logic tests (93 now). They run on Windows and Linux.
- `build.cmd` runs the tests and builds `publish\ProjectFileTracker.exe` (Windows only). Starting that copy offers to install
  the app for the current user (`src/App/Installer.cs`: Start menu, Settings Apps entry, no admin). `--no-setup` skips it.
- `dotnet run --project tests/Screens -c Release -- screens` opens every screen on Windows, saves a picture of each
  into `screens/`, checks the layout and uses the toolbar for real. `-- freeze-screens freeze` checks that the window
  stays responsive. GitHub Actions (`.github/workflows/windows-build.yml`) runs all of this on every push to `v2`.
- What people download is built with `-p:PublishProfile=Download` (one .exe with .NET inside). `tests/Download.ps1` builds,
  opens and zips it on the Windows check. `.github/workflows/release.yml` attaches it when a release is published, and
  refuses a tag that does not match the version.
- Pictures and films for the front page and for posts: run the Windows check by hand with `pictures` or `films` on.
  They show the real app with made-up projects (`tests/Screens/Showcase.cs`, `Film.cs`). `tools/shots.sh` starts the run and
  unpacks the result, `tools/film.py` joins the shots into 15 to 25 second videos, in 4K with `SIZE=2` and with a voice
  that is made on the same machine with `VOICE` (see the top of the file). Dark first, light with `-light`.
- The icon is `src/App/App.ico`, drawn by `tools/icon.py` (every size from 16 to 256; the user chose it on 24 December 2026).
  Change the script, not the file.
- Work is on branch `v2`. `main` and `v1` are older.
- **Version:** set once in `Directory.Build.props` (now 3.8) and shown in the window title. Raise it by 0.1 with
  every change merged into `v2` (2.2, 2.3, ...) and add a short entry to `CHANGELOG.md`.

## Layout
- `src/Core`: all logic, no WPF. Small services in `src/Core/Services`. All file matching is in one class.
  The window's thread reads on a second, read-only database connection while a save runs
  (`SqliteConnection.ReadWithoutWaiting`), so do not write to the database when a screen only shows something.
- `src/App`: WPF. The look is in `docs/ui_style.md` (the "Instrument" look; the plan behind it is `docs/ui_plan.md`):
  every colour is a key in Theme.xaml with a light and a dark value, and `Themes.cs` switches them. Never write a
  colour in a screen's code. Fonts that come with the app (Geist, Geist Mono; SIL Open Font License) are in
  `src/App/Fonts`, one folder per family. `Squircle.cs` draws every corner (no sharp, bevelled or plain round ones).
  `TabBar.cs` is the capsule tabs in the top bar, `ProjectBar.cs` the project card on every tab. `Charts/` is the
  app's own charts; their data comes from `src/Core/Services/ChartService.cs`. `Views/MapView.cs` is the mind map
  (custom-drawn). `ToolStrip.cs` is the toolbar,
  `Views/MapActions.cs` is what it does, `ShellDisk.cs` copies, moves and deletes through Windows itself
  (many small files go through `src/Core/FastCopy.cs`). `ShellMenu.cs` is the Windows right-click menu,
  `PreviewPane.cs` the file preview (Windows preview handlers, out of process).
- `tests/Tests` (logic), `tests/Screens` (Windows screens and speed).

## Rules to keep
- The app never overwrites a file. Delete goes to the Recycle Bin after a question, and is refused on drives with none.
- Never change file or folder timestamps. Never edit file contents.
- Records are never hard-deleted: a deleted file becomes Missing. Notes and timeline entries are never edited or deleted.
  The one exception (asked for in 3.0): tasks and time entries can be deleted by the user, after a question; each
  deletion is on the timeline, and a deleted task keeps its notes, timeline entries and logged time.
- Removing a project from the app never deletes its files. Moving between projects is refused (copy is allowed).
- The app sends no mail and makes no network calls. Share is not built.
- Mail files are only read (`src/Core/MailReader.cs`: subject, date, sender, receiver of .msg and .eml) to fill in
  mail details, which the user checks before saving. They are never changed or moved.
- Never use the words "happened at" for a change the app only detected.
- The database is not encrypted, and notes may hold passwords. The UI says so. Ask before adding encryption.
- For any open question in the spec, leave a `TODO Qn` and ask the user. Do not guess. Do not add features that are not asked for.
- Plain UI text. Short sentences. Sentence case.
- The repo is PUBLIC. Never commit the company's template documents or company names.
- Open source (MIT), with one maintainer: Prajwal. No code from other people. Pull requests are for collaborators only,
  not switched off, because changes reach `v2` and `main` through them.

## Still open
- Share: whether to build it, and what it should do.
- New project: customer name and unit placeholders; whether template mail sections are Sent or Received.
- Adding template folders to an existing project.
- Where project folders live (local, OneDrive or network).
- Rust rewrite: advised against for now (no mature native Windows toolkit, and the logic tests already cover the risky part).
  Revisit if Mac or Linux versions are wanted.
- The speed check in `tests/Screens/Freeze.cs` compares the app with reading the disk. Real File Explorer has not been timed.
