Status: complete – merged into main.

# Side Quest – Make Dokkan Pulse Look Presentable

A side quest, separate from `BuildPlan.md`. It doesn't block the main milestones and can be picked up between them or after V1.

## Rules

- **Looks only.** No change to what the app writes to the database, how IDs work, or any rule in `Concept.md`.
- **Own git branch** (`ui-polish`), merged only when a step is finished and checked, so the main milestones can carry on untouched.
- **All existing tests must still pass** after every step.
- **Small steps.** Each step below is done and checked on its own; stopping halfway still leaves a working app.
- No new NuGet packages unless a step says so.

## Where it is now

- Plain default WPF look: grey borders, default buttons and grid, Segoe UI 13.
- Colours are typed directly into each screen (`#F3F4F6`, `#DDD`, `#555`, `#FEF2F2` …), about a dozen places, so there's no single place to change the look.
- Labels use raw column names (`exec_timing_type`, `calc_option`).
- Messages appear as plain text under the form.
- No app icon; the window title is always "Dokkan Pulse".

## Look and feel (decided)

| Choice | Decision |
|---|---|
| Base style | WPF's built-in **Fluent theme** (Windows 11 look, no extra package) |
| Light / dark | **Follow Windows**, with a switch in Settings (light / dark / follow Windows) |
| Accent colour | **Dokkan-style orange** – a warm orange in the spirit of the game, not its branding |
| Density | **Compact** – more rows and fields on screen |

## Steps

### 1. Theme foundation
- Turn on the Fluent theme for the whole app, following the Windows light/dark setting, with the orange accent.
- The orange must stay readable in both light and dark (check text on orange and orange on dark backgrounds).
- Move every colour into one place: `Themes/Colors.xaml` (named brushes such as `SurfaceBrush`, `BorderBrush`, `MutedTextBrush`, `ErrorBrush`, `WarningBrush`, `AccentBrush`), and shared styles into `Themes/Styles.xaml`.
- Replace every hard-coded colour in the screens with those names.
- **Done when:** the app looks the same or better, and searching the views for `#` colour codes finds none.

### 2. Type and spacing
- One small scale for text (page title, section title, body, caption) and spacing (4 / 8 / 12 / 16), used everywhere.
- Section headers get a consistent look; forms line up on one grid.

### 3. App shell (top bar)
- Compact top bar: app name, then the two databases as small "chips" with a status dot (green = opened fine, red = problem) and the file name only (full path on hover).
- Sandbox banner and problem banner restyled as proper info / error bars.
- Window title shows where you are, e.g. `Dokkan Pulse – SSJ2 Gohan (123456)`.

### 4. Mods list
- Each mod as a tidy row or card: display name, passive name, mod ID, number of passive rows, created date.
- Big, obvious *New mod* button; the new-mod panel shows the ID check as a coloured hint (✓ free / ✗ clashes, with the suggested ID as a one-click button).

### 5. Mod editor – form
- Group the passive form into labelled sections:
  - **When** – exec timing, turn, once, probability
  - **Who** – target type, sub target set
  - **What** – efficacy type, calc option, effect ID
  - **Values** – eff value 1/2/3, efficacy values
  - **Conditions** – the conditions box and *Builder…*
- Plain-English labels with the real column name underneath in small grey text (e.g. **When it triggers** / `exec_timing_type`).
- Values the chosen efficacy doesn't use are visibly dimmed.
- One clear main button per action (*Add* / *Save changes*); *Delete* in red, away from the others.
- Messages as a small toast/status bar (green = saved, red = error) that fades, instead of text under the form.

### 6. Mod editor – details panel and table
- Details panel as a side card with headings and the option lists formatted as small tables.
- Passive table: alternating row shading, ID in monospace, efficacy shown as a small coloured tag, conditions in monospace, the edited row highlighted.

### 7. Dropdowns (CodePicker)
- Each item shows an ID badge, the name, and a one-line muted description under it.
- Obsolete codes stay greyed; the app-added `0 – None` is marked as added by the app.
- Match the Fluent look for the box and the list.

### 8. Condition builder
- Show the condition tree with **AND** / **OR** as coloured pills and indented groups.
- Each condition labelled with where it comes from: *New*, *This mod*, *Built-in*.
- Preview area in monospace with copy buttons.

### 9. Finishing touches
- App icon (an original design – no game logos or characters) on the window, taskbar and `.exe`.
- Keyboard shortcuts: `Ctrl+S` save, `Ctrl+N` new passive, `Ctrl+Enter` add, `Ctrl+B` open builder, `Esc` cancel.
- Settings switch for light / dark / follow Windows, saved in `settings.json`.
- Remember window size and position.

## Checking each step

- Screenshot before and after.
- All tests pass.
- Run the usual test on a copy (`--sandbox`): create a mod, add/edit/delete passives, use the builder. The rows written must be identical to before the step.
- Close the app before building.

## Not in this side quest

- New features or behaviour changes (those go through `Concept.md` / `BuildPlan.md`).
- Anything that changes the database or the files in `codes\`.
