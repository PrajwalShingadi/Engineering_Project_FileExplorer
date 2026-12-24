<img src="docs/images/logo.png" width="96" height="96" alt="The app's icon: a dark glass folder with orange steps glowing through it">

# Project File Tracker

**See an engineering project as a map: its folders, files, mails, tasks, progress and time, in one Windows app.**

Your project folders stay where they are. The app shows them, remembers what each file is, and keeps the notes,
the mail trail and the plan next to them. It runs on your PC only: no account, no cloud.

![A short film of the app: the map opens, a note is written, then mails, tasks, progress and all projects](docs/images/tour.webp)

**[Download for Windows](https://github.com/PrajwalShingadi/Engineering_Project_FileExplorer/releases/latest)** ·
[How to use it](docs/guide.md) · [What changed](CHANGELOG.md)

## What it does
- **Map.** Every project is a mind map of its real folders and files. Open, copy, move, rename and preview from it.
- **Notes and history that stay with the file.** Rename or move a file, even in File Explorer, and the app
  recognises it. If it is not sure, it asks.
- **Mails on a timeline.** Save mails from Outlook into the project. The app reads the subject, date and sender from
  `.msg` and `.eml` files for you to check, and shows the exchange as a timeline: sent, received, and what answers what.
- **Tasks, milestones and progress.** Milestones have a share and a date, so you see how far the project is and
  whether it is ahead or behind.
- **Time.** Start a timer on a task or log hours by hand. See your week, month or year, and export it to Excel.
- **Every project at once.** One overview of what is late, what is next and where the hours went.

## See it
| | |
|---|---|
| **Map.** Folders and files, with the notes of the selected file.<br>![The map of a project](docs/images/map.png) | **All projects.** What is late, what is next, where the hours went.<br>![Overview of all projects](docs/images/all-projects.png) |
| **Overview.** One project on one page.<br>![Overview of a project](docs/images/overview.png) | **Mails.** Sent above the line, received below.<br>![Mails on a timeline](docs/images/emails.png) |
| **Tasks.** Grouped by what is due.<br>![Tasks in groups](docs/images/tasks.png) | **Progress.** Done against the plan.<br>![Progress against the plan](docs/images/progress.png) |
| **Timesheet.** Week, month or year, to Excel.<br>![Timesheet of a week](docs/images/timesheet.png) | **Light, too.** It follows Windows, or you choose.<br>![The map in light](docs/images/map-light.png) |

*The film and the pictures show the real app with made-up projects.*

## Careful with your files
- It never writes over a file. A name already in use gets a new one.
- Delete goes to the Recycle Bin, after a question. On drives without one, the app will not delete.
- It never edits what is inside your files, and never changes their dates.
- It makes no network calls. Your data is one database file on your PC. It is not encrypted, so do not put
  passwords in notes.

## Install
1. Download the `.zip` from the [latest release](https://github.com/PrajwalShingadi/Engineering_Project_FileExplorer/releases/latest)
   and unzip it. It is for 64-bit Windows 10 and 11. Nothing else has to be installed.
2. Start `ProjectFileTracker.exe` and choose **Install**, or **Run without installing** to try it first.

The app is not signed yet, so Windows may say "Windows protected your PC". Choose **More info**, then **Run anyway**.
If you would rather not, build it yourself: install the .NET 10 SDK and double-click `build.cmd`.

**Try it on a project you already have:** choose **New → Existing project folder…**. Nothing on disk is
created, copied or changed.

## Tell me what is missing
Found a problem, or does it not fit how you work? [Open an issue](https://github.com/PrajwalShingadi/Engineering_Project_FileExplorer/issues).
If it helps you, a star helps others find it. The app is free. If it saves you time, you can
[support it on GitHub Sponsors](https://github.com/sponsors/PrajwalShingadi).

I maintain the code alone, so I do not take pull requests. Ideas and problems are welcome as issues.

## Code
C# and WPF on .NET 10, with no packages from anyone else. SQLite is the one that comes with Windows.
- `src/Core`: logic and database. All matching rules are in `Matcher.cs`.
- `src/App`: WPF screens. The mind map is `src/App/Views/MapView.cs`; its layout is `src/Core/MindMap.cs`.
- `src/App/Theme.xaml`: colours and the look of every control.
- `tests/Tests`: logic tests, run with `dotnet run --project tests/Tests`.
- `tests/Screens`: opens each screen on Windows with made-up data and saves pictures. GitHub runs both on every push to `v2`.

## Licence
[MIT](LICENSE): use it, change it and share it. The Geist fonts that come with the app have their own licence, the
[SIL Open Font License](src/App/Fonts/OFL-Geist.txt).
