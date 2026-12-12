# Prompt for Claude Code

This file is rewritten for each new task. Do the **Current task** below, following the standing rules.

## Standing rules (every task)

- Read `Concept.md` and `BuildPlan.md` for the rules of the app; anything here that conflicts with them is a mistake, so ask.
- Tests and manual tries only ever use **copies** of `mine 2.sqlite` (e.g. `test\test.sqlite` with `--sandbox "test"`). Never open or change the real `mine 2.sqlite`. `database_decrypted.db` is read-only.
- **Tell me to close Dokkan Pulse before you build**, so the `.exe` isn't locked and the build actually updates it.
- All tests must pass before committing.
- Commit when the task is done, with a clear message, then **stop** and summarise what changed.

## Current task

**V3.3 – The transformation (efficacy 103 + battle params), and copying characters with their forms.**
Work on `main`.

Read the **V3** section of `Concept.md` (*How the game does it*, *The transformation*, *Copying a character
that has transformations*) and `codes\battle params.txt` first. V3.1 and V3.2 are done.

### 1. `Transformations` (Core)
A transformation belongs to the **transforming** form (the base or a form) and is stored as:
- **One `active_skills` row** in that form's active skill set (`active_skill_sets.id` = its mod / form ID):
  next ID from the active_skills prefix counter, `efficacy_type` **103**, `target_type` **1**, `calc_option`
  **0**, `sub_target_type_set_id` **0**, `eff_val1` = the target form's **awakened** card (`targetID×10+1`),
  `eff_val2` = turn requirement, `eff_val3` = `param_no`, `efficacy_values` `{}`, `thumb_effect_id` /
  `effect_se_id` as the other rows of the set. **At most one** 103 row per set (no official set has two).
- **Nine `battle_params` rows**: `param_no` = the transforming form's mod / form ID; `idx` 0–8; `id` in the
  prefix scheme (idx 0 → ID, idx n → `n‖ID`, e.g. 449966, 1449966 … 8449966); timestamps from `Clock`.

| idx | Field | Default |
|---|---|---|
| 0 | Maximum turns (0 = permanent) | 0 |
| 1 | Begin movie (`effect_packs.id`, 0 = none) | 0 |
| 2 | End movie (`effect_packs.id`, 0 = none) | 0 |
| 3 | Ends if HP above % (0 = off) | 0 |
| 4 | Ends if HP below % (0 = off) | 0 |
| 5 | End probability % | 0 |
| 6 | Returning card | the transforming form's awakened card – always filled automatically, not editable |
| 7 | Label type (`transformation_type_names.battle_param_value`) | 1 – Transformation |
| 8 | Begin BGM ID (0 = none) | 0 |

- Create / update / remove in **one save, backup first**; removing deletes the 103 row and all nine
  `battle_params` rows (only the mod's own, by ID). Saving also updates the target form's *transforms from*
  in `mods.json`.
- Validation: target must be one of **this mod's** forms (never itself; the base can be a target only from a
  form, i.e. a revert-style chain is allowed but warn); HP % 0–100; probability 0–100; label type must exist;
  movie IDs must exist in `effect_packs` when not 0.
- Add `transformation_type_names` (34) and `effect_packs` (name + pack / scene name, searchable) to
  `GameReference`.

### 2. Transformation section (Active Skill tab)
- On the Active Skill tab of the base and of every form: a **Transformation** section with *Transforms
  into* (picker of this mod's forms: name + ID), *Turn requirement* (default **1**), and the battle params
  fields above with pickers for label type and movies, the returning card shown read-only, and the right
  panel explaining each field (from `battle params.txt`).
- Buttons: **Save transformation**, **Remove transformation…** (asks first). Ctrl+S on the section saves it.
- The section is enabled once the active skill itself has been saved (it needs the set); until then a note
  says so.
- In the effects table the 103 row shows as **Transformation → <form name> (<ID>)** and can't be edited or
  deleted from the effects form (it points to the section). The SA / active effect defaults from V3.2 don't
  apply to it.
- The form switcher shows each form's *transforms from* (e.g. "Form 1 – SSB Gogeta 449966 ← Base").

### 3. Copying a character that transforms (New mod and Add form)
- When the copied source's active skill has a **103** row (official or mine), ask each time:
  **Copy only this card** or **Also copy its forms**.
- **Only this card**: copy as now but **leave out the 103 row** (it would point to the source's form) and
  say so in the summary; its other active effects are copied.
- **Also copy its forms**: follow the chain from the source: the 103 row's `eff_val1` is the target's
  awakened card; the target character is that card pair (`eff_val1` and `eff_val1−1`, in whichever DB has
  them). For each target:
  - make a **form** of the new mod (ID suggested like Add form, checked; shown in the confirmation so I can
    change them before anything is written), copied with `CharacterCopier` into the form's IDs, leader =
    base, own identity (V3.2);
  - write its transformation like §1, pointing to the **new** form, with `battle_params` values copied from
    the source's `param_no` (idx 0–5, 7, 8; idx 6 = the new returning card). If the source param doesn't
    exist in either DB (e.g. my 149966), use the defaults and say so;
  - continue with that target's own 103 row; a target that's already in the copy (e.g. back to the base)
    is pointed to, not copied again; stop with a clear message after 10 forms.
- Everything (new mod / form + all copied forms + transformations + battle params + mods.json) is **one
  save** with a backup first; the source is never changed. The summary lists each form and transformation.
- Remove the V3.2 "copying its forms comes in V3.3" note.

### Then
- Tests: the 103 row and nine battle_params rows match the official layout (compare with game param 1637
  and active_skills row for set 386: same columns, idx order, target / calc / sub-target); defaults;
  update / remove; validation; one 103 per set; *transforms from* updated; the 103 row protected in the
  effects table; copying with forms from an official card with a chain (e.g. 1034031 → 4034041) and from one
  of my mods with a missing param (149966 → 449966), including a cycle back to the base; *only this card*
  drops the 103 row.
- Update `HowToUse.md` (Forms: the transformation; copying with forms).
- Commit on `main` as `V3.3: Transformations and copying with forms`. **Don't** change the version, tag or
  republish `release\DokkanPulse.exe`; tell me how to try it in the sandbox. Then stop.
