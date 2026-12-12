# Dokkan Pulse – V1 Build Plan

This plan turns `Concept.md` into an app. Everything here follows the decisions in the concept; where the plan has to make a new call, it's marked **(assumption)** so it can be changed before or during the build.

## 1. Folder layout

Everything lives in `Documents\Dokkan Pulse\`. The app **points to** the existing files; nothing is copied into the source tree.

```
Dokkan Pulse\
├─ Concept.md                  ← the concept (source of truth for decisions)
├─ BuildPlan.md                ← this file
├─ codes\                      ← code lists, read directly by the app (and written back when edited in-app)
│   ├─ exec timing types.txt
│   ├─ efficacy type.txt
│   ├─ target types.txt
│   ├─ calc options.txt
│   ├─ causality conditions.txt
│   └─ battle params.txt       ← not used in V1
├─ database_decrypted.db       ← game data, opened READ-ONLY
├─ mine 2.sqlite               ← patches DB, the one the app writes to (any .sqlite can be chosen)
├─ app_data\                   ← created by the app on first run
│   ├─ settings.json           ← paths to the two DBs + codes folder, backup count
│   ├─ mods.json               ← the app's list of mods (ID, display name, created date)
│   └─ templates.json          ← saved passive templates
├─ backups\                    ← automatic DB backups, created by the app
└─ dokkan_pulse\               ← the source code
    ├─ DokkanPulse.sln
    ├─ src\DokkanPulse.App\     ← WPF app (screens, view models)
    ├─ src\DokkanPulse.Core\    ← logic with no UI (parsing, IDs, conditions, DB access)
    └─ tests\DokkanPulse.Tests\ ← unit + integration tests
```

Why `app_data\` is outside the patches DB: if the mod list or templates were stored as tables in `mine 2.sqlite`, DB Browser would include them in the SQL export and they'd reach the patcher.

## 2. Tech stack

- **C# / .NET 10 (LTS) + WPF**. Native Windows desktop app, good built-in data grid and forms, and it builds to a single `.exe`.
- **Microsoft.Data.Sqlite** for both databases (the game DB opened with `Mode=ReadOnly`).
- **CommunityToolkit.Mvvm** to keep screens and logic separate.
- **xUnit** for tests.
- Requirement on the PC: the .NET 10 SDK (to build) – the published `.exe` can be self-contained so nothing else is needed to run it.

## 3. Core modules (`DokkanPulse.Core`)

| Module | Job |
|---|---|
| `Settings` | Load/save `app_data\settings.json`. Default paths are relative to the `Dokkan Pulse` folder. |
| `CodeLibrary` | Parse the `codes\*.txt` files (tab-separated; header row is the line containing `ID\t`). Exposes, per code: number, name, description, notes, and – for efficacy and causality – what each value field means. Adds `target_type 0 – None`. Flags obsolete codes (e.g. exec timing 17, target 5). Writes edits back to the same `.txt` in the same format. |
| `GameReference` | Read-only access to `database_decrypted.db`. V1: `skill_causalities` only – look up by ID, search, and describe in plain words using `CodeLibrary`. |
| `PatchDb` | All reads/writes to the patches DB. **Every save is one transaction** (passive + relation + conditions together, or nothing). Calls `BackupService` before the first write of each save. |
| `BackupService` | Copies the patches DB to `backups\<name>_<yyyy-MM-dd_HHmmss>.sqlite` before writing. Keeps the newest 20 **(assumption)**, configurable. |
| `IdAllocator` | Mod-ID-based IDs: row *n* (0-based) = `n == 0 ? modId : int(n.ToString() + modId)` → `123456`, `1123456`, … `10123456`. Used for both passives and conditions. Checks a new mod ID is 6 digits and that none of its rows clash with existing IDs in `passive_skills`, `passive_skill_set_relations`, `passive_skill_sets` and `skill_causalities` – in **both** the patches DB and the game DB (a clash with the game DB would overwrite an official row). Suggests a free ID. |
| `ConditionExpression` | Converts between the builder's tree, `source` (`"2129|(1742&1743)"`) and `compiled` (`["|", 2129, ["&", 1742, 1743]]`). Single condition → plain number. Output matches the existing spacing style `{"source": "...", "compiled": ...}`. |
| `Clock` | Single place for timestamps: local time, `yyyy-MM-dd HH:mm:ss`. |
| `Templates` | Load/save `app_data\templates.json`. |

## 4. Database rules (what each action writes)

All timestamps use `Clock`. `created_at` is set on insert; `updated_at` on insert and every edit.

**Create mod** (asks for 6-digit mod ID, display name, passive name, description)
- `mods.json`: add the mod.
- `passive_skill_sets`: `id = modId`, `name = passive name`, `itemized_description = description`, the other two description columns `NULL`.

**Edit mod name/description**
- Update the `passive_skill_sets` row and the `name` of every `passive_skills` row of the mod.

**Add passive row**
- `passive_skills`: `id = IdAllocator` next free row for the mod, `name = mod's passive name`, `exec_game_type = 0`, other fields from the form.
- `passive_skill_set_relations`: `(id, passive_skill_set_id, passive_skill_id) = (passiveId, modId, passiveId)`.
- `skill_causalities`: any **new** conditions from the builder, IDs from `IdAllocator` (separate counter from passives).
- `causality_conditions`: JSON from `ConditionExpression`, or `NULL` if no conditions.

**Edit passive row**
- Update `passive_skills` (+ create any new conditions). ID never changes.

**Delete passive row**
- Delete the `passive_skills` row and its `passive_skill_set_relations` row.
- Any of the mod's own conditions no longer used by any of its rows are deleted too **(assumption)**. Built-in game conditions are never touched.

**Next free ID** – always one after the highest existing row of the mod; gaps left by deleted rows are not reused **(assumption)**, so a row's ID never points to something different later.

## 5. Screens (`DokkanPulse.App`)

1. **First run / Settings** – pick the patches `.sqlite`, the game `.db` and the `codes` folder (defaults pre-filled from the `Dokkan Pulse` folder); backup count.
2. **Mods list** – the app's mods with search; *New mod* button.
3. **Mod editor** (main screen, form + table)
   - Top: mod ID (read-only), display name, passive name, description.
   - Middle: **passive form** – every `passive_skills` field. Searchable dropdowns for `exec_timing_type`, `efficacy_type`, `target_type`, `calc_option` showing `78 – Guard Against All Attacks`; obsolete codes greyed. Value fields relabel themselves for the chosen efficacy type. Buttons: *Add*, *Save changes*, *Clear*, *Save as template*, *Load template*.
   - Right: **details panel** – description, notes and option lists for whichever dropdown is focused.
   - Bottom: **table** of the mod's passive rows (ID, effect name, timing, target, turn, probability, condition summary), with search/filter. Click a row to edit it; *Delete* with confirmation.
4. **Condition builder** (opened from the passive form)
   - Add a condition: *New* (pick causality type → value fields relabel → fill values), *Mod's existing*, or *Built-in* (search the game's conditions shown in plain words, or type an ID).
   - Combine with AND / OR and brackets; live preview of `source` and `compiled`.
   - *Raw JSON* toggle for anything the builder can't express.
5. **Code library editor** – browse/edit the four dropdown lists + causality types; saves back to `codes\*.txt`.

## 6. Build order (milestones)

Each milestone ends with something that runs and can be checked.

| # | Milestone | Done when |
|---|---|---|
| 1 | **Solution + Core skeleton**, `Settings`, `Clock` | Solution builds; settings file is created with default paths. |
| 2 | **`CodeLibrary`** | All 6 `.txt` files parse; tests check e.g. efficacy 78 = "Guard Against All Attacks", 90 has two value labels, calc option 4 = "Equal". |
| 3 | **`IdAllocator` + `ConditionExpression`** | Tests: mod 137942 → 18 IDs matching the DB; every existing `causality_conditions` value in `mine 2.sqlite` round-trips `source ↔ compiled` (except the known broken ones in the To Do list). |
| 4 | **`PatchDb` + `BackupService` + `GameReference`** | Integration tests on a **copy** of `mine 2.sqlite`: create mod → add 3 passives → edit → delete; the resulting rows match the concept's rules; a backup appears before each save. |
| 5 | **Mods list + Mod editor (form + table)** with dropdowns and details panel | A mod can be created and passives added/edited/deleted entirely in the app, with correct IDs, relations and timestamps. |
| 6 | **Condition builder** | New, mod-existing and built-in conditions work; JSON matches existing data style. |
| 7 | **Templates + search/filter** | Save a Guard passive as a template and reuse it on another mod. |
| 8 | **Code library editor + Settings screen** | Edit a code's name in-app; it appears in the `.txt` and the dropdown. |
| 9 | **Polish + publish** | Single `.exe` published to `dokkan_pulse\publish\`; full end-to-end run on a copy of the real DB, then exported with DB Browser and formatted with the usual script to confirm the patcher accepts it. |

## 7. Safety while building

- Development and tests only ever use **copies** of `mine 2.sqlite` (made automatically by the test setup). The real file is only opened when I choose it in the app.
- The game DB is always opened read-only.
- Automatic backups before every write.

## 8. Not in V1

- SQL export, formatting and running the patcher.
- Loading/editing mods made before the app; fixing the data problems in the concept's To Do list.
- Pickers for `sub_target_type_set_id` and `passive_skill_effect_id` (typed manually).
- `battle_params`, and every other table.

## 9. Assumptions to confirm

1. Backups: keep the newest 20.
2. Deleted passive IDs are not reused (next ID is always after the highest).
3. A mod's own condition that's no longer used by any of its rows is deleted automatically.
4. Code lists are edited in place in `codes\*.txt` (rather than a separate JSON file), so there's one source of truth.

---

# V2 Build Plan – Playable Character

Builds on V1; rules and defaults are in `Concept.md` → **V2 – Playable Character**. Same safety rules (copies only, game DB read-only, backup before every write, one transaction per save).

## Screen layout
The mod editor becomes tabbed, one tab per part of the character:

**Card** · **Categories** · **Leader Skill** · **Passive** (V1, unchanged) · **Super Attacks** · **Active Skill**

Each tab uses the V1 patterns: form + table, code dropdowns with the details panel, condition builder where a table has `causality_conditions`, toast messages, unsaved-changes prompts.

## New / extended Core modules

| Module | Job |
|---|---|
| `GameReference` (extended) | Read-only lookups with names + search: `characters`, `card_unique_infos`, `link_skills`, `card_categories`, `ultimate_specials`, `special_views`, `special_bonuses`, `potential_boards`; IDs of every V2 table; leader skill efficacy codes in use (with an example each). |
| `IdAllocator` (extended) | Card IDs `modID×10` / `modID×10+1`; the prefix scheme for categories, card_specials, special_sets, specials, leader_skills, active_skills (each its own counter). |
| `ModIdCheck` (extended) | Refuse a mod ID if any of its card / V2 rows would overwrite a row in **either** DB. |
| `CardDefaults` | TUR / LR defaults and the element-derived fields (`awakening_element_type`, `potential_board_id`). |
| `CharacterCopier` | Copy an official card (game DB) or one of my mods (patches DB) into a new mod: every row re-numbered into the new mod's IDs; built-in conditions kept as IDs, the source mod's own conditions re-created for the new mod. |
| `PatchDb` (extended) | Create / update / delete for every V2 table, same backup + transaction rules; deleting a SA, leader row etc. also removes rows that only it used. |

## Milestones

| # | Milestone | Done when |
|---|---|---|
| V2.1 | **Reference data + ID checks**: extended `GameReference`, element list, extended mod-ID check. | Pickers' data loads with names; mod IDs clashing with any V2 row in either DB are refused (tests with real IDs). |
| V2.2 | **Card tab**: both cards created with the mod; TUR/LR from scratch; shared vs per-card fields; element-derived fields; pickers for character, card identity, link skills 1–7. | Create a TUR and an LR from scratch on a copy; both cards match the defaults table exactly. |
| V2.3 | **Categories tab**: ordered list of official categories, prefix IDs across both cards, reorder / add / remove. | Categories written for both cards with `num` in order. |
| V2.4 | **Leader Skill tab**: name + description, effect rows (efficacy from codes in use, `efficacy_values` as labelled fields where known, e.g. HP/ATK/DEF), conditions via the builder. | A "Ki +3, HP/ATK/DEF +220%" leader skill written like the existing ones. |
| V2.5 | **Super Attacks tab**: SA sets (name, description, multiplier, lv bonus …), their effects (passive efficacy codes + form), and the `card_specials` rows on **both** cards (style, Ki start, `view_id` picker, 1-card view = 0-card +1, special bonus); default 12-Ki SA on new mods. | Add a 12-Ki and an 18-Ki SA; both cards get their rows, effects shared. |
| V2.6 | **Active Skill tab**: set (name, descriptions, turn, limit, conditions, ultimate special / view pickers, BGM), effects, `card_active_skills` on the awakened card only. | An active skill written like mod 154976's. |
| V2.7 | **Starting points**: New mod → *Copy official card* / *Copy one of my mods* / *From scratch (TUR/LR)*. | Copying an official card gives a complete character with no ID clashes and every reference intact. |
| V2.8 | **End-to-end**: build a full character on a copy, export with DB Browser, format, patch, and **play it in-game**. | The character loads, levels, uses its SAs, leader skill, passive and active skill. |

## Not in V2
- Transformations / standby / exchange (`battle_params`, card awakening routes), link skill creation, new categories, Dokkan awakening paths, EZA.
- Editing mods made before the app (still new mods only).


# V3 Build Plan – Active Skill Transformations

See *V3 – Active Skill Transformations* in `Concept.md`.

## New / extended modules

| Module | Job |
|---|---|
| `ModStore` (extended) | A mod holds a list of forms (form mod ID, display name, order); old mods.json loads with no forms. |
| `IdAllocator` / `ModIdCheck` (extended) | Suggest form IDs (first digit → 4, then +10,000); must start with 4; checked free in both DBs across every V1–V3 table incl. `battle_params`. |
| `GameReference` (extended) | `transformation_type_names`, `effect_packs` (movies), BGM IDs for pickers; `battle_params` IDs. |
| `Transformations` | Read / write the 103 row + 9 `battle_params` rows (prefix IDs), one save, backup first; delete both with the form or the transformation. |
| `FormCopier` | New form from the transforming form's cards, or from any official / my card via `CharacterCopier` (passive set = form ID, leader = base mod ID); copying a character with forms (asked each time) re-creates them as forms with re-pointed transformations. |
| `Identities` | Own `card_unique_infos` row (id = mod / form ID) + copied `card_unique_info_set_relations` (prefix IDs) for every new mod and form. |

## Milestones

| # | Milestone | Done when |
|---|---|---|
| V3.1 | **Forms in the mod**: mods.json forms list, form ID suggestion + checks, form switcher in the editor, all existing tabs work per form (Leader shared). | Add Form 1 to a sandbox mod; its tabs read/write only its own IDs; base untouched. |
| V3.2 | **Add form + identities**: start from the transforming form / copy official / copy mine / from scratch; own `card_unique_infos` row for every new mod and form (+ set relations); SA and active effect defaults (target 1, calc 2). | Form cards 4…0/4…1 correct for each start; identity row exists with id = form ID (and for new mods). |
| V3.3 | **Transformation section** on the Active Skill tab: target form, turn requirement, battle params form with pickers + defaults; copying a transforming card asks *only this card / also its forms* and re-creates the forms with re-pointed transformations. | Writes one 103 row + 9 `battle_params` rows like the official ones (tests compare with game rows such as param 1637's layout). |
| V3.4 | **Delete**: delete a form (and the transformations pointing to it), delete mod removes all forms and their battle params. | Nothing of the form left; base intact; built-in rows never touched. |
| V3.5 | **End-to-end**: a base that transforms into Form 1 (permanent) and one that transforms for N turns and reverts; export, format, patch, **play in-game**. | Both transform and (the second) revert correctly in battle. |

## Not in V3
- See *Not in V3* in `Concept.md`.
