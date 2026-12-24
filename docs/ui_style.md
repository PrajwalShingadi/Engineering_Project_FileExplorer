# Project File Tracker: the look

**Instrument.** The app is an engineer's control panel, not a web dashboard:

- One calm surface family: near black or cool white.
- Colour appears only when something needs attention or shows "now".
- Every figure is shown against what it should be: done against planned, hours against working time, due date
  against today.
- Big numbers are dot-matrix read-outs, small labels are mono, and corners are smooth.

This document is the source of truth for the look. `docs/ui_plan.md` holds the research behind it and the build
plan. The colours live in `src/App/Theme.xaml`, and every colour named here is a key there. Version 3.2.

---

## 1. Principles

1. **One surface family.** The window, the top bar and the cards share one neutral family. Light: cool grey page,
   white cards. Dark: near-black page, graphite cards. There is no sidebar, and no frame in a second colour. The
   Windows title bar takes the page colour.
2. **Colour is meaning.** Ink does the work. Orange is late, behind, overdue and the live timer. Amber is "due
   soon" or "details to fill in". Blue is now and today, and nothing else. Green is ahead. Five project hues tell
   projects apart and never mean a state. The chosen tab's icon is the one orange touch that is not a state.
3. **Every figure has a reference.** Planned, working time, the due date or last week. A number never stands alone.
4. **Smooth corners.** Surfaces are squircles (smooth corners, `Squircle.cs`). Controls, tabs, chips and buttons are
   capsules. Small markers are squircle squares. There are no bevels, chamfers or small sharp radii, and no plain
   circles. The one exception is the dots of the dot matrix, which are a display texture, not a corner.
5. **Two typefaces.** Geist for everything you read, Geist Mono for what lines up (meta, paths, times, counts). Big
   figures are drawn as 5×7 dot-matrix read-outs, not set in a font.
6. **Overview first.** All projects, then a project card, then one project, then an item. Every chart mark opens
   what it stands for.
7. **Plain words.** Sentence case, short sentences, even in captions. No capitals for effect.
8. **Both themes, always.** Every screen is checked light and dark. A colour is never written in a screen's code.

## 2. Light and dark

The app follows the Windows setting for apps and switches at once when Windows does. The sun or moon button at the
right of the top bar chooses: as Windows is set, light or dark.

Every colour key in Theme.xaml has a `.Light` and a `.Dark` value, and `Themes.cs` swaps them while the app runs.
Things that are drawn by hand (the map and the charts) redraw when `Themes.Changed` fires.

Depth works differently in each theme:
- Dark lifts a surface by making it lighter.
- Light uses a hairline ring and a 1 to 2 px soft shadow.
- Only things that float (menus, tips, the chosen tab, dialogs) get the stronger shadow.

## 3. Colour

| Key | Light | Dark | Use |
|---|---|---|---|
| Canvas | #ECEDEF | #0A0A0B | The page behind everything, and the title bar |
| Surface | #FFFFFF | #131315 | Cards and tiles |
| Sunk | #F6F6F7 | #18181B | Inside a card: notes, inner panels, segmented tracks |
| Raised | #FFFFFF | #232327 | Menus, drop-down lists, tips |
| Track / Knob | #E2E3E6 / #FFFFFF | #111113 / #26262B | Tab bar track / the chosen tab |
| Line / LineSoft | #D9DADE / #E7E8EB | #2A2A2F / #1E1E21 | Outlines of controls / rules inside cards |
| Ink | #0C0C0E | #F4F4F5 | Text, data, done, the main button |
| Muted / Faint | #5E5F66 / #74757D | #A1A1A8 / #7C7C85 | Second text / labels and axes |
| DotOff / DotMid | #F0F1F3 / #C9CACF | #1A1A1D / #3A3A40 | Unlit dots / planned or open dots |
| Accent / AccentDark | #F2490F / #C93A08 | #FF5B1F / #FF7C4A | Late, behind, overdue, live; focus ring / orange text |
| Soon / WarnInk | #B07800 / #8A5A00 | #F2B33D / #F2B33D | Due soon: marks / text |
| Now / NowSoft | #2B7BD0 / #E6F0FA | #8EC5F2 / #13222E | Today |
| Ok / OkSoft | #0F8A52 / #E4F4EC | #5FD49A / #10261B | Ahead |
| Project1 to Project5 | #2B7BD0, #5E8A0E, #6D4FD6, #0E9384, #52525B | #8EC5F2, #C9E77A, #B9A6F5, #6FD3C7, #D4D4D8 | Which project |
| Heat1, Heat2, Heat3 | #FFB27A, #F2490F, #A8300A | #FFC08A, #FF5B1F, #5C1A07 | Hour bars, top to foot: the orange glow out of black |
| FolderBack, FolderTop, FolderBottom, Paper, PaperLine | | | The drawn folders |

The older keys stay, with new values:
- AccentFill: the main button, which is ink.
- LateInk and LateSoft: orange.
- WarnSoft: amber.
- SentInk and ReceivedInk: green and teal.
- Wire: map lines.
- Meter: bars in ink.
- Thumb: scroll bars.

Text keys meet 4.5 to 1 on their surfaces in both themes. Marks meet 3 to 1.

## 4. Type

| Role | Font | Size / line | Weight | Tracking |
|---|---|---|---|---|
| Page title (project bar) | Geist | 30 / 36 | SemiBold | tight |
| Big number in cards | Geist | 30 / 34 | SemiBold | tight, tabular |
| Read-out | Dot matrix 5×7 | 56 px (pitch 8) | — | one dot column between glyphs |
| Card title | Geist | 15 / 20 | SemiBold | slightly tight |
| Body | Geist | 13.5 / 20 | Regular | 0 |
| Label | Geist | 12 / 16 | Medium | 0 |
| Meta, paths, times, counts | Geist Mono | 11.5 to 12 | Regular or Medium | slightly loose |

Geist and Geist Mono come with the app, in `src/App/Fonts/Geist` and `src/App/Fonts/GeistMono`, under the SIL Open
Font License (`Fonts/OFL-Geist.txt`). They are static cuts made from the variable fonts. Icons are Segoe Fluent Icons,
which come with Windows.

## 5. Space and shape

- **Grid:**
  - 4 px base.
  - Page margin 20; gap between cards 14; card padding 20 to 22.
  - List rows 44 tall. Controls 38; buttons 40; small buttons 30.
- **Radii:**
  - Cards: 22, smoothing 0.6.
  - Inner panels: 14.
  - Icon buttons: 13 on 38.
  - Markers: about a third of their size.
  - Capsules: half their height.
- **Lines:** 1 px hairlines. Dashed light grid in charts. A 2 px orange focus ring sits 2 px outside a control and
  follows its shape.

## 6. Parts

| Part | Look |
|---|---|
| Top bar | 68 px. Left: the app mark (an ink squircle with a folder and a small orange dot) and the name over the version. Centre: the tab capsule. Right: the timer, search, light or dark. |
| Tab capsule | Track with tabs 38 px tall: icon, label and a count in mono (an overdue count in orange). The chosen tab is a raised capsule with its icon in orange, and it slides when you switch. Ctrl+1 to Ctrl+7 open the tabs. In a narrow window only the chosen tab keeps its label. |
| Project bar | The first card on every tab: "Project · 2 of 5" (or "Portfolio"), the project name with a chevron to choose another project or All projects, its facts as mono capsules, a notice when something waits for you, and the tab's own buttons on the right. On the Map those are the file tools. |
| Buttons | Main: an ink capsule. Second: a capsule with a hairline. Quiet: words only. Icon button: a 38 px squircle. |
| Fields and lists | 38 px with a hairline. Menus are raised squircles with capsule rows. |
| Status chip | An outline capsule with a small squircle dot and a word or two: "18 days late", "Due today", "On plan", "6% ahead". |
| Tile | Title and subtitle, a dot-matrix read-out, a small instrument chart, and a foot with a label on the left and the value on the right, in the state colour. |
| Card | A squircle with a title row (legend or buttons on the right), then rows split by hairlines. |
| Segmented control | A sunk capsule with the chosen part raised. |
| Timer | A capsule with an orange live dot, the time in mono and a squircle stop button. The task shows in its tip. |
| Folder | Drawn: a back plate with a tab, a sheet of paper when it holds files, a front plate and a highlight. Faded when empty. |
| Timeline node | A squircle with an icon, joined to the next by a hairline. The newest is filled. |
| Scroll bar | A thin capsule, shown when needed, with no track. |

## 7. Charts

Charts live in `src/App/Charts`, one drawn element each. Their numbers come from `ChartService` in Core.

| Chart | Shows |
|---|---|
| Dot read-out | The figure of a tile |
| Dot columns | Weeks, days or projects as columns of dots: done in ink, shortfall in orange, planned or open in mid grey, today's label in blue |
| Task blocks | One squircle per task: done, open, overdue (orange) or cancelled (outline) |
| Milestone track | Milestones on a dotted line, with today |
| Progress against plan | Done line in orange over the planned dashed line, milestone flags, today, the gap |
| Hour bars | Hours per day in the heat glow, today outlined |
| Workload | Hours per week, stacked by project, with the working-time line |
| Schedule | Every project from the day it was added to its last milestone: done part, shortfall, milestones, today |
| Activity | Projects by week; the shade is the hours logged |
| Sparkline | Progress against plan, small, on each project card |
| Bullet bar | Done with a mark for planned |

The rules for every chart:
- A zero baseline for bars, and one shared scale wherever things are compared.
- No 3D, no pies, no donuts.
- Exact values in the tip.
- Done dates are labelled "marked done", because the app only knows when a task was marked.

## 8. Motion

- Hover: 80 ms.
- Chosen tab slide: 180 ms, ease-out.
- Nothing moves when Windows animations are off.

## 9. Words

Sentence case and short sentences, even in captions. Write "Log time…", not "Create time entry". Never write
"happened at" for something the app only detected.

## 10. Do and don't

- Do put a reference next to every figure.
- Do keep colour for state. Don't use orange for decoration.
- Don't add a sidebar, a second frame colour, bevels, small sharp corners or plain circles.
- Don't put a drop shadow on anything inside a list. It slows scrolling.
- Don't write a colour in a screen's code.

## 11. Where it lives

| What | Where |
|---|---|
| Colours, fonts, control styles | `src/App/Theme.xaml` |
| Light and dark, the title bar | `src/App/Themes.cs` |
| Smooth corners | `src/App/Squircle.cs` |
| App icon | `tools/icon.mjs` draws `src/App/App.ico` and `docs/images/logo.png` |
| Top bar and tabs | `src/App/TabBar.cs`, `src/App/MainWindow.cs` |
| Project bar | `src/App/ProjectBar.cs` |
| Charts | `src/App/Charts/` |
| Chart numbers | `src/Core/Services/ChartService.cs` |
| Research and plan | `docs/ui_plan.md` |
