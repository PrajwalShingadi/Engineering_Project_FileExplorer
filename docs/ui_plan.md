# UI plan: the Instrument look

This is the plan for the next look of Project File Tracker. It replaces the 3.2 "Pipeline" look, which was rejected
before it was merged. The plan is in four parts:

- what the design and research literature says;
- the rules and parts that follow from it;
- how each part is built in WPF;
- how quality is checked before anything is shown.

The mockups (Overview for one project and for All projects, light and dark) are the visual spec. The WPF screens are
checked against them.

## 1. The idea in one paragraph

An engineer's control panel, not a web dashboard:

- One neutral surface family, near black or cool white, with no two-tone frame.
- Colour appears only when something needs attention or shows "now".
- Every figure is shown against what it should be: done against planned, hours against working time, due date
  against today.
- Big numbers are drawn as dot-matrix figures, like an instrument readout, and small labels are in mono.
- Every shape has smooth continuous corners: squircles for surfaces, capsules for controls.
- The screens go from the whole portfolio, to one project, to one item.

## 2. What the research says, and what we take from it

These come from my own reading of the works. I did not re-check quotes or page numbers for this plan.

| Source | What it says | What we do |
|---|---|---|
| Hollifield et al., *The High Performance HMI Handbook* (2008); ANSI/ISA-101.01 (2015), HMI for process automation | Plant screens use a grey base. Colour is kept for abnormal states, so an alarm stands out. Values are shown with their normal range and their trend. | Neutral base in both themes. Orange only for late, behind or overdue; amber for due soon; blue only for "now". A number never stands alone: it comes with its plan or target and a small trend. |
| Endsley, "Toward a theory of situation awareness" (Human Factors, 1995) | Awareness has three levels: perceive the state, understand what it means, project what comes next. | Each tile has three layers: the figure (perceive), the comparison or state chip (understand), and the next date or trend (project). |
| Shneiderman, "The eyes have it" (1996) | Overview first, zoom and filter, then details on demand. | All projects overview, then project cards, then one project's overview, then a tab, then one item. Every chart mark opens what it stands for. |
| Tufte, *The Visual Display of Quantitative Information* (1983, 2001); *Envisioning Information* (1990); *Beautiful Evidence* (2006) | Most of the ink should be data. No chartjunk. Small multiples. Sparklines: small, word-sized graphics. | Hairline axes, dashed light grid, no 3D and no shading for effect. The project cards in All projects are small multiples. Each card has a sparkline of progress against plan. |
| Few, *Information Dashboard Design* (2006, 2013); bullet graph specification (2005) | A dashboard is read at a glance on one screen. Bullet graphs show actual against target. Avoid gauges, pies and donuts. | Progress bars carry a mark for where the work should be. No pies or donuts anywhere, even though one reference pin has a donut. |
| Cleveland and McGill, "Graphical perception" (JASA, 1984); Heer and Bostock, "Crowdsourcing graphical perception" (CHI 2010) | People judge position on a common scale best. Length comes next; angle, area and colour shade come last. | Bars and lines on a shared baseline for any value that is compared. Colour shade (the activity matrix) only shows a pattern; the exact value is in the tooltip. |
| Bertin, *Semiology of Graphics* (1967) | The visual variables, and the reorderable matrix. | The activity matrix of projects by week. Each variable has one job: position = value, hue = project or state, shade = how much. |
| Ware, *Information Visualization: Perception for Design* (2012) | Pre-attentive features pop out. Fine detail is read through brightness contrast. About six to eight hues can be told apart. | Text and fine marks rely on brightness contrast. The project palette has five hues plus grey and is never used for state. |
| Munzner, *Visualization Analysis and Design* (2014) | Expressiveness and effectiveness: use the best channels for the most important attributes. | Most important numbers on position or length; secondary ones in labels. |
| Harrower and Brewer, "ColorBrewer.org" (2003) | Qualitative palettes, chosen for colour-blind safety. | The project palette is checked for the common colour-blind types. State is never shown by hue alone: there is always a word or a chip. |
| Ottosson, "Oklab" (2020) | A perceptually even colour space. | Colours are set as OKLCH, so light and dark steps have even brightness. They are written into Theme.xaml as hex. |
| WCAG 2.2 (1.4.3, 1.4.11); APCA (Somers) | Text needs 4.5:1 contrast; UI parts and chart marks need 3:1. | An automated contrast test over every text and mark token pair, in both themes. |
| Bringhurst, *The Elements of Typographic Style* | Track large type tighter and small type looser. Use tabular figures for numbers in columns. Keep few typefaces. | Display at −3.5 %, small mono at +2 %, tabular figures in every table and tile. |
| Müller-Brockmann, *Grid Systems in Graphic Design* (1981); Vignelli, *The Vignelli Canon* (2010) | One grid and few typefaces give order. | A 4 px base grid, 20 px page margin, 14 px gutter and a 5-column tile grid. Two typefaces (Geist, Geist Mono) plus the dot-matrix figures, which are drawn, not set in a font. |
| Norman, *The Design of Everyday Things* (2013) | Signifiers, feedback, mapping. | Chevrons on everything that opens a list. Hover and pressed states on every control. Tab order follows the workflow, from files to time. |
| Fitts (1954); Hick (1952) and Hyman (1953) | Larger, nearer targets are faster to hit. Choice time grows with the number of options. | Controls 38 to 40 px tall. Seven tabs in one bar. Rarely used actions go in a "more" menu. |
| Wertheimer, Gestalt laws (1923) | Proximity and common region group things. | Grouping uses cards and space, not lines. Lines are only for rows inside a card. |
| Figma, "Desperately seeking squircles" (2018); Apple's continuous corners | A circular-arc corner has a jump in curvature where the arc meets the edge. Smoothing the curvature gives the squircle. | Every surface corner is a smoothed squircle (Figma's method, smoothing 0.6). Controls are capsules. |
| Material 3 and Fluent 2 motion guidance | Short, decelerating motion. Respect the system's "show animations" setting. | 120 to 180 ms ease-out. The chosen tab slides. Nothing moves when Windows animations are off. |
| Rams, ten principles | Less, but better. | Every tile and chart has to answer a question the user has. Anything that doesn't is removed. |

The user's own pins (taste references) are used for:
- the capsule tab bar with a raised chosen tab;
- dot-matrix figures and dot columns on dark tiles;
- large rounded cards with the navigation in the centre;
- the orange glow out of black, used for hour bars and live states;
- outline status chips with a coloured dot;
- coloured week strips (the activity matrix);
- folder shortcuts;
- a node timeline (the "Latest" card).

## 3. Rules

1. **One surface family.** The window, top bar and cards share one neutral family. Light: cool grey page, white
   cards. Dark: near-black page, graphite cards. There is no sidebar and no dark rail.
2. **Colour is meaning.**

   | Colour | Meaning |
   |---|---|
   | Ink (white or black) | Data and done |
   | Orange | Behind, late, overdue or missed; also the live timer |
   | Amber | Due soon, or details still to fill in |
   | Ice blue | Now and today |
   | Green | Ahead or done well |
   | Five project hues | Which project. Never state. |

   The chosen tab's icon is the one brand touch in orange.
3. **Every figure has a reference:** planned, working time, due date or last week.
4. **Corners:** surfaces are squircles. Controls, tabs, chips and buttons are capsules. Small markers are squircle
   squares. There are no bevels, no chamfers, no small 2 to 6 px radii and no plain circles. The one exception is the
   dot-matrix dot, which is a display texture, not a corner.
5. **Type:** Geist for text, Geist Mono for meta, paths, times and counts, and drawn dot-matrix figures for the big
   numbers. All UI text is in sentence case.
6. **Depth:** dark mode lifts surfaces by brightness. Light mode uses one hairline ring and a 1 to 2 px soft shadow.
   Floating things (menus, the chosen tab, dialogs) get the one stronger shadow.
7. **Charts are honest:** a zero baseline for bars, a shared scale for comparisons, no 3D, no pies, and exact values on
   hover.
8. **Overview first:** All projects comes first, then the project cards, then one project, then one item. Every mark
   can be clicked.

## 4. Tokens

### Colour

| Key | Light | Dark | Use |
|---|---|---|---|
| Page | #ECEDEF | #0A0A0B | Window background |
| Surface | #FFFFFF | #131315 | Cards and tiles |
| Sunk | #F6F6F7 | #18181B | Notes, inner panels, segmented tracks |
| Raised | #FFFFFF | #232327 | Chosen tab, menus |
| Track | #E2E3E6 | #111113 | Tab bar track |
| Line | #E7E8EB | #1E1E21 | Rows inside cards |
| LineStrong | #D9DADE | #2A2A2F | Outlines of chips and buttons |
| Ink | #0C0C0E | #F4F4F5 | Text, data, done |
| Muted | #5E5F66 | #A1A1A8 | Secondary text |
| Faint | #9A9BA2 | #6A6A72 | Labels, axes |
| DotOff | #F0F1F3 | #1A1A1D | Unlit dots |
| DotMid | #C9CACF | #3A3A40 | Planned and open dots |
| Accent | #F2490F | #FF5B1F | Late, behind, live |
| AccentInk | #C93A08 | #FF7C4A | Orange text |
| Soon | #B87A00 | #F2B33D | Due soon |
| Now | #2B7BD0 | #8EC5F2 | Today |
| Ok | #0F8A52 | #5FD49A | Ahead |
| Project 1 to 5 | #2B7BD0, #5E8A0E, #6D4FD6, #0E9384, #52525B | #8EC5F2, #C9E77A, #B9A6F5, #6FD3C7, #D4D4D8 | Project identity |
| Heat 1, 2, 3 | #FFB27A, #F2490F, #A8300A | #FFC08A, #FF5B1F, #5C1A07 | Hour bars, top to bottom |

The Pipeline keys (Rail*, steel) go away. Every key keeps its Light and Dark pair in Theme.xaml, and no colour is
written in a screen's code.

### Type

| Role | Font | Size / line | Weight | Tracking |
|---|---|---|---|---|
| Page title | Geist | 30 / 36 | 650 | −3.5 % |
| Big number (cards) | Geist | 30 / 34 | 650 | −4 %, tabular |
| Readout | Dot matrix, 5×7 | 56 px tall (pitch 8) | — | 1 dot column between glyphs |
| Card title | Geist | 15 / 20 | 600 | −1.5 % |
| Body | Geist | 13.5 / 20 | 400 | 0 |
| Label | Geist | 12 / 16 | 500 | 0 |
| Meta, paths, times | Geist Mono | 11.5 to 12 | 400 to 500 | +2 % |

Fonts: static instances of Geist and Geist Mono (Regular, Medium, SemiBold, Bold) are cut from the variable fonts with
fontTools. Both are under the SIL Open Font License, and the licence goes in each font folder. Barlow and IBM Plex Mono
are removed.

### Space, size, radius, motion

- **Grid:**
  - 4 px base.
  - Page margin 20 px; gutter between cards 14 px; card padding 20 to 22 px.
  - Row height 44 px. Controls 38 px; buttons 40 px; small buttons 30 px.
- **Radius:**
  - Cards: 22, squircle with smoothing 0.6.
  - Inner panels: 14.
  - Icon buttons: 13 on 38 px.
  - Markers: 0.36 × their size.
  - Capsules: half their height.
- **Motion:**
  - Hover 80 ms.
  - Chosen tab slide 180 ms and page cross-fade 120 ms, with a cubic(0.2, 0, 0, 1) ease-out.
  - None when Windows animations are off.

## 5. Every part, specified

| Part | Shape and behaviour |
|---|---|
| Window frame | The Windows title bar takes the page colour (DWM dark-mode attribute, and the caption colour on Windows 11), so the frame and the app are one surface. |
| Top bar | 68 px tall. Left: app mark and name. Centre: the tab capsule. Right: timer, search, light or dark. |
| Tab capsule | Track in the Track colour with an inner shadow. Each tab is 38 px tall with an icon, label and count in mono (overdue count in orange). The chosen tab is a raised capsule with a soft shadow and its icon in orange. Ctrl+1 to Ctrl+7 switch tabs. Below 1240 px wide, only the chosen tab keeps its label. |
| Project bar | The first card on every tab: a "Project · 1 of 5" caption, the project name as the title, a chevron button that opens the project list (with All projects at the top), facts as mono capsules, and this tab's own actions on the right. On the Map, the file tools (new, cut, copy, paste, rename, delete, places, details) live here, so no separate toolbar row is needed. |
| Buttons | Primary: an ink capsule with page-coloured text. Secondary: a capsule with a hairline outline. Quiet: text only. Icon button: a 38 px squircle. "More": a squircle with three dots, which opens a menu. |
| Inputs, lists, menus | 38 px capsules with a hairline. The focus ring is 2 px orange, 2 px outside the shape, following the same corner. Menus are raised surfaces with a squircle (r 14), rows 34 px tall and a capsule hover. |
| Status chip | An outline capsule (26 px) with a 7 px squircle dot and a word: "18 days late", "Due today", "On plan", "6% ahead". |
| Notice | An amber-tint capsule with a live dot and an action capsule ("Review"). It replaces the old banner. |
| Tile | A card with a title and subtitle, the readout, an instrument chart, and a foot with a label on the left and the value on the right (the value in the state colour). |
| Card | A squircle with a title row (title, legend, actions or a segmented control on the right) and its content. Rows are separated by hairlines. |
| Segmented control | A sunk capsule track with a raised chosen part ("Weeks / Project", "4 weeks / Month / All"). |
| Timer | A capsule with an orange live dot, the time in mono and a squircle stop button. The task name shows on hover. |
| Folder icon | A drawn folder with a back plate, a sheet of paper showing when the folder holds files, a translucent front plate and a top highlight. It is used on the Overview and on map nodes. Empty folders are shown faded. |
| Timeline node | A 31 px squircle with an icon, joined by a 1 px line. The newest node is filled. |
| Map node | A capsule node with a hairline, icon and name, plus a file count in mono; links are 1.5 px curves. The details of the map's look are in phase 4. |
| Scroll bar | 6 px capsule thumb, shown on hover, with no track. |
| Tooltip | A raised squircle (r 10) holding the exact values. |
| Empty state | An icon, one sentence and one action. |

## 6. Visualization kit

Each chart is a small custom WPF element, drawn in one pass with frozen brushes. Its numbers are worked out in Core,
where the tests can reach them.

| Chart | Shows | Data from Core | Click |
|---|---|---|---|
| Dot readout | The tile's figure | (text) | — |
| Dot columns | Progress per week; tasks or progress per project; hours per day; mails per week | Weekly or daily series | The week or day |
| Task blocks | One squircle per task: done, open, overdue, cancelled | Task states | The task |
| Milestone track | Milestones on a dotted line, with today | Milestones with target and reached dates | The milestone |
| Progress against plan | Done line (orange) over a planned dashed line, with milestone flags, today and the gap | Progress history (new) and planned curve (new) | The week, or a flag |
| Hours per day | 28 day bars in the heat gradient, with today marked | Time entries by day | The day in the Timesheet |
| Workload | Stacked weekly hours by project, with the 40 h line | Time entries by week and project | The week |
| Schedule | One capsule per project from start to end: done part in the project hue, the shortfall in orange tint, milestone markers, today line, and % with state on the right | Project span (new), milestones, progress | The project or milestone |
| Activity matrix | Projects × 12 weeks; shade = hours logged | Time entries by week and project | The cell's week |
| Project sparkline | A small multiple of progress against plan | Progress history | The project |
| Bullet bar | Done with a planned mark (lists and rows) | Progress | The row |

New Core methods, in a new `ChartService`, each with logic tests:

- `ProgressHistory(projectId, from, to)`:
  - Weekly done %, rebuilt from each task's `CompletedUtc` and its milestone's share.
  - The chart's label says "marked done", because that is the date the app recorded.
- `PlannedCurve(projectId)`: the planned % at each milestone's target date, straight between them.
- `HoursByDay(projectId?, from, to)` and `HoursByWeekAndProject(from, to)`.
- `MailsByWeek(projectId?, from, to)`.
- `Schedule(today)`: one row per project.
  - Start: the date it was added.
  - End: its last milestone target. **TODO Q1**
  - Also: its milestones with their state, and done and planned %.

## 7. Screens

| Screen | Plan |
|---|---|
| Overview, one project | As in the mockup: project bar with notice, five tiles (progress, tasks, next milestone, time this week, mails), progress against plan, needs attention, time spent, folders, latest, general notes (with the "not encrypted" line), dates. |
| Overview, All projects | As in the mockup: portfolio bar, five tiles across every project, a project card (small multiple) for each, the schedule, workload, activity matrix, and needs attention with project tags. |
| Progress, All projects | New: today Progress shows one project only. With All projects it shows the schedule at the top, then one row per project with a bullet bar and its milestones, in the order of most behind first. |
| Tasks, All projects | Already lists every task. It gains grouping by project, with a project hue tag and per-project counts in the group header. |
| Map | Project bar with the file tools. Capsule nodes, drawn folders, and Places and Details as floating squircle panels. |
| Emails, Timesheet, Timeline, Search, dialogs | Restyled with the same parts. The Timesheet gets the hours-per-day chart above its table. The Timeline uses the node style. Dialogs become raised squircles. |

## 8. How it is built in WPF (no packages)

- **`SquircleBorder`** (a Decorator):
  - Properties: CornerRadius, Smoothing (default 0.6), Background, BorderBrush, BorderThickness, Padding and
    ClipToShape.
  - The path follows Figma's method: four Bézier curves and an arc per corner. The curve is clamped to half the shorter
    side, so a full radius becomes an exact capsule.
  - The geometry is frozen and cached per size. The border is drawn inset by half its thickness, so hairlines stay
    crisp.
  - It replaces `Border` wherever a corner shows.
- **Styles in Theme.xaml:** the button, text box, combo box, menu, tooltip, scroll bar and check box templates are
  rebuilt on `SquircleBorder`, so every screen picks them up.
- **Charts:** `src/App/Charts/`, one FrameworkElement per chart.
  - Each draws itself in `OnRender`, with brushes from the theme.
  - The mouse position is hit-tested to show a tooltip, and clicks open the thing a mark stands for.
  - No chart takes more than 2 ms to draw (timed in the Screens check).
- **Shadows and glows:** no `DropShadowEffect` on lists, because it renders in software and slows scrolling.
  - Soft shadows are drawn as a blurred squircle image, cached per size and theme.
  - Glows are radial gradient brushes.
- **Top bar and tabs:** a custom control.
  - The chosen tab's capsule slides with a TranslateTransform animation.
  - Ctrl+1 to Ctrl+7 switch tabs, and arrow keys move between tabs.
- **Window frame:** DwmSetWindowAttribute for dark mode, the caption colour and rounded corners on Windows 11.
- **High DPI:** layout rounding and pixel snapping, checked at 100, 150 and 200 %.
- **Access:**
  - Each chart has an automation name with a one-line summary.
  - Focus rings everywhere.
  - Windows High Contrast switches to system colours.

## 9. Quality gates, before anything is shown

1. **The mockup is the spec.** Every screen gets a mockup first. The WPF screen from the Windows check is put next to it
   at 1:1 and 2:1, and every difference is listed and fixed until the list is empty.
2. **Automated:**
   - The logic tests (75 now, plus the ChartService tests).
   - The layout check in Screens: no clipping or overlap.
   - The freeze check.
   - A new contrast test over every token pair.
   - Screens at 1240, 1360 and 1920 px wide, light and dark.
3. **Self-review score.** Each item is scored 1 to 5, and a screen ships only at 5 on all of them:
   - grid alignment;
   - corner consistency;
   - type scale;
   - colour = meaning;
   - chart honesty;
   - empty states;
   - light and dark parity;
   - narrow width;
   - 150 % DPI.

## 10. Phases

Each phase is shown to you as pictures from the Windows check, and is merged only when you say so.

| Version | Content |
|---|---|
| 3.2 | Foundation: tokens, fonts, SquircleBorder, restyled controls, top bar with the tab capsule, project bar, window frame. The sidebar goes. It also keeps 3.2's Excel export and light or dark following Windows. |
| 3.3 | Overview for one project, with the visualization kit and the ChartService. |
| 3.4 | All projects: overview, Progress and Tasks across projects, the schedule, workload and activity. |
| 3.5 | Map, Emails, Timesheet, Timeline, Search and dialogs in the same parts. |

## 11. Open questions

- **TODO Q1:** A project's span on the schedule. The plan is: start = the date it was added; end = its last milestone
  target date. Projects with no dated milestone show as open-ended.
- **TODO Q2:** The "Folders" card on the Overview (the project's top folders, which open on the map) is new. Is it
  wanted?
- Still open from before: whether holidays and leave come off working time, and whether exports need project or
  activity codes.
