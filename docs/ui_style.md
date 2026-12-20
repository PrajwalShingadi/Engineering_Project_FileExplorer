# Project File Tracker: the look

**Pipeline.** The app is built like a well-run plant: a solid steel frame, clean white panels, and one process
blue for what flows and what you act on. The map is a pipe network, from the project's nameplate down to each
file. Progress is a pipeline of milestones. Figures read like gauges. Colour is kept for state, as on a good
control-room screen: blue for flow and choice, amber for soon, red for alarms, green for done.

This document is the source of truth for the look. The colours live in `src/App/Theme.xaml`, and every colour
named here is a key there. Version 3.2.

---

## 1. Principles

1. **Solid, not soft.** A steel rail on the left, white panels with crisp edges, small corner radii (4 to 8),
   square-ended bars. Nothing warm or aged: no cream, no brown, no serif.
2. **Everything flows.** Lines join things the way pipes do: thick, with round bends and joints. The way from the
   project to what is chosen is lit in blue. Progress runs along a pipe.
3. **Colour is state.** Grey and steel do the work. Blue is what flows or is chosen, and the main button. Amber is
   "soon", red is "late" (an alarm), green is "done" or "sent", teal is "received" or "in progress".
4. **The figure first.** A screen leads with the number that answers the question (12 open tasks, 31 h this week,
   78%), large and condensed like the read-out of a gauge, with its label above.
5. **Four voices.** Segoe UI for everything you read and click. Barlow Semi Condensed, drawn after road and plant
   signs, for names and headings. Barlow Condensed for big figures. IBM Plex Mono for what lines up: counts, times,
   sizes, paths, keys.
6. **Plain words.** Sentence case, short sentences. "Log time…", not "Create time entry". No capitals for effect,
   even in the sign font.
7. **Both themes, always.** Every screen is checked light and dark. A colour is never written in a screen's code.
8. **Windows first.** Windows icons, the Windows title bar, Windows dialogs to open and save. The app belongs next to
   File Explorer, and chosen items look as they do there.

## 2. Light and dark

- The app follows the Windows setting for apps (Settings, Personalization, Colors, "Choose your app mode").
  When Windows switches, the open window follows at once.
- The sun or moon at the foot of the sidebar chooses: **As Windows is set**, **Light** or **Dark**. The choice is
  kept in `theme.txt` next to the database.
- Light is white panels on a cool light grey. Dark is slate: blue-grey steel, lighter towards the front, because a
  shadow cannot be seen on black. The rail is dark in both.
- The title bar takes the theme as well. Not themed, on purpose: message boxes and the Save as window.
- How it works: `Themes.cs` owns one brush per colour key and changes the colour inside each brush. Everything on
  screen follows without being built again. The map and the heat colours are drawn again on `Themes.Changed`.
- A screen takes its text colour from its tab (`TabItem`), so the `TabItem` style must set `Ink`: the stock one
  is black.
- The rail swaps the theme's brushes for its own inside it (`Surface` becomes `RailBox`, `Ink` becomes `RailInk`,
  and so on), so the boxes and buttons on it need no styles of their own.

## 3. Colour

### Steel, from back to front

| Key | Light | Dark | For |
|---|---|---|---|
| `Canvas` | `#F1F3F6` | `#0D1218` | The page behind the cards: a cool light grey, never cream |
| `Surface` | `#FFFFFF` | `#141B23` | Cards, panels, the toolbar |
| `Raised` | `#FFFFFF` | `#1A232D` | Menus, drop-down lists, tips, the calendar, folder nodes on the map |
| `Track` | `#E8ECF1` | `#0A0F14` | The groove behind switches such as Week, Month and Year |
| `Knob` | `#FFFFFF` | `#24303D` | The chosen switch, standing out of its groove |
| `Line` | `#D8DEE5` | `#25303C` | Borders and hairlines between gauges |
| `LineSoft` | `#E7EBF0` | `#1B242E` | Rules inside a card, empty pipe, empty days |
| `Hover` | `#F0F3F6` | `#1A232D` | Under the mouse |
| `Pressed` | `#E2E7ED` | `#212C38` | Pressed |
| `Chosen` | `#E1ECF9` | `#17304A` | The chosen row, day or node: light steel blue, as selection is in File Explorer |
| `Shade` | `#000000` | `#FFFFFF` | Laid thinly (5 to 10%) over a button under the mouse |

### The rail

| Key | Light | Dark | For |
|---|---|---|---|
| `Rail` | `#121A23` | `#090D12` | The sidebar: a steel rail, dark in both themes, like the frame of a control panel. Project nameplates on the map |
| `RailBox` | `#1B2530` | `#121921` | Boxes on the rail: search, the project, the theme button |
| `RailLine` | `#26323F` | `#1D2732` | Borders on the rail, the edge of a nameplate |
| `RailInk` | `#E9EEF3` | `#E3EAF1` | Text on the rail and on nameplates |
| `RailMuted` | `#9AA8B7` | `#8E9CAB` | Icons, captions and quiet counts on the rail |
| `RailHover` | `#1A2430` | `#111820` | A rail row under the mouse |
| `RailChosen` | `#243241` | `#1A2532` | The open screen |

### Text and flow

| Key | Light | Dark | For |
|---|---|---|---|
| `Ink` | `#0F1720` | `#E3EAF1` | Text |
| `Muted` | `#4A5665` | `#9AA7B5` | Second text: labels, dates, details, the flanges of the milestone pipeline |
| `Faint` | `#606C79` | `#808E9C` | Hints, captions, "·" for empty cells. Never the only copy of something that matters |
| `Meter` | `#1F70C9` | `#4DA8F5` | What flows: the fill of progress bars, the pipeline and the timesheet's bar |

### Process blue and the main button

| Key | Light | Dark | For |
|---|---|---|---|
| `Accent` | `#0A66C2` | `#4DA8F5` | Process blue: links, focus rings, the edge of what is chosen, the flow line on the map, today, the mark beside the open screen, the heat of a day |
| `AccentDark` | `#084C92` | `#7EC1FF` | Blue text that must stand out more, such as note counts |
| `AccentSoft` | `#E4EFFB` | `#112A44` | Behind blue marks: the timer, note chips, a drop target |
| `AccentFill` | `#0B62BA` | `#1B6FC8` | The main button and ticked boxes: solid blue with white text |
| `AccentFillHover` | `#09519B` | `#175FAD` | The main button under the mouse |
| `OnAccent` | `#FFFFFF` | `#FFFFFF` | Text and ticks on the main button and on alarm badges |

The blue is the colour of what moves and what you act on. It is never used for decoration, and never for a state
(a received mail is teal, so that it does not look chosen).

### State

| Pair | Light | Dark | Means |
|---|---|---|---|
| `WarnInk` on `WarnSoft` | `#7A4F00` on `#FFF2D3` | `#F0C15E` on `#2C2210` | Soon, waiting, a match to confirm |
| `LateInk` on `LateSoft` | `#B42318` on `#FDE8E6` | `#FF8B80` on `#361819` | Late, overdue, behind plan |
| `SentInk` on `SentSoft` | `#15773F` on `#E1F3E8` | `#5FD38F` on `#112A1C` | Mails sent; work done; a milestone reached |
| `ReceivedInk` on `ReceivedSoft` | `#08707A` on `#DFF3F4` | `#4CCFD8` on `#0C2A2E` | Mails received; a task in progress |

| Key | Light | Dark | For |
|---|---|---|---|
| `WarnFill` | `#C98A00` | `#E0A63A` | The fill of a bar that is due soon: an amber lamp, brighter than its words. The chip beside it says the same |
| `Alarm` | `#C42B1C` | `#C93A31` | A solid badge in the sidebar for a count that needs you, with white text, like an alarm lamp on a panel |

Other colours, kept where they are used:

- **Mail sections** (`Ui.SectionColour`): twelve named colours, chosen per section by the user, like the colour
  bands painted on pipes. In dark each is lifted 40% towards white.
- **File types** (`Icons.cs`): one colour per kind of file, on a sheet with a folded corner.
- **Folders** (`Icons.cs`): slate blue, `#3F6690` behind and `#5B88B9` in front, with a lighter lip; the same in
  both themes.
- **Pipes and the dot grid**: `Wire`, `#AEB9C5` / `#3A4756`. **Scroll bars**: `Thumb`, `ThumbHover`, `ThumbDrag`.

### Contrast

Measured as WCAG contrast ratios. Text needs 4.5 to 1.

| Text | On | Light | Dark |
|---|---|---|---|
| Ink | Surface | 18.0 | 14.3 |
| Muted | Surface | 7.5 | 7.1 |
| Muted | Canvas | 6.7 | 7.7 |
| Faint | Surface | 5.4 | 5.2 |
| Faint | Canvas | 4.8 | 5.6 |
| Accent | Surface | 5.7 | 6.8 |
| Accent | Chosen | 4.8 | 5.3 |
| OnAccent | AccentFill | 6.1 | 5.1 |
| OnAccent | AccentFillHover | 7.9 | 6.4 |
| OnAccent | Alarm | 5.7 | 5.1 |
| WarnInk | WarnSoft | 6.4 | 9.3 |
| LateInk | LateSoft | 5.6 | 7.1 |
| SentInk | SentSoft | 4.9 | 8.2 |
| ReceivedInk | ReceivedSoft | 5.1 | 8.1 |
| RailInk | Rail | 15.0 | 16.1 |
| RailMuted | Rail | 7.2 | 7.0 |
| RailMuted | RailBox | 6.4 | 6.3 |

### Heat: how full a day was

The timesheet tints a day by the share of a working day logged on it: under a quarter, under a half, under 90%,
and a full day or more. The tint is the process blue at four strengths, like a tank filling.

| | Under ¼ | Under ½ | Under 90% | Full |
|---|---|---|---|---|
| Soft (week cells, month days) | 10% | 18% | 28% | 40% |
| Strong (the year's squares, the legend) | 25% | 45% | 70% | 100% |

An empty day is `LineSoft`. A weekend day in the month is `Canvas`.

## 4. Type

| Voice | Font | Falls back to | For |
|---|---|---|---|
| UI | Segoe UI | | Everything you read and click |
| Sign | Barlow Semi Condensed (Medium, SemiBold, Bold) | Segoe UI | The app's name, the project's name, card headings, tile labels, screen names in the rail, folder and project names on the map, milestone names |
| Gauge | Barlow Condensed (Medium, SemiBold) | Segoe UI | The figures of tiles, the percentage of progress, totals of time |
| Mono | IBM Plex Mono (Regular, Medium, SemiBold) | Consolas | Counts, the project's facts and path, labels on the map, status chips, the running clock, the version, keys such as "Ctrl F" |
| Icons | Segoe Fluent Icons | Segoe MDL2 Assets | Every icon |

Barlow and IBM Plex Mono come with the app, in `src/App/Fonts`, under the SIL Open Font License (the licences are
next to them). They are built into the program, so they look the same on every PC and need no install. Each
family has a folder of its own: WPF counts Barlow Condensed and Barlow Semi Condensed as one family in two widths,
and with both in one folder it picks the wider one. The screen check makes sure each font is found, in the weights
the screens use.

| Role | Font | Size | Weight |
|---|---|---|---|
| Page title | Sign | 32 | Bold |
| Welcome | Sign | 38 | Bold |
| Gauge figure | Gauge | 38 (tiles), 54 (progress), 32 to 38 (totals) | SemiBold |
| Card heading | Sign | 16 | SemiBold |
| Tile label | Sign | 14 | Medium |
| Screen in the rail | Sign | 14.5 | Medium; SemiBold when open |
| Map: project, folder | Sign | 17, 14.5 | Bold, SemiBold |
| Body | UI | 13 | Regular |
| Small | UI | 12 | Regular or Medium |
| Caption | UI | 11 to 11.5 | Regular |
| Label | Mono | 10 to 11.5 | Regular or Medium |

- Figures that sit in columns or change while you look use **tabular figures**.
- Text is drawn in Display mode with layout rounding, for sharp text at 100% and 125% scale.

## 5. Space and shape

- **A 4-point grid.** Gaps are 4, 8, 12 or 16. A screen has 14 around it; a card has 14 or 16 inside it.
- **Hairlines, not boxes in boxes.** Gauges share one card with a hairline between them. Tables have no vertical lines.
- **Small radii**, for a machined look: 4 (chips, counts, rows, menu entries), 5 (switches, rail rows), 6 (buttons,
  boxes, map nodes, the timer, the banner), 8 (cards, grooves, menus, the calendar). Bars and pipes: 2.
- **Depth.** Cards are flat: a surface and a 1-point `Line` border. Only what floats has a shadow: menus, drop-down
  lists, tips and the calendar (`FloatShadow`: 18 blur, 5 down, 16%), on a layer of its own so text stays sharp.

## 6. Parts

**Rail** (`MainWindow.Sidebar`). 236 wide, `Rail`, the full height of the window, dark in both themes. From the
top: the app's mark (a blue plate with a folder) with its name in the sign font and its version in mono; search,
with a "Ctrl F" key; "In all projects" or "In this project", only while searching; the project; the screens.
Each screen is a row (`NavItem`): icon, name in the sign font, count in mono at the right. The open screen is
`RailChosen`, with a blue bar at the rail's edge. A count that needs a look (an overdue task, a mail without
details, a match to confirm, a project behind plan) is a solid `Alarm` badge; the others are quiet. Ctrl+1 to
Ctrl+7 open the screens. Light or dark sits at the foot.

**Toolbar** (`ToolStrip`). Across the top of the work area, on `Surface`: New, then the file tools (cut, copy,
paste, rename, delete), then Places and Details, then the running timer. Places gives its room to the map when the
window is narrower than 1240.

**Page title.** The Overview opens with the project's name in the sign font at 32, bold, like a nameplate, with its
description, and its facts and path in mono under it.

**Buttons.** One **main button** (`Primary`, solid blue) per area, for the thing most often done there. **Default
buttons** are `Surface` with a `Line` border. **Quiet buttons** are text only. **Icon buttons** are 34 square, one
Fluent glyph, always with a tip. Focus is a 2-point blue ring. "…" when a window opens; a chevron when a menu opens.

**Grooves and switches** (`Ui.Track`, `Segment`). Choices sit in a `Track` groove; the chosen one is a `Knob`.
A label too long for its row is shortened, with the whole in its tip ("Waiting" for "Waiting on others").

**Cards** (`Ui.Card`). `Surface`, `Line` border, radius 8, 14 to 16 inside, a heading in the sign font at 16.

**Gauges** (`Glance.Tile`, `Glance.Strip`). Side by side in one card, a hairline between them. The label on top in
the sign font, `Muted`; the figure in the gauge font at 38; one line of detail. A figure that is bad news is
`LateInk`, and a 3-point band in the same colour lights along the top of its gauge, like an alarm lamp. A gauge
that opens something lights up under the mouse.

**Chips** (`Glance.Chip`). Status words in the mono font on their soft colour, radius 4, like the tag on a valve and
the badges on the map. In the sign font, "Mail" read as "Mall" at this size; the mono font keeps i and l apart.

**Bars** (`Glance.Bar`). Square-ended (radius 2), `LineSoft` pipe, `Meter` fill; `LateInk` when behind plan. A thin
`Ink` mark shows where the work was planned to be by today.

**Milestone pipeline** (`ProgressView.Pipeline`). On the Progress screen, the project is one pipe made of lengths:
one per milestone, as long as its share, filled as far as it has earned (`Meter`; `LateInk` when late; `SentInk`
when reached), with a `Muted` flange between lengths. What is not yet given to a milestone is a dashed length at
the end. Under each length: its name and "earned of share" in mono. Click a length to open its milestone.

**Map** (`MapView`). A dot grid in `Wire` under everything. The lines are pipes: 2.2 thick in `Wire`, with round
bends and a joint (a dot) where a branch leaves the trunk. The run from the project to the chosen item is the
**flow line**, 2.6 thick in `Accent`, drawn over the others, so you see at a glance where an item lives. Projects
are steel nameplates (`Rail`, `RailInk`, name in the sign font, bold). Folders are nodes on `Raised` with a `Line`
edge, the name in the sign font. Files are leaves: plain until pointed at. Counts ("12 items", "54%") are mono
labels without a chip; only what needs a look gets a chip: notes (blue), to confirm, missing and waiting (amber).
The chosen node is `Chosen` with a blue edge; a drop target is `AccentSoft` with a 2-point blue edge.

**Folders and files** (`Icons`). A folder is slate blue: a back with its tab, a front with a lighter lip. A file is
a sheet with its top right corner folded, in the colour of its kind, with its tag (PDF, XLSX…) in the sign font.

**Tables and sheets.** No vertical lines. Column headings in Caption semibold `Faint`. `LineSoft` between rows.
Empty cells show a faint "·", not a 0.

**Text boxes and drop-down boxes.** `Surface`, `Line` border, radius 6, 32 high. The border turns blue while typing.
A hint inside an empty box is `Faint`.

**Date box and calendar.** Like a text box, with a calendar button. The calendar is `Raised` with `FloatShadow`:
day names in `Faint`, days as rounded cells, today in a blue ring, the chosen day in blue.

**Check box.** 18 square, radius 4; ticked, it fills with blue and shows the tick in `OnAccent`.

**Menus and tips.** `Raised`, `Line` border, `FloatShadow`. The highlighted entry is `Chosen`.

**Timer.** `AccentSoft`, radius 6, a blue dot, the task, the running time, Stop as a small main button, then
change-start and discard.

**Banner.** `WarnSoft` with `WarnInk` text, radius 6, one main button at the right that fixes the problem.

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
| Use `Chosen` and a blue edge for what is chosen | Use blue for a state such as "received" |
| Keep red for alarms: late, overdue, behind | Use red for a button or decoration |
| Use the sign font for names and headings | Set sentences in the sign font |
| Use the gauge font for figures 30 and up | Set small text in the gauge font |
| Use mono for figures that line up | Set sentences in mono |
| Join things with pipes, and light the flow | Draw thin decorative lines that mean nothing |
| Give each area one main button | Put two blue buttons side by side |
| Copy a theme colour before freezing a pen or brush (see MapView) | Freeze a theme brush: it can no longer change |
| Check the dark pictures (40 to 47) after a change | Assume a colour that works in light works in dark |

## 10. Where it lives

| What | Where |
|---|---|
| Colours, light and dark; fonts | `src/App/Theme.xaml` |
| The font files and their licences | `src/App/Fonts` |
| Control styles (buttons, boxes, rail rows, menus, tips, check box, calendar, tables) | `src/App/Theme.xaml` |
| Switching, following Windows, the title bar | `src/App/Themes.cs` |
| The theme choice | `Tracker.Theme`, kept in `theme.txt` |
| Rail, counts, toolbar | `src/App/MainWindow.cs`, `src/App/ToolStrip.cs` |
| Cards, grooves, buttons, text | `src/App/Ui.cs` |
| Gauges, strips, chips, bars, headings | `src/App/Views/Glance.cs` |
| The milestone pipeline | `src/App/Views/ProgressView.cs` |
| The map: dot grid, pipes, flow line, nodes, labels | `src/App/Views/MapView.cs` |
| Folder and file pictures | `src/App/Icons.cs` |
| Heat colours | `TimesheetView.Heat` |
| Pictures of every screen, light and dark; the font check | `tests/Screens` (pictures 40 to 47 are dark) |

### To change a colour

1. Change both values in Theme.xaml.
2. Check the contrast table above: 4.5 to 1 for text.
3. Run the screen check and look at the light and the dark pictures.
4. Update the tables in this document.

## 11. Influences

The look was tuned against a board of about thirty pictures the owner gathered, and against the owner's notes:
an engineer's tool should feel solid, like a steam plant or a pipeline, and warm paper looked like an old tool.
What was taken, in ideas only (nothing is copied):

- **Control-room screens** (high-performance HMI): grey and steel by default, colour only for state, alarms as
  solid red badges.
- **Piping and instrument diagrams**: lines as pipes with bends and joints, a flow path you can follow, tags on
  equipment.
- **Road and plant signs**: a plain, condensed sign font that reads at a glance (Barlow is drawn after them).
- **Game library clients**: a dark rail beside the page, a library of items with counts.
- **Engineering landing pages and dark dashboards**: a dot grid, monospace labels, a sidebar with the project and
  the screens, folder trees.
- **Widget cards and dials**: a small label on top and the figure large under it, like a gauge.
- **Metro maps and tickets**: colour bands for lines, which is how mail sections are coloured.
- **Windows 11 Fluent**: the icon font, the title bar, selection in light blue.
