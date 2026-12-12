# Prompt for Claude Code

This file is rewritten for each new task. Do the **Current task** below, following the standing rules.

## Standing rules (every task)

- Read `Concept.md` and `BuildPlan.md` for the rules of the app; anything here that conflicts with them is a mistake, so ask.
- Tests and manual tries only ever use **copies** of `mine 2.sqlite` (e.g. `test\test.sqlite` with `--sandbox "test"`). Never open or change the real `mine 2.sqlite`. `database_decrypted.db` is read-only.
- **Tell me to close Dokkan Pulse before you build**, so the `.exe` isn't locked and the build actually updates it.
- All tests must pass before committing.
- Commit when the task is done, with a clear message, then **stop** and summarise what changed.

## Current task

**V3.1 – Forms inside the mod** (first milestone of *V3 – Active Skill Transformations*). Work on `main`.

Read the whole **V3** section of `Concept.md` and the **V3 Build Plan** in `BuildPlan.md` first. This
milestone is only the *forms structure*; Add form's starting points, identities, the transformation
section and deleting come in V3.2–V3.4. Don't build those yet, but don't design anything that blocks them.

### 0. First, commit the docs
`Concept.md`, `BuildPlan.md` and `ClaudeCode-Prompt.md` have uncommitted changes (the V3 plan and this
prompt). Commit them as they are, on their own, **before** any code: `Docs: V3 plan (active skill
transformations)`. Don't change their content.

### 1. Forms in `mods.json` (`ModStore`)
- A mod gets a list of **forms**: form mod ID (6 digits, starts with 4), display name, order, and which
  form it transforms from (base or another form — stored now, used in V3.3).
- Old `mods.json` files (no forms) load unchanged; saving keeps the existing fields and format.
- Backups keep copying `mods.json` with the DB as now.

### 2. Form IDs (`IdAllocator` / `ModIdCheck`)
- **Suggest**: form 1 = the mod ID with its first digit changed to **4** (149966 → 449966, 126782 → 426782);
  each later form = the previous form's ID +10,000 (449966 → 459966). If the base mod already starts with 4,
  form 1 = mod ID +10,000. Skip suggestions that aren't free; stay 6 digits starting with 4.
- **Check** a form ID exactly like a new mod ID (every V1/V2 table, both DBs) **plus** `battle_params`
  (`param_no` and the prefix-scheme `id`s), `card_unique_infos` and `card_unique_info_set_relations`; also
  refuse an ID that's already a mod or form in `mods.json`. Must be 6 digits and start with 4.
  (Add the three new tables to the normal mod-ID check too.)

### 3. Form switcher in the editor
- Above the tabs: a switcher **Base · Form 1 · Form 2 …** (form display name + ID), and **+ Add form…**.
- **+ Add form…** (V3.1 version): asks for the form ID (suggested, editable, checked as above), a display
  name, and which form it transforms from (default: the form currently shown). It then creates the form
  **from the transforming form**: copies its two cards with the new IDs (`modID×10` / `+1`),
  `passive_skill_set_id` = form ID, `leader_skill_set_id` = **base** mod ID; creates the form's own empty
  passive set (name / description from the transforming form, editable) and the default 12-Ki SA, like From
  scratch. One save, backup first. (The other starting points and the identity row come in V3.2 — for now
  keep the copied cards' `card_unique_info_id`.)
- When a form is selected, **Card, Categories, Passive, Super Attacks, Active Skill** show and edit only
  that form's rows (all IDs from the form ID); the mod header (name, passive name, description) shows the
  form's passive set. **Leader Skill** stays the base mod's and says it's shared by all forms.
- Unsaved-changes prompts work when switching forms like when switching tabs / leaving the mod.
- The mods list shows how many forms a mod has; searching a form ID finds its mod.

### 4. Safety
- Never touch the base's rows from a form tab (and the reverse). Delete mod / deleting a form are V3.4 —
  until then, **Delete mod… is disabled** for a mod with forms, with a note saying it comes next.

### Then
- Tests: form ID suggestions (incl. base starting with 4, taken IDs skipped) and checks (both DBs, new
  tables, IDs already in mods.json); old mods.json loads; Add form writes exactly the expected cards /
  passive set / SA rows and nothing for the base; every tab reads and writes only the selected form's IDs;
  Leader shared.
- Update `HowToUse.md` (new *Forms* section).
- Commit on `main` as `V3.1: Forms inside the mod`. **Don't** change the version, tag or republish
  `release\DokkanPulse.exe` (that happens when V3 is finished); tell me how to try it in the sandbox.
  Then stop.
