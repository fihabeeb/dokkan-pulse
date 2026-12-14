# Prompt for Claude Code

This file is rewritten for each new task. Do the **Current task** below, following the standing rules.

## Standing rules (every task)

- Read `Concept.md` and `BuildPlan.md` for the rules of the app; anything here that conflicts with them is a mistake, so ask.
- Tests and manual tries only ever use **copies** of `mine 2.sqlite` (e.g. `test\test.sqlite` with `--sandbox "test"`). Never open or change the real `mine 2.sqlite`. `database_decrypted.db` is read-only.
- **Tell me to close Dokkan Pulse before you build**, so the `.exe` isn't locked and the build actually updates it.
- All tests must pass before committing.
- Commit when the task is done, with a clear message, then **stop** and summarise what changed.

## Current task

**Write a good `README.md`** at the repo root (the Dokkan Pulse folder; remote
`github.com/fihabeeb/dokkan-pulse`). Docs only – no code changes, no version bump, no republish.

First commit the loose files on their own: `ClaudeCode-Prompt.md` (this file) and `patch_cleaner.py`
(`Docs: prompt, patch_cleaner.py`). Don't add `test-v34\` – add `test-*/` to `.gitignore` instead.

### Who it's for
Someone landing on the GitHub page: me in six months, or another Dokkan modder who has their own
patches DB, a decrypted game DB and a patcher. Assume they know Dokkan modding and SQLite, not this app.

### What it should cover (short, scannable; link to the other docs for detail)
1. **One-paragraph pitch**: a Windows app that builds whole Dokkan Battle characters (cards, categories,
   leader skill, Super Attacks, active skill, passives, transformations / forms) straight into a SQLite
   patches DB, with searchable code dropdowns and a condition builder, then exports the patch SQL. What it
   replaced: hand entry in SQLiteStudio + DB Browser export + a cleaning script.
2. **Features** – grouped bullets, from `HowToUse.md` / `Concept.md`: mods & ID scheme (6-digit mod ID,
   prefix IDs, clash checks against both DBs), the tabs, forms & transformations (103 + battle_params),
   copying official cards / my mods (with forms), condition builder (built-in + own conditions, category
   names), code lists editable in-app (`codes\*.txt`), templates, own card identities, passive text
   formatting, backups before every write, sandbox mode, Export to SQL.
3. **How it fits the pipeline**: a small diagram (Mermaid or text): design → Dokkan Pulse → patches DB →
   Export → patch.sql → patcher → game. Note the app never writes the game DB.
4. **Requirements**: Windows, .NET 10 SDK only to build (the release `.exe` is self-contained); a patches
   DB with the game's table structure; the decrypted game DB (read-only reference); the `codes` folder.
   **Don't** include or link the game DB or any game data, and say it isn't part of the repo.
5. **Getting started**: folder layout the app expects (Dokkan Pulse folder with `codes\`, the two DBs,
   `release\`, `app_data\` created on first run), first-run Settings, running the `.exe`.
6. **Building & testing**: `dotnet build`, `dotnet test`, the publish command actually used for
   `release\DokkanPulse.exe` (read it from the project / history), the reference-export tests that skip
   when `test\reference-export.*` is missing, sandbox command line.
7. **Safety**: backups (newest 20, paired with mods.json), one transaction per save, game DB read-only,
   only edits mods it created, ID clash checks.
8. **Project layout**: `dokkan_pulse\src\DokkanPulse.Core` / `.App` / `tests`, `codes\`, the docs.
9. **Docs**: links to `HowToUse.md` (user guide), `Concept.md` (decisions / data findings),
   `BuildPlan.md`, `SideQuest-UI.md`, `Export-Plan.md`.
10. **Version history**: one line per tag (v1.0.0 … v3.1.0) from the tags / commit messages.
11. **Disclaimer**: fan-made modding tool, not affiliated with Bandai Namco / Akatsuki; use on your own
    files.

### Rules
- **No personal data**: no `C:\Users\...` or OneDrive paths, no email, no real DB contents beyond small
  generic examples (an ID like `123456` is fine). Check `git log` author lines aren't copied in.
- Accurate: every feature / command must exist in the code or docs; don't invent screenshots (leave an
  HTML comment where a screenshot would go).
- Plain, direct English; headings + short bullets; a table of contents if it's long. Aim for something
  readable in a few minutes.
- Also add a short `LICENSE`? **No** – ask me first; just leave a *License* heading saying "Not chosen
  yet".

### Then
- Commit `README.md` and `.gitignore` as `Docs: README`. **Don't push.** Then stop and show me the
  README's outline.
