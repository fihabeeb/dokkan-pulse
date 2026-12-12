# Prompt for Claude Code

This file is rewritten for each new task. Do the **Current task** below, following the standing rules.

## Standing rules (every task)

- Read `Concept.md` and `BuildPlan.md` for the rules of the app; anything here that conflicts with them is a mistake, so ask.
- Tests and manual tries only ever use **copies** of `mine 2.sqlite` (e.g. `test\test.sqlite` with `--sandbox "test"`). Never open or change the real `mine 2.sqlite`. `database_decrypted.db` is read-only.
- **Tell me to close Dokkan Pulse before you build**, so the `.exe` isn't locked and the build actually updates it.
- All tests must pass before committing.
- Commit when the task is done, with a clear message, then **stop** and summarise what changed.

## Current task

**V3.4 – Deleting forms and mods with forms, then release 3.0.0 for my in-game test.** Work on `main`.

Read the **V3** section of `Concept.md` (*Forms inside the mod*: delete rules) and the V3 Build Plan.
V3.1–V3.3 are done.

### 1. Delete form
- **Delete form…** next to the form switcher, for the selected form (not the base). It asks first, naming
  the form and listing exactly what goes, like Delete mod:
  - its two cards, category rows, passive set (rows + relations), its own conditions, SAs (effects + card
    rows), active skill (+ card row, its own ultimate special), **its own transformation** (103 row + its nine
    `battle_params`), its own card identity (+ set relations), and its entry in `mods.json`;
  - **every transformation that points to it** (in the base or other forms of this mod): those 103 rows and
    their nine `battle_params` rows. Name each one in the question.
- Forms whose *transforms from* is the deleted form: listed in the question; they're **kept**, their
  *transforms from* is cleared, and the question warns they can no longer be reached until another form
  transforms into them. (No cascading delete.)
- Never touched: the base's rows, the shared leader skill, other forms' own rows (except the 103 rows and
  params pointing to the deleted form), the game's built-in conditions, anything outside the mod. An own
  condition or ultimate special still used by something else is kept, and the question says so. If an
  active skill **outside this mod** points to the form's card, warn and leave it alone.
- One save, backup first. Afterwards the switcher shows the base.

### 2. Delete mod with forms
- Re-enable **Delete mod…** for mods with forms (remove the V3.1 block in the App and in Core).
- It deletes the base **and all its forms** (everything in §1 for each form, plus the base as now,
  incl. its identity and battle params) in one save, backup first. The question lists the forms with
  their IDs and the transformations.

### 3. Release 3.0.0
- Check the whole V3 flow on a sandbox copy (base → Add form → transformation; copy an official card with
  its forms; delete a form; delete the mod) and fix anything that's off.
- `HowToUse.md`: deleting forms and mods with forms; read the whole guide through for V3 and update the
  title to V3; keep the "after the app" export section correct (battle_params and card_unique_infos now
  reach the export too).
- Version **3.0.0**, republish `release\DokkanPulse.exe`, tag `v3.0.0`.

### Then
- Tests: delete form removes exactly its rows + the transformations pointing to it (whole-DB snapshot
  before / after, everything else identical); forms that transformed from it kept with *transforms from*
  cleared; shared condition / ultimate special kept; outside-mod reference warned and untouched; delete
  mod with a chain of forms leaves nothing of the mod; backups made; version test 3.0.0.
- Commit on `main` as `V3.4: Delete forms and mods with forms; release 3.0.0`. Then stop, and give me a
  short checklist for the in-game test (V3.5): one permanent transformation, and one for N turns that
  reverts.
