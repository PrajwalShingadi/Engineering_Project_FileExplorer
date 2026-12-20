# Project File Tracker: the look

**Drawing office.** The app is the office where engineering drawings are made: warm paper by day, graphite at
night, black ink for the work, and one red pen. Serif titles, like the title block of a drawing. Monospace labels,
like the figures on one. A dot grid under the map, like drafting paper. Everything else stays quiet, so the work
(folders, mails, tasks, hours) is what you see.

This document is the source of truth for the look. The colours live in `src/App/Theme.xaml`, and every colour
named here is a key there. Version 3.2.

---

## 1. Principles

1. **Monochrome first.** Paper, ink and hairlines do the work. A screen should read well in grey alone.
2. **Colour is meaning, never decoration.** Red (`Accent`, the redline) marks what needs a look now: today, a
   running timer, notes, an overdue count, a bar behind plan. Amber is "soon", green is "done" or "sent", blue is
   "received" or "in progress". Nothing else is coloured.
3. **Ink is the main action.** The main button is black on paper and white on graphite. It is the strongest thing
   on a screen without needing a colour.
4. **The figure first.** A screen leads with the number that answers the question (12 open tasks, 31 h this week,
   78%), large, in the serif, with a small label above it.
5. **Three voices.** Segoe UI for everything you read and click. Sitka (a serif) for the few big things: the
   project's name and the figures. Cascadia Mono for small figures that must line up: counts, times, sizes, keys.
6. **Plain words.** Sentence case, short sentences. "Log time…", not "Create time entry".
7. **Both themes, always.** Every screen is checked light and dark. A colour is never written in a screen's code.
8. **Windows first.** Windows fonts and icons, the Windows title bar, Windows dialogs to open and save. The app
   belongs next to File Explorer.

## 2. Light and dark

- The app follows the Windows setting for apps (Settings, Personalization, Colors, "Choose your app mode").
  When Windows switches, the open window follows at once.
- The sun or moon at the foot of the sidebar chooses: **As Windows is set**, **Light** or **Dark**. The choice is
  kept in `theme.txt` next to the database.
- The title bar takes the theme as well.
- Not themed, on purpose: message boxes and the Save as window. Windows draws these.
- How it works: `Themes.cs` owns one brush per colour key and changes the colour inside each brush. Everything on
  screen follows without being built again. The map and the heat colours are drawn again on `Themes.Changed`.
- A screen takes its text colour from its tab (`TabItem`), so the `TabItem` style must set `Ink`: the stock one
  is black.

## 3. Colour

### Paper and graphite, from back to front

Light is warm paper with white cards. Dark is graphite, getting lighter towards the front, because a shadow cannot
be seen on black: **Canvas, Surface, Raised, Knob**.

| Key | Light | Dark | For |
|---|---|---|---|
| `Canvas` | `#F1F0EC` | `#0C0C0B` | The paper behind everything; the map's dot grid sits on cards over it |
| `Surface` | `#FFFFFF` | `#151514` | Cards, the sidebar, panels, the toolbar |
| `Raised` | `#FFFFFF` | `#1C1C1A` | Menus, drop-down lists, tips, the calendar, and the nodes of the map |
| `Track` | `#E9E7E1` | `#0F0F0E` | The groove behind switches such as Week, Month and Year |
| `Knob` | `#FFFFFF` | `#292826` | The chosen switch, standing out of its groove |
| `Line` | `#E2DFD8` | `#2A2926` | Borders and hairlines between tiles |
| `LineSoft` | `#ECEAE4` | `#201F1D` | Rules inside a card, empty bars, empty days |
| `Hover` | `#F4F2ED` | `#1F1E1C` | Under the mouse |
| `Pressed` | `#EAE7E0` | `#292826` | Pressed |
| `Chosen` | `#EBE8E1` | `#272624` | The chosen row, screen, day or node: grey, so that colour keeps its meaning |
| `Shade` | `#000000` | `#FFFFFF` | Laid thinly (5 to 10%) over a button under the mouse |

### Text and meters

| Key | Light | Dark | For |
|---|---|---|---|
| `Ink` | `#1A1917` | `#EDEBE6` | Text, the main button, the edge of what is chosen, focus |
| `Muted` | `#5B5953` | `#A6A39C` | Second text: labels, dates, details |
| `Faint` | `#74716A` | `#85827A` | Hints, captions, counts, "·" for empty cells. Never the only copy of something that matters |
| `Meter` | `#3A3833` | `#D9D6CF` | Bars of progress and the timesheet's bar: graphite, so a bar only turns red when it is behind |

### The redline and the ink button

| Key | Light | Dark | For |
|---|---|---|---|
| `Accent` | `#C8361B` | `#FF6B4A` | Redline: today, the running timer, note counts, counts that need a look, the mark beside the open screen, the heat of a day |
| `AccentDark` | `#A12A13` | `#FF8F75` | Redline text that must stand out more |
| `AccentSoft` | `#FBEAE5` | `#2C1712` | Behind redline marks: the timer pill, note chips, counts that need a look |
| `AccentFill` | `#1A1917` | `#EDEBE6` | The main button and ticked boxes: ink, so black in light and white in dark |
| `AccentFillHover` | `#3A3833` | `#FFFFFF` | The main button under the mouse |
| `OnAccent` | `#FFFFFF` | `#151514` | Text and ticks on the main button |

The red is the red pen of a drawing office: it marks, it does not fill. It is never the colour of a button, a chosen
row or a progress bar on track. The main button keeps the key `AccentFill` from earlier versions; it is ink.

### Meaning

| Pair | Light | Dark | Means |
|---|---|---|---|
| `WarnInk` on `WarnSoft` | `#7F5200` on `#FBF0D5` | `#E8BB55` on `#2A2111` | Soon, waiting, a match to confirm |
| `LateInk` on `LateSoft` | `#B3261E` on `#FCE7E4` | `#FF8A7E` on `#331715` | Late, overdue, behind plan |
| `SentInk` on `SentSoft` | `#1B6E3F` on `#E3F2E8` | `#63D492` on `#132A1C` | Mails sent; work done |
| `ReceivedInk` on `ReceivedSoft` | `#1F54C4` on `#E6EDFB` | `#86ADFF` on `#16213A` | Mails received; a task in progress |

Other colours, kept where they are used:

- **Mail sections** (`Ui.SectionColour`): twelve named colours, chosen per section by the user, like the line
  colours of a metro map. In dark each is lifted 40% towards white.
- **File types** (`Icons.cs`): one colour per kind of file, like the icons in File Explorer.
- **Map lines and dots**: `Wire`, `#CBC7BE` / `#3D3B37`. **Scroll bars**: `Thumb`, `ThumbHover`, `ThumbDrag`.

### Contrast

Measured as WCAG contrast ratios. Text needs 4.5 to 1.

| Text | On | Light | Dark |
|---|---|---|---|
| Ink | Surface | 17.6 | 15.3 |
| Muted | Surface | 7.0 | 7.3 |
| Muted | Canvas | 6.1 | 7.8 |
| Faint | Surface | 4.9 | 4.8 |
| Accent | Surface | 5.3 | 6.5 |
| Accent | AccentSoft | 4.5 | 6.0 |
| OnAccent | AccentFill | 17.6 | 15.3 |
| OnAccent | AccentFillHover | 11.7 | 18.3 |
| WarnInk | WarnSoft | 6.0 | 8.8 |
| LateInk | LateSoft | 5.5 | 7.2 |
| SentInk | SentSoft | 5.4 | 8.3 |
| ReceivedInk | ReceivedSoft | 5.7 | 7.2 |

### Heat: how full a day was

The timesheet tints a day by the share of a working day logged on it: under a quarter, under a half, under 90%,
and a full day or more. The tint is the redline at four strengths, like a red pencil pressed harder.

| | Under ¼ | Under ½ | Under 90% | Full |
|---|---|---|---|---|
| Soft (week cells, month days) | 10% | 18% | 28% | 40% |
| Strong (the year's squares, the legend) | 25% | 45% | 70% | 100% |

An empty day is `LineSoft`. A weekend day in the month is `Canvas`.

## 4. Type

| Voice | Font | Falls back to | For |
|---|---|---|---|
| UI | Segoe UI | | Everything you read and click |
| Display | Sitka Heading (with Windows 10 and 11) | Georgia | The project's name, the figures of tiles, totals, the percentage of progress, Welcome |
| Mono | Cascadia Mono | Consolas | Counts in the sidebar, labels on the map, the project's facts and path, the running clock, keys such as "Ctrl F" |
| Icons | Segoe Fluent Icons | Segoe MDL2 Assets | Every icon |

| Role | Font | Size | Weight |
|---|---|---|---|
| Page title | Display | 30 | Regular |
| Figure | Display | 30 (tiles), 40 (progress), 24 to 30 (totals) | Regular |
| Map project | Display | 16.5 | Regular |
| Heading | UI | 13.5 | Semibold |
| Body | UI | 13 | Regular |
| Small | UI | 12 | Regular or Medium |
| Caption | UI | 11 to 11.5 | Regular |
| Label | Mono | 10 to 11.5 | Regular |

- The serif is only ever large. Under 16 it looks weak on a screen; use the UI font.
- Figures that sit in columns or change while you look use **tabular figures**.
- Text is drawn in Display mode with layout rounding, for sharp text at 100% and 125% scale.

## 5. Space and shape

- **A 4-point grid.** Gaps are 4, 8, 12 or 16. A screen has 14 around it; a card has 14 or 16 inside it.
- **Hairlines, not boxes in boxes.** Tiles share one card with a hairline between them. Tables have no vertical lines.
- **Rounded corners**, rounder as things get bigger: 5 (check boxes, chips on the map), 6 (cells, rows, menu
  entries, counts), 7 to 8 (buttons, boxes, sidebar rows, map nodes), 10 to 11 (grooves, menus, the calendar),
  12 (cards), 18 (the timer pill).
- **Depth.** Cards are flat: a surface and a 1-point `Line` border. Only what floats has a shadow: menus, drop-down
  lists, tips and the calendar (`FloatShadow`: 18 blur, 5 down, 14%), on a layer of its own so text stays sharp.

## 6. Parts

**Sidebar** (`MainWindow.Sidebar`). 236 wide, `Surface`, a hairline on its right, the full height of the window.
From the top: the app's mark (an ink square with a red dot) with its name and version in mono; search, with a
"Ctrl F" key drawn in mono; "In all projects" or "In this project", only while searching; the project; the screens.
Each screen is a row (`NavItem`): icon, name, and a count in mono at the right. The open screen is `Chosen`, in
semibold, with a red mark at the sidebar's edge. A count that needs a look (an overdue task, a mail without
details, a match to confirm, a project behind plan) is red on `AccentSoft`; others are `Faint`. Ctrl+1 to Ctrl+7
open the screens. Light or dark sits at the foot.

**Toolbar** (`ToolStrip`). Across the top of the work area: New, then the file tools (cut, copy, paste, rename,
delete), then Places and Details, then the running timer. The file tools rest when the map is not on screen.
Places gives its room to the map when the window is narrower than 1240.

**Page title.** The Overview opens with the project's name in the serif at 30, standing on the paper, with its
description, and its facts and path in mono under it.

**Buttons.** One **main button** (`Primary`, ink) per area, for the thing most often done there. **Default buttons**
are `Surface` with a `Line` border. **Quiet buttons** are text only. **Icon buttons** are 34 square, one Fluent
glyph, always with a tip. "…" when a window opens; a chevron when a menu opens.

**Grooves and switches** (`Ui.Track`, `Segment`). Choices sit in a `Track` groove; the chosen one is a `Knob`.

**Cards** (`Ui.Card`). `Surface`, `Line` border, radius 12, 14 to 16 inside, a heading in Heading type.

**Tiles** (`Glance.Tile`, `Glance.Strip`). Side by side in one card, a hairline between them. The label on top in
Small Medium `Muted`, the figure in the serif at 30, one line of detail. A tile that opens something lights up
under the mouse. A figure that is bad news is `LateInk`.

**Chips** (`Glance.Chip`). Status words on their soft colour, radius 8, Small semibold.

**Bars** (`Glance.Bar`). 6 high, rounded, `LineSoft` track, `Meter` fill; `LateInk` when behind plan. A thin `Ink`
mark shows where the work was planned to be by today.

**Map** (`MapView`). A dot every 22 points in `Wire` under everything, like drafting paper. Projects and folders are
nodes: `Raised` with a hairline edge, radius 8. Files are leaves: plain until pointed at. The project's name is in
the serif. Counts ("7 items", "20%") are mono labels without a chip; only what needs a look gets a chip: notes
(redline), to confirm, missing and waiting (amber). The chosen node is `Chosen` with an `Ink` edge; a drop target
is red.

**Tables and sheets.** No vertical lines. Column headings in Caption semibold `Faint`. `LineSoft` between rows.
Empty cells show a faint "·", not a 0.

**Text boxes and drop-down boxes.** `Surface`, `Line` border, radius 8, 32 high. The border turns `Ink` while typing.
A hint inside an empty box is `Faint`.

**Date box and calendar.** Like a text box, with a calendar button. The calendar is `Raised` with `FloatShadow`:
day names in `Faint`, days as rounded cells, today in a red ring, the chosen day in ink. A date box hands its
calendar the `DropCalendar` style itself.

**Check box.** 18 square, radius 5; ticked, it fills with ink and shows the tick in `OnAccent`.

**Menus and tips.** `Raised`, `Line` border, `FloatShadow`. The highlighted entry is `Chosen`.

**Timer pill.** `AccentSoft`, radius 18, a red dot like a recording light, the task, the running time, Stop as a
small main button, then change-start and discard.

**Banner.** `WarnSoft` with `WarnInk` text, radius 10, one main button at the right that fixes the problem.

**Windows.** `Canvas` behind fields; buttons at the bottom right, the main one first, then Cancel.

## 7. Motion

None. State changes are instant. The app is a tool used all day, and the screen check counts the milliseconds it
takes to show a folder. If motion is added later, keep it under 150 ms, never delay input, and leave it out when
Windows has animations turned off.

## 8. Words

- Sentence case everywhere: buttons, screens, headings, menus. No capitals for effect.
- Short sentences. Say what happens: "Delete the time entry of 1 h 30 min?", not "Are you sure?".
- "…" when a window opens before anything is done.
- Never "happened at" for a change the app only detected.
- Numbers with units: "31 h", "1 h 30 min", "78%".

## 9. Do and don't

| Do | Don't |
|---|---|
| Take colours from Theme.xaml by key (`Ui.Colour("Muted")`) | Write `Color.FromRgb(...)` or `Brushes.White` in a screen |
| Use `Chosen` and an `Ink` edge for what is chosen | Colour a chosen row or node red |
| Keep red for what needs a look now | Use red for a button, a bar on track or decoration |
| Use the serif large (16 and up) | Set body text or labels in the serif |
| Use mono for figures that line up | Set sentences in mono |
| Give each area one main button | Put two ink buttons side by side |
| Copy a theme colour before freezing a pen or brush (see MapView) | Freeze a theme brush: it can no longer change |
| Check the dark pictures (40 to 47) after a change | Assume a colour that works in light works in dark |

## 10. Where it lives

| What | Where |
|---|---|
| Colours, light and dark; fonts | `src/App/Theme.xaml` |
| Control styles (buttons, boxes, sidebar rows, menus, tips, check box, calendar, tables) | `src/App/Theme.xaml` |
| Switching, following Windows, the title bar | `src/App/Themes.cs` |
| The theme choice | `Tracker.Theme`, kept in `theme.txt` |
| Sidebar, counts, toolbar | `src/App/MainWindow.cs`, `src/App/ToolStrip.cs` |
| Cards, grooves, buttons, text | `src/App/Ui.cs` |
| Tiles, strips, chips, bars, headings | `src/App/Views/Glance.cs` |
| The map: dot grid, nodes, labels | `src/App/Views/MapView.cs` |
| Heat colours | `TimesheetView.Heat` |
| Pictures of every screen, light and dark | `tests/Screens` (pictures 40 to 47 are dark) |

### To change a colour

1. Change both values in Theme.xaml.
2. Check the contrast table above: 4.5 to 1 for text.
3. Run the screen check and look at the light and the dark pictures.
4. Update the tables in this document.

## 11. Influences

The look was tuned against a board of about thirty pictures the owner gathered. What was taken from them, in ideas
only (nothing is copied):

- **Engineering landing pages and technical drawings**: graphite, a dot grid, monospace text, one red call to
  action, exploded line drawings.
- **Heraldic and editorial posters**: one warm red on paper, serif titles next to a plain sans.
- **Dark dashboards and file managers**: a sidebar with the project and the screens, counts in small pills, folder
  trees, calm empty states, a grey row for what is chosen.
- **Node graphs**: small bordered nodes joined by thin lines, labels in monospace.
- **Widget cards and dials**: a small label on top and the figure large under it.
- **Metro maps and tickets**: round colour badges for lines, which is how mail sections are coloured.
- **Windows 11 Fluent**: the icon font, rounded controls, the title bar.
