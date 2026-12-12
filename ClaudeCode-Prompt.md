# Prompt for Claude Code

This file is rewritten for each new task. Do the **Current task** below, following the standing rules.

## Standing rules (every task)

- Read `Concept.md` and `BuildPlan.md` for the rules of the app; anything here that conflicts with them is a mistake, so ask.
- Tests and manual tries only ever use **copies** of `mine 2.sqlite` (e.g. `test\test.sqlite` with `--sandbox "test"`). Never open or change the real `mine 2.sqlite`. `database_decrypted.db` is read-only.
- **Tell me to close Dokkan Pulse before you build**, so the `.exe` isn't locked and the build actually updates it.
- All tests must pass before committing.
- Commit when the task is done, with a clear message, then **stop** and summarise what changed.

## Current task

**Version 2.0.3 – sub-target dropdown on the Passive tab.** Work on `main`.

At the moment the Passive tab's **Sub-target set** (`sub_target_type_set_id`) is a plain TextBox
(`ModEditorView.xaml`, bound to `SubTargetText` in `ModEditorViewModel`). Make it work the same way as the
Leader Skill tab's sub-target field (`LeaderSkillEditorView.xaml` / `LeaderSkillEditorViewModel`):

### 1. The dropdown
- Replace the TextBox with a `CodePicker` using a `SubTargetPickList` built from `services.Game?.SubTargetSets`
  (same list as Leader Skill and Active Skill: "0 – no sub-target" plus the game's sets, searchable by
  number or name).
- Under it, the same caption line as on the Leader Skill tab: the chosen set's description
  (e.g. 329 → "Super Heroes" for category sets).
- Turn the view model's `SubTargetText` string into a `long? SubTargetId` like the leader tab (keep a
  read-only description property for the caption). Update everything that used the text: building the row
  for save, loading a row, Clear / defaults, Copy to new, templates (save and load), and validation.
- Default stays **0** (new form, Clear, after Add as new row, as in 2.0.1).

### 2. IDs not in the game DB
- A row or template whose sub-target ID isn't in the game DB's `sub_target_types` must still load and save
  unchanged (no silent change to 0). Show it the way the leader picker shows a missing ID (the
  "(not in the game DB's sub_target_types)" text). If the game DB isn't loaded, the picker still accepts
  typed numbers.

### 3. Details panel and table
- When the field is focused/chosen, the right-hand details panel explains the chosen set, like the Leader
  Skill tab does (set ID + description).
- In the passive rows table, show the sub-target as `<id> – <name>` like the leader table (0 → "0 – no
  sub-target"), and keep **Search rows** matching on the ID (and now the name too).

### Then
- Tests: picker list contents/default 0; load → save round-trip keeps the ID (including an ID missing from
  the game DB); Clear / Add / Copy to new / templates use the new property; table text and search by name.
- Update `HowToUse.md` (Passives section: the sub-target dropdown).
- Also add `Concept.md`, `BuildPlan.md`, `ClaudeCode-Prompt.md` and `SideQuest-UI.md` to the commit (they have uncommitted / untracked changes I want in the repo). Don't change their content.
- Version **2.0.3**, republish `release\DokkanPulse.exe`, commit on `main`, tag `v2.0.3`. Then stop.
