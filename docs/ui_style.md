# Project File Tracker: the look

**Drafting table.** The app is the desk an engineer works at: calm paper, dark ink, and one indigo pencil for
what can be done. The work itself (folders, mails, tasks, hours) is what stands out. The app stays quiet around it.

This document is the source of truth for the look. The colours live in `src/App/Theme.xaml`, and every colour
named here is a key there. Version 3.2.

---

## 1. Principles

1. **Calm by default.** Grey paper, white cards, thin lines. Colour is kept for meaning.
2. **One colour means act.** Indigo is for the main button, what is chosen, links and the progress of work.
   Nothing decorative is indigo.
3. **Numbers first.** A screen leads with the figure that answers the question (12 open tasks, 31 h this week, 78%).
   Numbers use tabular figures, so columns line up.
4. **Plain words.** Sentence case, short sentences, no jargon. "Log time…", not "Create time entry".
5. **Both themes, always.** Every screen is checked light and dark. A colour is never written in a screen's code:
   it is a key in Theme.xaml with a light and a dark value.
6. **Windows first.** Windows fonts, Windows icons, the Windows title bar, Windows dialogs to open and save. The
   app should feel like it belongs next to File Explorer.

## 2. Light and dark

- The app follows the Windows setting for apps (Settings, Personalization, Colors, "Choose your app mode").
  When Windows switches, the open window follows at once.
- The sun or moon at the right end of the toolbar chooses: **As Windows is set**, **Light** or **Dark**.
  The choice is kept in `theme.txt` next to the database.
- The title bar takes the theme as well. On Windows 11 it takes the toolbar's colour, so the two run together.
- Not themed, on purpose: message boxes and the Save as window. Windows draws these, and they stay readable in
  both themes.
- How it works: `Themes.cs` owns one brush per colour key and changes the colour inside each brush. Everything on
  screen follows without being built again. The mind map and the heat colours are drawn again on `Themes.Changed`.

## 3. Colour

### Surfaces, from back to front

In light the surfaces get whiter towards the front. In dark they get lighter towards the front, because a shadow
cannot be seen on black: **Canvas, Surface, Raised, Knob**.

| Key | Light | Dark | For |
|---|---|---|---|
| `Canvas` | `#F4F5F8` | `#0E1117` | The window behind everything |
| `Surface` | `#FFFFFF` | `#161B24` | Cards, panels, the toolbar |
| `Raised` | `#FFFFFF` | `#1D2330` | Menus, drop-down lists and tips |
| `Track` | `#ECEEF3` | `#0F131B` | The groove behind tabs and switches |
| `Knob` | `#FFFFFF` | `#283041` | The chosen tab or switch, standing out of its groove |
| `Line` | `#E2E5ED` | `#2A3141` | Borders |
| `LineSoft` | `#EEF0F5` | `#212735` | Rules inside a card, empty bars, empty days |
| `Hover` | `#F1F3F8` | `#1F2533` | Under the mouse |
| `Pressed` | `#E6E9F1` | `#283042` | Pressed, and the highlighted entry of a list |
| `Shade` | `#000000` | `#FFFFFF` | Laid thinly (5 to 10%) over a button under the mouse |

### Text

| Key | Light | Dark | For |
|---|---|---|---|
| `Ink` | `#141824` | `#E8EBF2` | Text |
| `Muted` | `#5D6577` | `#A3ABBC` | Second text: labels, dates, details |
| `Faint` | `#848C9F` | `#737C90` | Hints and "·" for empty cells. Never the only copy of something that matters |

### The accent: indigo

| Key | Light | Dark | For |
|---|---|---|---|
| `Accent` | `#4F46E5` | `#8285F8` | Chosen things, links, rings of focus, bars of progress, today |
| `AccentDark` | `#4338CA` | `#A5A8FF` | Accent text that must stand out more |
| `AccentSoft` | `#EEF0FF` | `#1F2245` | Behind something chosen |
| `AccentFill` | `#4F46E5` | `#5558E8` | The main button |
| `AccentFillHover` | `#4338CA` | `#4649D8` | The main button under the mouse |
| `OnAccent` | `#FFFFFF` | `#FFFFFF` | Text on the main button |

In dark, `Accent` is lighter than `AccentFill`. Indigo text on a dark card has to be light to be read; a button
with white text on it has to be deep. One value cannot do both.

### Meaning

| Pair | Light | Dark | Means |
|---|---|---|---|
| `WarnInk` on `WarnSoft` | `#8A5300` on `#FFF4DD` | `#F2C46D` on `#33270F` | Needs a look: due soon, waiting, a match to confirm |
| `LateInk` on `LateSoft` | `#C62828` on `#FFECEC` | `#FF8A80` on `#3A1A1E` | Late, overdue, behind plan |
| `SentInk` on `SentSoft` | `#17753F` on `#E2F5E9` | `#4ADE80` on `#12301F` | Mails sent; work done |
| `ReceivedInk` on `ReceivedSoft` | `#1D4ED8` on `#E4EDFF` | `#7AA7FF` on `#172544` | Mails received |

Other colours, kept where they are used:

- **Mail sections** (`Ui.SectionColour`): twelve named colours, chosen per section by the user. In dark each is
  lifted 40% towards white. The soft colour is the same hue at 19% over the card.
- **File types** (`Icons.cs`): one colour per kind of file, like the icons in File Explorer. Same in both themes.
- **Map lines**: `Wire`, `#BCC4D6` / `#3B4457`. **Scroll bars**: `Thumb`, `ThumbHover`, `ThumbDrag`.

### Contrast

Measured as WCAG contrast ratios. Text needs 4.5 to 1; large figures and marks need 3 to 1.

| Text | On | Light | Dark |
|---|---|---|---|
| Ink | Surface | 17.7 | 14.5 |
| Muted | Surface | 5.8 | 7.5 |
| Muted | Canvas | 5.4 | 8.2 |
| Accent | Surface | 6.3 | 5.5 |
| Accent | AccentSoft | 5.6 | 4.9 |
| OnAccent | AccentFill | 6.3 | 5.3 |
| OnAccent | AccentFillHover | 7.9 | 6.6 |
| WarnInk | WarnSoft | 5.8 | 9.0 |
| LateInk | LateSoft | 4.9 | 6.8 |
| SentInk | SentSoft | 5.1 | 8.2 |
| ReceivedInk | ReceivedSoft | 5.7 | 6.4 |
| Faint | Surface | 3.4 | 4.1 (hints only) |

### Heat: how full a day was

The timesheet tints a day by the share of a working day logged on it: under a quarter, under a half, under 90%,
and a full day or more. The tint is `Accent` at four strengths.

| | Under ¼ | Under ½ | Under 90% | Full |
|---|---|---|---|---|
| Soft (week cells, month days) | 10% | 18% | 28% | 40% |
| Strong (the year's squares, the legend) | 25% | 45% | 70% | 100% |

An empty day is `LineSoft`. A weekend day in the month is `Canvas`, so the working week reads as a band.

## 4. Type

One family: **Segoe UI**, the Windows font. Icons: **Segoe Fluent Icons**, falling back to Segoe MDL2 Assets on
Windows 10.

| Role | Size | Weight | Used for |
|---|---|---|---|
| Figure | 24 | Semibold | The number on a tile, the total of a timesheet |
| Welcome | 22 | Semibold | The first start |
| Title | 16 | Semibold | The period on the timesheet ("Week 51 · 14–20 Dec 2026") |
| Heading | 14 | Semibold | The heading of a card |
| Body | 13 | Regular | Everything else; the window's own size |
| Small | 12 | Regular or Medium | Labels on tiles, table cells, chips |
| Caption | 11 to 11.5 | Regular | Details under a figure, column headings, legends |

- Numbers that sit in columns or change while you look (tiles, the timer, hours) use **tabular figures**.
- Text is drawn in Display mode with layout rounding, for sharp text at 100% and 125% scale.
- Segoe UI Variable is not used: WPF draws only part of it, it is not on Windows 10, and text widths would differ
  from the screen check.

## 5. Space and shape

- **A 4-point grid.** Gaps are 4, 8, 12 or 16. A screen has 14 around it; a card has 14 or 16 inside it; tiles and
  cards are 12 apart.
- **Rounded corners**, rounder as things get bigger:

| Radius | For |
|---|---|
| 5 | Check boxes, small hover areas |
| 6 | Table cells, list rows, menu entries, chips |
| 7 to 8 | Buttons, text boxes, drop-down boxes, tabs, tips |
| 10 to 11 | Grooves, menus and drop-down lists |
| 12 | Cards and tiles |
| 18 | The timer pill |

- **Depth.** Cards are flat: a white surface and a 1-point `Line` border. Only what floats has a shadow: menus,
  drop-down lists and tips (`FloatShadow`: 18 blur, 5 down, 16%). The shadow is a layer of its own behind the
  content, because a shadow on text in WPF turns off its sharp ClearType edges.

## 6. Parts

**Buttons.** One **main button** (`Primary`, indigo) per area, for the thing most often done there: Log time…,
Save, + New project. **Default buttons** are white with a border. **Quiet buttons** are text only, for second
actions (Today, Export, 40 h a week…). **Icon buttons** are 34 square, one Fluent glyph, always with a tip.
A button that opens a window ends in "…"; one that opens a menu ends in a small chevron.

**Grooves and switches** (`Ui.Track` and the `Segment` style). A row of choices sits in a `Track` groove; the
chosen one stands out as a `Knob` with a border and semibold text. Used for Week / Month / Year, Notes / History /
Preview, and the status of a task.

**Tabs.** The same groove, with a Fluent icon before each name: Map, Overview, Emails, Tasks, Progress, Timesheet,
Timeline.

**Cards** (`Ui.Card`). `Surface`, `Line` border, radius 12, 14 to 16 inside. A heading in Heading type.

**Tiles** (`Glance.Tile`). What is counted on top in Small Medium `Muted`; the figure in Figure type; one line of
detail in Caption `Muted`. A tile that opens something shows its edge under the mouse and has the hand cursor.
A figure that is bad news is `LateInk`.

**Chips** (`Glance.Chip`). Status words on their soft colour, radius 8, Small semibold.

**Bars** (`Glance.Bar`). 6 high, rounded ends, `LineSoft` track. A thin `Ink` mark shows where the work was
planned to be by today.

**Tables and sheets.** No vertical lines. Column headings in Caption semibold `Faint`. Rows 38 high, `LineSoft`
between them. In the week sheet the days share the width equally (52 to 92 wide each); the task names take the
rest. Empty cells show a faint "·", not a 0.

**Text boxes and drop-down boxes.** `Surface`, `Line` border, radius 8, 32 high. The border turns `Accent` while
typing. A hint inside an empty box is `Faint`.

**Date box** (the `DatePicker` style). Like a text box, with a calendar icon button at the right. The calendar it
drops down is a `Raised` panel with `FloatShadow`, radius 10: day names in Caption `Faint`, days as 7-radius cells.
Today has an `Accent` ring; the chosen day fills with `AccentFill`; days of the next and last month are `Faint`.
A date box hands its calendar the `DropCalendar` style itself, because it would otherwise get none.

**Check box.** 18 square, radius 5, a `Faint` border that turns `Accent` under the mouse. When ticked it fills with
`AccentFill` and shows a white tick.

**Menus and tips.** `Raised`, `Line` border, `FloatShadow`. Menu entries are 6-radius rows that turn `AccentSoft`
when highlighted; keys and ticks sit at the right in `Faint`.

**Timer pill.** `AccentSoft`, radius 18, a dot, the task, the running time in semibold, Stop as a small main
button, then change-start and discard as icon buttons.

**Banner.** `WarnSoft` with `WarnInk` text, radius 10, one main button at the right that fixes the problem.

**Windows.** `Canvas` behind fields; buttons at the bottom right, the main one first, then Cancel.

## 7. Motion

None. State changes (hover, chosen, pressed) are instant. The app is a tool used all day, and the screen check
counts the milliseconds it takes to show a folder. If motion is added later, keep it under 150 ms, never let it
delay input, and leave it out when Windows has animations turned off.

## 8. Words

- Sentence case everywhere: buttons, tabs, headings, menus. No capitals for effect.
- Short sentences. Say what happens: "Delete the time entry of 1 h 30 min?" not "Are you sure?".
- "…" when a window opens before anything is done.
- Never "happened at" for a change the app only detected.
- Numbers with units: "31 h", "1 h 30 min", "78%". Empty is "·" in a cell, or a sentence that says what to do.

## 9. Do and don't

| Do | Don't |
|---|---|
| Take colours from Theme.xaml by key (`Ui.Colour("Muted")`) | Write `Color.FromRgb(...)` or `Brushes.White` in a screen |
| Give each area one main button | Put two indigo buttons side by side |
| Use `Faint` for hints | Put the only copy of a fact in `Faint` |
| Copy a theme colour before freezing a pen (see MapView) | Freeze a theme brush: it can no longer change |
| Use a soft background and dark text for status | Use pure red or green text on white |
| Put new floating parts on a separate shadow layer | Put a shadow effect on text |
| Check the dark pictures (40 to 47) after a change | Assume a colour that works in light works in dark |

## 10. Where it lives

| What | Where |
|---|---|
| Colours, light and dark | `src/App/Theme.xaml`, `Name.Light` and `Name.Dark` |
| Control styles (buttons, boxes, tabs, menus, tips, check box, tables) | `src/App/Theme.xaml` |
| Switching, following Windows, the title bar | `src/App/Themes.cs` |
| The theme choice | `Tracker.Theme`, kept in `theme.txt` |
| Cards, grooves, buttons, text | `src/App/Ui.cs` |
| Tiles, chips, bars, headings | `src/App/Views/Glance.cs` |
| Heat colours | `TimesheetView.Heat` |
| Pictures of every screen, light and dark | `tests/Screens` (pictures 40 to 47 are dark) |

### To change a colour

1. Change both values in Theme.xaml.
2. Check the contrast table above: 4.5 to 1 for text.
3. Run the screen check and look at the light and the dark pictures.
4. Update the tables in this document.

## 11. Influences

- **Windows 11 Fluent**: the icon font, rounded controls, the title bar, grooves for switches.
- **Drawing offices**: paper, ink and one colour for marks, which is where the name comes from.
- **The year grids of code hosts**: a square per day, tinted by how much was done.
- **Calm dashboards**: a figure first, its meaning in one line under it, no chart where a number will do.
