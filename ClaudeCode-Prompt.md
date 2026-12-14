# Prompt for Claude Code

This file is rewritten for each new task. Do the **Current task** below, following the standing rules.

## Standing rules (every task)

- Read `Concept.md` and `BuildPlan.md` for the rules of the app; anything here that conflicts with them is a mistake, so ask.
- Tests and manual tries only ever use **copies** of `mine 2.sqlite` (e.g. `test\test.sqlite` with `--sandbox "test"`). Never open or change the real `mine 2.sqlite`. `database_decrypted.db` is read-only.
- **Tell me to close Dokkan Pulse before you build**, so the `.exe` isn't locked and the build actually updates it.
- All tests must pass before committing.
- Commit when the task is done, with a clear message, then **stop** and summarise what changed.

## Current task

**Side quest – category list in the condition builder, and sharing conditions between forms (3.0.2).**
Work on `main`. Two parts: A (categories) and B (forms' conditions).

## A. Category list

When a condition is about a **category**, I want to pick the category from a list instead of looking up
its ID. In `codes\causality conditions.txt` three causality types take a category ID:

| Type | Name | Category value |
|---|---|---|
| 34 | isOverTeamCategoryNum (category cards present: deck / enemy / attacking this turn) | `cau_val2` (`cau_val3` = amount) – 1,240 official conditions |
| 45 | isContainsCardByCategoryAndUniqueInfo | `cau_val2` (`cau_val3` = card_unique_info_set relation) |
| 67 | isAllTeamMembersHasCondition | `cau_val2` **only when `cau_val1` = 0** (1 = name set, 2 = element bitset) |

### 1. Which values are categories (Core)
- A small table in Core (`CausalityValueKinds`) saying which value of which causality type is a
  **category** (34 → val2, 45 → val2, 67 → val2 when val1 = 0). Make it easy to add more types / kinds
  later (e.g. element bitset, card_unique_info_set).
- Categories come from the game DB's `card_categories` (99: id + name, search by number or name),
  already loaded for the Categories tab. A number that isn't an official category can still be typed; it's
  shown as "not an official category" (my custom ones like 7777, 69420 included).

### 2. Builder – New tab
- When the chosen causality type has a category value, that value field becomes a **category picker**
  (same CodePicker style as the other dropdowns: `34 – Fusion`-style entries, searchable), with the
  category's name under it. For 67 it switches between picker and plain number as `cau_val1` changes.
- Next to it, **Categories…** opens a **list of all categories** (ID, name; searchable, sortable by ID or
  name). Double-click / **Use** puts the ID in the field; **Copy ID** copies it. The list can stay open
  while I build (non-modal), and picking from it fills the currently focused category field.
- The details panel explains the field ("Category ID – the category the cards must have") and shows the
  chosen category.

### 3. Showing conditions in plain words
- Everywhere a condition is described (builder Preview / list, **Built-in** and **This mod's** tabs,
  details panel, the passive / leader / SA / active tables' condition text): category values show the
  name, e.g. `34 – 3+ "Fusion" category allies attacking this turn` instead of only the number.
- The **Built-in** tab search also matches category names (typing "Fusion" finds the type-34 conditions
  for category 1).

### 4. Also
- The same list is reachable from the **Codes** screen as a read-only *Categories* view (game DB), so I
  can browse them without opening the builder.


## B. Forms can use each other's own conditions

Today the builder's **This mod's** tab only lists the conditions of the form being edited (its own ID
scheme). The base and all forms of a mod should be able to reuse each other's own conditions.

- **This mod's** tab lists the own conditions of the **base and every form** of the mod, grouped by owner
  (*Base 149966*, *Form 1 – SSB Gogeta 449966* …), the one being edited first. Each shows ID, plain words
  (with category names from part A) and where it's used.
- Picking one from another form just **references its ID** (no copy). It stays owned by that form
  (its ID scheme), and the Leader Skill tab can use the forms' conditions too.
- **Cleanup / deletion must count uses across the whole mod**: deleting a row, an SA, an active skill …
  never deletes an own condition still used by the base or any other form (check the existing cleanup
  already counts every table and every owner, and add tests).
- **Delete form**: a condition owned by the deleted form but used by the base / another form is **kept**,
  and the question says so (already the rule for shared conditions; make sure it applies here). Optional,
  if simple: offer to move it into the user's ID scheme — not required.
- **Copying with forms (V3.3)**: when a copied character's row references a condition owned by another
  character in the same copy (another form), point it to the **copied** condition of that form, not the
  source's. Conditions outside the copy keep their ID as now.
- Templates are unchanged (loading a template still re-creates its own conditions for the form you're in).

### Then
- Tests: the kinds table (34 / 45 / 67 incl. 67 with val1 1 and 2 not being categories); picker shows and
  saves the right `cau_val2`; unknown number kept and labelled; describing official conditions with names
  (pick a few real 34 / 45 / 67 rows from the game DB); Built-in search by category name.
- Tests for B: This mod's tab lists base + forms grouped; a form uses the base's / another form's condition by ID; cleanup and delete form keep a condition used by another owner; copying with forms re-points cross-form conditions.
- Add a short *Side quest – category list in the condition builder* section, and a line under *V3 Decisions* about shared conditions, to `Concept.md` and update
  `HowToUse.md`.
- Version **3.0.2**, republish `release\DokkanPulse.exe`, commit on `main`, tag `v3.0.2`. Then stop.
