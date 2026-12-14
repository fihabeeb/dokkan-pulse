# Dokkan Pulse

A Windows app for building whole **Dokkan Battle** characters straight into a SQLite patches database:
cards, categories, leader skill, Super Attacks, active skill, passives, and the forms a character
transforms into. Every field has a searchable dropdown of game codes, and a condition builder writes the
condition expressions. When you're done, it exports the patch SQL for your patcher. It replaces entering
rows by hand in SQLiteStudio, exporting with DB Browser and cleaning the file with a script.

<!-- Screenshot: the mod editor (Passive tab with the details panel) -->

## Contents

- [Features](#features)
- [How it fits the pipeline](#how-it-fits-the-pipeline)
- [Requirements](#requirements)
- [Getting started](#getting-started)
- [Building and testing](#building-and-testing)
- [Safety](#safety)
- [Project layout](#project-layout)
- [Docs](#docs)
- [Version history](#version-history)
- [License](#license)
- [Disclaimer](#disclaimer)

## Features

**Mods and IDs**
- A mod is one character with a 6-digit **mod ID** (e.g. `123456`). Every row it writes gets its ID from
  that: the first row is the mod ID, the next ones add a prefix (`1123456`, `2123456`, …, then `10123456`).
  The cards are `<mod>0` and `<mod>1`.
- The app suggests the next free mod ID and refuses one whose future rows would clash with an existing row
  in **either** the patches DB or the game DB.
- The mods list can be searched by name or ID; mods are tracked in `app_data\mods.json`, outside the DB.

**The editor's tabs**
- **Card**: both cards (identity, element, links, stats and the other card columns).
- **Categories**: add, remove and reorder categories, or copy them from another character.
- **Leader Skill**: the set and its rows.
- **Super Attacks**: 12-Ki and 18-Ki SAs, their card rows and effects.
- **Active Skill**: the skill, an optional own ultimate special, and the transformation.
- **Passive**: passive rows in four parts (When / Who / What / Conditions), with a details panel that
  explains the chosen effect and each value.

**Forms and transformations**
- A mod can have **forms**, the characters it transforms into. Each form has its own 6-digit form ID
  starting with `4`, and its rows follow the same ID scheme.
- A transformation is the active skill's efficacy **103** row plus its nine `battle_params`. It can be
  permanent or last N turns and revert.
- Deleting a form or a whole mod removes exactly the rows it owns, after listing them.

**Starting a mod**
- Copy an **official card** or **one of your own mods/cards**. Everything the character uses is copied into
  the new mod's IDs, and you can include its forms.
- Start **from scratch** (TUR or LR) or with **a passive only**.
- Each mod gets its **own card identity** (`card_unique_infos` and its set relations).

**Conditions**
- Type the expression directly (`2122|(1742&1743)`) or use the **Builder**. It offers new conditions, the
  mod's own conditions (shared between the base and its forms) and the game's built-in conditions,
  with AND/OR groups and a preview.
- Category conditions (causality types 34, 45 and 67) get a category picker. Category names show
  wherever a condition is described.

**Codes, templates and text**
- The code lists live in `codes\*.txt` (exec timing, efficacy, target, calc options, causality; battle
  params are view-only). You can edit them in the app, and changes show in the dropdowns straight away.
- **Templates** save a passive row with its conditions and load it into another mod.
- **Passive text formatting** (★ Line, Auto format) and a full-screen editor for long texts.

**Safety and output**
- A backup before every write, plus sandbox mode for experiments (see [Safety](#safety)).
- **Export** (Ctrl+E) writes the whole patches DB as `INSERT OR REPLACE INTO` SQL for the patcher. It
  shows a summary of rows per table afterwards.

## How it fits the pipeline

```mermaid
flowchart LR
    A[Character design] --> B[Dokkan Pulse]
    G[(Game DB<br/>read-only)] -. look-ups .-> B
    B --> P[(Patches DB)]
    P --> E[Export<br/>Ctrl+E]
    E --> S[patch.sql]
    S --> T[Your patcher]
    T --> Z[Game]
```

The app only ever **reads** the game DB, to look things up and check for clashes. It writes only to the
patches DB. The patcher step is still yours to run.

## Requirements

- **Windows** (64-bit). The release `.exe` is self-contained, so no .NET install is needed to run it.
- **.NET 10 SDK**, only to build from source.
- A **patches DB**: a SQLite file with the game's table structure (by default `mine 2.sqlite`).
- The **decrypted game DB**, used as a read-only reference (by default `database_decrypted.db`).
- The **`codes`** folder from this repo.

> The game DB, your patches DB and any game data are **not part of this repo** and never will be.
> Bring your own. `.gitignore` excludes `*.sqlite` and `*.db`.

## Getting started

The app expects one folder (the "Dokkan Pulse folder") laid out like this:

```
Dokkan Pulse\
├── codes\                  code lists (from this repo)
├── dokkan_pulse\           source (from this repo)
├── release\DokkanPulse.exe the app (built, see below)
├── mine 2.sqlite           your patches DB        (not in the repo)
├── database_decrypted.db   the game DB, read-only (not in the repo)
├── app_data\               created on first run: settings, mods list, templates
└── backups\                created on first write
```

1. Build the app (below), or put a built `DokkanPulse.exe` in `release\`.
2. Put your two databases in the folder. Other names and places work too; pick them in Settings.
3. Run `release\DokkanPulse.exe`. It finds the Dokkan Pulse folder by walking up from the `.exe`.
4. If something is missing, a red bar says so. Open **Settings** (top right) to choose the patches DB,
   game DB and codes folder. Paths inside the folder are saved relative to it, so the folder can be moved.
5. Create a mod with **+ New mod…**. When you're ready for the game, click **Export** and give the file
   to your patcher.

The full walkthrough is in [HowToUse.md](HowToUse.md).

## Building and testing

From `dokkan_pulse\`:

```
dotnet build
dotnet test
dotnet publish src\DokkanPulse.App -p:PublishProfile=Release
```

- `publish` writes the single self-contained `release\DokkanPulse.exe` (profile:
  `src\DokkanPulse.App\Properties\PublishProfiles\Release.pubxml`).
- Tests never touch your real patches DB. They work on temporary **copies** and open the game DB
  read-only.
- The export reference tests compare the app's export byte for byte with a DB Browser export. They need
  `test\reference-export.sql` and `test\reference-export.sqlite` (local only; `test\` is git-ignored) and
  are **skipped with a message** when those are missing.

**Sandbox mode** runs the app against a copy, with settings, mods list, templates and backups kept in the
sandbox folder:

```
copy "mine 2.sqlite" test\test.sqlite
release\DokkanPulse.exe --patch-db "test\test.sqlite" --sandbox "test"
```

`--patch-db` and `--game-db` choose the DBs for that run only. `--sandbox` alone uses the sandbox's own
settings.

## Safety

- **Backups before every write.** The patches DB is copied to `backups\` together with the matching
  `mods.json`, as a pair with the same timestamp. The newest 20 are kept; you can change the number in
  Settings.
- **One transaction per save.** A save either fully happens or not at all.
- **The game DB is read-only.** It's always opened read-only.
- **Only your mods.** The app edits and deletes only rows belonging to mods it created. Official rows and
  the game's built-in conditions are never touched.
- **ID clash checks** against both databases before a mod ID is accepted.
- **Export is read-only.** It reads the patches DB in one read transaction and writes to a temp file
  first, so a failed export never leaves half a file.

## Project layout

```
dokkan_pulse\
├── DokkanPulse.sln
├── src\DokkanPulse.Core\    data access, ID scheme, copying, conditions, export (no UI)
├── src\DokkanPulse.App\     the WPF app (views, view models, services)
└── tests\DokkanPulse.Tests\ xUnit tests
codes\                       code lists (*.txt) used by the dropdowns
patch_cleaner.py             the old cleaning script the Export replaced (kept for the tests)
```

## Docs

- [HowToUse.md](HowToUse.md): the user guide.
- [Concept.md](Concept.md): decisions and what was learned about the game's data.
- [BuildPlan.md](BuildPlan.md): the milestones the app was built in.
- [SideQuest-UI.md](SideQuest-UI.md): the UI polish pass.
- [Export-Plan.md](Export-Plan.md): the Export feature and its exact output format.

## Version history

| Version | |
|---|---|
| v1.0.0 | First release: mods and passive skills with the ID scheme, conditions, templates, codes, backups |
| v2.0.0 | Whole characters: cards, categories, leader skill, Super Attacks, active skill; delete mod |
| v2.0.1 | Passive tab form fixes |
| v2.0.2 | Leader defaults, copy categories, resizable tables, full-screen text editor |
| v2.0.3 | Sub-target dropdown on the Passive tab |
| v3.0.0 | Forms and transformations, copying with forms, own card identities, deleting forms |
| v3.0.1 | Passive text formatting (★ Line, Auto format) |
| v3.0.2 | Category list in the condition builder; forms share own conditions |
| v3.1.0 | Export to SQL in the app (replaces DB Browser + the cleaning script) |

## License

Not chosen yet.

## Disclaimer

Dokkan Pulse is a fan-made modding tool. It is not affiliated with, endorsed by or connected to Bandai
Namco Entertainment or Akatsuki. It contains no game data. Use it on your own files, at your own risk.
