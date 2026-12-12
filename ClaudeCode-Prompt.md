# Prompt for Claude Code

This file is rewritten for each new task. Do the **Current task** below, following the standing rules.

## Standing rules (every task)

- Read `Concept.md` and `BuildPlan.md` for the rules of the app; anything here that conflicts with them is a mistake, so ask.
- Tests and manual tries only ever use **copies** of `mine 2.sqlite` (e.g. `test\test.sqlite` with `--sandbox "test"`). Never open or change the real `mine 2.sqlite`. `database_decrypted.db` is read-only.
- **Tell me to close Dokkan Pulse before you build**, so the `.exe` isn't locked and the build actually updates it.
- All tests must pass before committing.
- Commit when the task is done, with a clear message, then **stop** and summarise what changed.

## Current task

**V3.2 – Add form starting points, own card identities, effect defaults.** Work on `main`.

Read the **V3** section of `Concept.md` (*Creating a form*, *Card identity*, and *Fixed / default values*
in V1) and the V3 Build Plan first. V3.1 (forms, switcher, Add form from the transforming form) is done.

### 1. Add form: all starting points
**+ Add form…** asks, after the form ID / name / transforms-from, how to start — the same choices and
pickers as New mod:
1. **From the transforming form** (default) – as V3.1.
2. **Copy an official card** (game DB) / **Copy one of my mods / cards** (patches DB) – reuse
   `CharacterCopier`: everything the character uses (both cards, categories, passive set + rows + own
   conditions, SAs + effects + card rows, active skill + card row + own ultimate special) is copied into the
   **form's** IDs. Differences from New mod's copy: `leader_skill_set_id` = the **base** mod ID and the
   source's leader skill is **not** copied (forms share the base's); the form's passive set name /
   description come from the source (editable).
3. **From scratch** – TUR / LR, element, character, like New mod; default 12-Ki SA started.
- One save, backup first; the source is never changed. Opens the form on its Card tab with a summary,
  like New mod's copy.
- If the copied source's active skill contains a **transformation (efficacy 103)**, keep the current copy
  behaviour for now and show a note ("This card transforms; copying its forms comes in V3.3"). Same for New
  mod's copy. The *copy only this card / also its forms* question is V3.3.

### 2. Own card identity for every new mod and form (`Identities`)
- Every **new mod** (all New mod starting points except *Passive only*, which has no cards) and every
  **new form** (all Add form starting points) gets its own `card_unique_infos` row: `id` = mod / form ID,
  `name`, `kana`, `created_at`, `updated_at`. Both of its cards use `card_unique_info_id` = that ID.
  - **Copying a card** (official or mine): duplicate the source card's identity name + kana (from whichever
    DB has it). If the source's identity exists in neither DB, use the card name and kana NULL, and say so.
  - **From the transforming form**: copy that form's identity name + kana.
  - **From scratch**: the name is asked with the other identity fields (default: the card name), kana NULL.
- Copy the source identity's `card_unique_info_set_relations` too: same `card_unique_info_set_id`s, `id`s in
  the prefix scheme of the new mod / form ID (`ID`, `1ID`, `2ID` …), `card_unique_info_id` = new ID.
- **Card tab**: the identity becomes a **name field** (+ kana) for the mod's own identity row, saved with
  *Save card changes*, with a note of where it was copied from. Replace the V2 identity picker for mods
  that have their own row.
- **Mods made by the app before V3.2** (e.g. 126782) still point to an official / other identity: the
  Card tab shows it as now, plus **Give this mod its own identity…** which duplicates the current identity
  into a new row with the mod's ID (and its set relations), re-points both cards, one save with a backup.
  Same for forms made in V3.1.
- **Delete mod** (and V3.4's delete form later) also deletes the mod's own identity row and its relations;
  never an official identity or anyone else's. Update the delete question's list.
- The ID check already covers both tables (V3.1); make sure a mod's own identity row and relations are
  counted as *its* rows (not clashes) when it's re-checked.

### 3. Super Attack and active skill effect defaults
- New / cleared **SA effect** row (`specials`) and **active skill effect** row (`active_skills`), like the
  Passive tab: `target_type` **1**, `calc_option` **2**, sub-target 0, eff values 0, `efficacy_values` `{}`
  (keep each table's other current defaults). *Clear* and adding a row reset to these; changing the
  efficacy by hand resets the values (not when a row is loaded).
- The transformation's own 103 row (V3.3) will be separate (target 1, calc 0) — don't apply these to it.

### Then
- Tests: each Add form start writes exactly the expected rows into the form's IDs and nothing for the base
  (leader = base, no leader copied); identity rows + set relations for every New mod / Add form start (incl.
  source identity missing in both DBs); *Give this mod its own identity*; delete mod removes the identity
  and relations only; SA / active effect defaults, Clear, add and efficacy change.
- Update `HowToUse.md` (Forms: starting points; Card tab: identity; SA / active effect defaults).
- Include `BuildPlan.md` and `ClaudeCode-Prompt.md` in the commit as they are (I moved *copy with forms* to V3.3).
- Commit on `main` as `V3.2: Add form starting points, own card identities, effect defaults`. **Don't**
  change the version, tag or republish `release\DokkanPulse.exe`; tell me how to try it in the sandbox.
  Then stop.
