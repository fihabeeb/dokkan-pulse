# How to use Dokkan Pulse (V3)

Dokkan Pulse builds whole characters in your patches database (`mine 2.sqlite`): the cards, categories,
leader skill, Super Attacks, active skill and passive skills, and since V3 the **forms** a character
transforms into, with their transformations. It reads the game database only to look things up and never
changes it.

## Starting the app

Run `release\DokkanPulse.exe`. Nothing needs installing.

The app finds the **Dokkan Pulse folder** by itself: the folder that holds `codes\`, the databases and
`dokkan_pulse\`. Keep the `.exe` in `release\`, or copy it straight into the Dokkan Pulse folder.

### First run

The first time, the app looks inside the Dokkan Pulse folder for:

| What | Default |
|---|---|
| Patches DB (the one the app writes to) | `mine 2.sqlite` |
| Game DB (read-only) | `database_decrypted.db` |
| Codes folder | `codes\` |

If one of them is missing, a red bar at the top says so. Open **Settings** (top right) and use:

- **Open…** for the patches DB;
- **Choose…** for the game DB;
- **Choose…** for the codes folder.

Your choices are saved in `app_data\settings.json`. Paths inside the Dokkan Pulse folder are saved
relative to it, so the whole folder can be moved.

Settings also has:

- how many backups to keep;
- a button to open the backups folder;
- the theme (Follow Windows / Light / Dark).

## Mods

The start screen lists your mods. Type in the search box to filter by name or mod ID; a form's ID finds
its mod. A mod with forms shows how many it has (hover for their IDs).

- **+ New mod…** creates a mod. The app suggests the next free 6-digit mod ID. Give it a passive name
  (every row uses it), a display name for the app, and the in-game description. Then choose how to start:
  - **Copy an official card** / **Copy one of my mods / cards** – search for the card (either card of a
    pair copies both). Its passive name and description are filled in. Everything the character uses is
    copied into the new mod's own IDs in one save, and the mod opens on the Card tab with a summary.
    The source is never changed. If the card transforms (its active skill has a transformation, efficacy
    103), it asks each time whether to copy only this card or also its forms (see *Copying a character
    that transforms*).
  - **From scratch** – TUR or LR, element, character, card name and **card identity name** (starts as the
    card name); makes both cards and starts the default 12-Ki SA on the Super Attacks tab.
  - **Passive only** – just the mod and its passive set (as in V1).
- **Open** a mod to edit it. **← Mods** goes back.
- **Delete mod…** (under the mod ID in the editor) deletes the whole mod **and all its forms**. It asks
  first, naming the mod and listing what goes: its cards, category rows, Super Attacks (effects and card
  rows), leader skill, active skill (and card row), its own ultimate special, its transformation (103 row
  and its nine `battle_params`), its own card identity (and its set relations), its passive set (rows and
  relations), its own conditions, and its entry in the app's list. For a mod with forms, the question
  lists each form with its ID and what it removes, and the transformations. It's one save with a backup
  first. Rows that aren't the mod's, and the game's built-in conditions, are never touched. An own
  condition or ultimate special that something outside the mod still uses is kept, and the question says
  so.

## Forms

A mod can have **forms**: the characters it transforms into (e.g. 149966 Gogeta → 449966 SSB Gogeta). Each
form is a full second character with its own **form ID** – 6 digits starting with **4** – and all its rows
use that ID exactly like a mod's (cards `<form>0` / `<form>1`, passive set `<form>`, prefix IDs …).

- The bar above the tabs switches between **Base** and **Form 1**, **Form 2** … (name, ID, and what it
  transforms from, e.g. "Form 1 – SSB Gogeta (449966) ← Base"; "← (nothing – not reachable)" after the
  form it transformed from was deleted). The tab you
  were on stays open. If anything on the screen isn't saved, it asks first, as when leaving the mod.
- With a form selected, **Card, Categories, Super Attacks, Active Skill** and **Passive** show and change
  only that form's rows. The header (passive name, display name, description) is the form's own passive
  set and its name in the app (**Save form details**).
- **Leader Skill** is always the base mod's: every form's cards use the base's `leader_skill_set_id`, so
  it's shared by all forms (the tab says so).
- **+ Add form…** asks for:
  - the **form ID**: suggested and checked as you type. Form 1 is the mod ID with its first digit changed to
    4 (149966 → 449966; +10,000 if the mod ID already starts with 4); each later form is the previous form
    +10,000 (449966 → 459966). IDs that aren't free are skipped. It's checked like a new mod ID in both
    DBs, and also against `battle_params`, `card_unique_infos` and `card_unique_info_set_relations`, and
    against your other mods and forms;
  - a **display name** for the app;
  - **Transforms from** – the base or another form (default: the one shown). Saving a transformation
    (below) updates it;
  - the form's **passive name** and **description** (filled in from the transforming form, or from the
    copied card; change them as needed);
  - **Start from** – how the form starts, the same choices as New mod:
    - **The transforming form** (default): its two cards are copied into the form's card IDs (same stats,
      links …), with the form's passive set, the base's leader skill and the form's own card identity
      copied from the transforming form's. The form gets its own empty passive set, and its Super Attacks
      tab starts the default 12-Ki SA ready to fill in.
    - **Copy an official card** / **Copy one of my mods / cards**: as New mod's copy – cards, categories,
      passive set (rows and own conditions), Super Attacks, active skill (and its own ultimate special) and
      the card identity all go into the form's own IDs. The **leader skill isn't copied**: the form's cards
      use the base mod's. The passive name / description come from the copied card.
    - **From scratch**: TUR or LR, element, character, card name and card identity name; the default
      12-Ki SA is started.

  **Create form** writes everything in one save with a backup first and opens the form on its Card tab
  with a summary. The base and the copied card are never changed. When the copied card transforms, it
  asks whether to copy its forms too, as New mod does.
- **Delete form…** (next to **+ Add form…**, shown when a form is selected) deletes that form. See
  *Deleting a form*.

### The transformation

The **Transformation** section on the Active Skill tab (of the base and of every form) makes the form
transform into another one with its active skill. It's enabled once the active skill has been saved.

- **Transforms into** – one of this mod's forms (name + ID). From a form the base can be chosen too (a
  form that turns back into the base); saving asks first.
- **Turn requirement** – default **1**.
- The battle params: **Maximum turns** (0 = permanent), **Begin / End movie** (`effect_packs`, empty = none),
  **Ends if HP above / below %** and **End probability %** (0 = off, 0–100), **Label type** (1
  Transformation, 2 Special Fusion, 3 Fusion …), **Begin BGM ID** (0 = none). The **Returning card** is
  always this form's own awakened card. The panel on the right explains each field.
- **Save transformation** (or Ctrl+S) writes, in one save with a backup first, one efficacy **103** row in
  this active skill (target 1, calc 0, sub-target 0, `eff_val1` = the target's awakened card, `eff_val2` =
  turn, `eff_val3` = this form's ID) and nine own `battle_params` rows (`param_no` = this form's ID, idx
  0–8, IDs `<form>`, `1<form>` … `8<form>`). It also sets the target's *transforms from*. Saving again
  updates the same rows; there's only ever one transformation per active skill.
- **Remove transformation…** asks, then deletes the 103 row and the form's own nine `battle_params` rows.
- In the effects table the 103 row shows as **Transformation → *form name* (*ID*)**. It can't be changed or
  deleted from the effects form; use the section.
- A transformation made outside the app that uses another `param_no` (or one that exists in neither DB)
  is shown with a note; saving gives the form its own nine rows.

### Copying a character that transforms

When the card you copy (New mod, or Add form's copy starts) has a transformation, the app asks:

- **Copy only this card** – copied as before, without its 103 row (it would point to the source's form);
  the summary says so. Its other active effects are copied.
- **Also copy its forms** – the app follows the transformation chain (each 103 row's `eff_val1` is the
  next character's awakened card, found in whichever DB has it) and lists every character with a
  suggested **form ID** (checked as you type; change them before creating). On Create, each becomes a
  form of the mod, copied like Add form's copy (its own IDs, the base's leader skill, its own identity),
  and every transformation is written again pointing to the **new** forms, with its battle params copied
  from the source (idx 6 = the new returning card). If the source's params exist in neither DB (e.g. my
  149966), the defaults are used and the summary says so. A character that's already in the copy (e.g. a
  form that turns back into the base) is pointed to, not copied again. More than 10 forms stops with a
  message.

Everything is one save with a backup first, and the source is never changed. The summary lists each form
and transformation.

### Deleting a form

**Delete form…** deletes the form shown (never the base: use **Delete mod…** for that). It asks first,
naming the form and listing exactly what goes:

- its own rows: its two cards, category rows, passive set (rows and relations), its own conditions, Super
  Attacks (effects and card rows), active skill (card row, its own ultimate special), **its own
  transformation** (103 row and its nine `battle_params`), its own card identity (and set relations), and
  its entry in the app's list;
- **every transformation that points to it** in the base or the other forms of this mod: those 103 rows
  and their nine `battle_params` rows, each named.

Forms that transformed **from** the deleted form are listed too. They're **kept**, but their *transforms
from* is cleared, so they can't be reached in battle until another form transforms into them (save a
transformation into them).

Never touched: the base's rows, the shared leader skill, the other forms' own rows (except the 103 rows
and params pointing to the deleted form), the game's built-in conditions and anything outside the mod. An
own condition or ultimate special still used by something that stays is kept, and the question says so,
naming who still uses it (e.g. *Kept: condition 449966, still used by the base 149966 (passive 2149966)*).
If an active skill **outside this mod** transforms into the form's card, the question warns about it and
leaves it alone.

It's one save with a backup first. Afterwards the editor shows the base.

## The editor's tabs

Every tab saves only its own rows, makes a backup first, and asks before deleting. The panel on the right
explains the field you're in. Every ID is picked by the app from the mod's ID.

- **Card** – both cards (base `<mod>0` and awakened `<mod>1`): identity, element, links, stats and the
  rest of the card columns. **Save card changes**, **Revert**, **Remove cards**. With no cards yet, it
  makes them (TUR or LR, element, character, card name, card identity name). See *Card identity*.
- **Categories** – the categories on both cards: add, remove, reorder (↑ / ↓ or drag), then save.
  **Copy categories from…** (on the right) takes them from another character (see *Copying categories*).
- **Leader Skill** – the leader skill set (name, description) and its rows (timing, target, sub-target,
  effect, the values). **Remove leader skill** deletes the set and its rows. See *Leader skill rows* for
  the form's defaults.
- **Super Attacks** – one entry per SA: the SA (name, multiplier, Lv bonus, description), its card rows
  (style, Ki to launch, animation, bonuses, conditions) and its effects. **+ Add SA** starts the next one
  (12 Ki first, then 18 Ki Hyper). **Delete SA** removes the SA, its effects and its card rows.
- **Active Skill** – the active skill (name, texts, turn, uses, attack, animation, conditions), the mod's
  own ultimate special if wanted, its **Transformation** (see *The transformation*) and its effects. The card
  row goes on the awakened card automatically. **Remove active skill** deletes it, with its transformation
  (and asks separately about the own ultimate special).
- **Passive** – the passive rows, as below.

Conditions on every tab use the same **Builder…** (see *Conditions and the builder*). Conditions a tab
made are deleted with its row when nothing else uses them.

### Making the table taller or shorter

On the **Passive**, **Leader Skill**, **Super Attacks** and **Active Skill** tabs there's a drag handle
(a short grey bar) between the form and the table. Drag it up for a taller table, down for a shorter
one. The form scrolls when it doesn't fit. Each tab's height is remembered in `app_data\settings.json`
for next time. On the Super Attacks and Active Skill tabs the effects table sits under the form, below
the handle, and appears once the SA / active skill has been saved.

### Full-screen editor for long texts

The **⤢** button next to a long text opens it in a large, maximised editor: the passive's **In-game
description**, the SA's **Description** and **Activation text**, the leader skill's **Description**, and
the active skill's **Effect text** and **Condition text**.

- The text wraps to fit the window; line breaks stay exactly as they are (Enter adds a new line).
- **OK** (or Ctrl+Enter) puts the text back in the field. **Cancel** or **Esc** discards the changes.
- Nothing is saved until you use the tab's usual Save.

### Formatting the passive description

For the passive's **In-game description** there are two formatting buttons, both in its full-screen editor
(above the text) and next to the field in the mod's header:

- **★ Line** (Ctrl+Shift+8) puts `*` at the start and end of the line the cursor is on: `ATK +50%` →
  `*ATK +50%*`. Pressed on a line that already starts and ends with `*`, it removes them. Empty lines are
  left alone.
- **Auto format** (Ctrl+Shift+F) goes over the whole text:
  1. every `!1` → `{passiveImg:once}`;
  2. every `perm` as a whole word → `{passiveImg:forever}` (not `permanent`, not inside a tag);
  3. after every `%` → `{passiveImg:up_g}`, unless it's already there (so pressing it twice is safe).

  A short message says what changed, e.g. "2 once, 1 forever, 5 up_g", or "Nothing to format".

Nothing else changes (line breaks and spaces stay as they are). **Ctrl+Z** undoes a step. Nothing is
saved until the usual Save (in the full-screen editor: OK, then Save).

### Copying categories

**Copy categories from…** on the Categories tab:

1. Choose **Official card (game DB)** or **My cards (patches DB)**.
2. Search for the card by name or ID (either card of a pair). Its categories are shown in its order.
3. **Replace my list** makes your list exactly that card's categories. **Add the missing ones** keeps
   your list and adds that card's categories you don't have yet, at the end, in its order, without
   duplicates.

Only official categories are copied. Custom IDs from old mods (7777, 438520 …) are skipped and named in a
note. Nothing is written until you click **Save categories**.

### Card identity

Every mod and form made from V3.2 on (all starts except **Passive only**) has its **own card identity**:
a `card_unique_infos` row with the mod's / form's ID, which both of its cards use. A copy duplicates the
source identity's name and kana (from whichever DB has it; if neither has it, the card name is used with no
kana, and the summary says so) and its `card_unique_info_set_relations` (same sets, IDs in the mod's prefix
scheme: `<mod>`, `1<mod>` …). A form from the transforming form copies that form's identity.

- On the Card tab the identity is an **Identity name** and **Identity kana** field (empty kana = NULL),
  saved with **Save card changes**. A note says where it was copied from.
- Mods made before V3.2 (and forms from V3.1) still show the shared identity picker, plus **Give this mod
  its own identity…**: it copies the identity (name, kana, set relations) into a row with the mod's ID and
  points both cards at it, in one save with a backup first. The original identity is never changed.
- **Remove cards** keeps the own identity; making the cards again reuses it.

### Super Attack and active skill effects

A new SA effect (`specials`) or active skill effect (`active_skills`) starts like a passive row: target
**1**, calc **2**, values **0**; an active effect also sub-target **0** and `efficacy_values` `{}`. Other
fields keep their usual defaults (SA effects: Normal, turn 1, prob 100). **Clear** and adding an effect put
the form back to these. Changing the **effect** by hand resets the values (and `efficacy_values`); loading
an effect keeps its own.

### Leader skill rows

A new leader row starts with: timing **1**, target **2** (allies), sub-target **0**, effect **5** (Ki),
calc **0**, values `[0,0,0]`, no conditions. **Clear** and adding a row put the form back to these.

- Changing the **effect** by hand resets the values to `[0,0,0]` and sets the calc that goes with it in
  official leader skills: 104 → **2**, 82 → **2**, 5 → **0**, 83 → **0**. Other effects keep the current
  calc. You can still change the calc afterwards.
- Loading a row keeps its own values and calc.
- Ctrl+S saves the name / description; it only adds a row once you've filled something in (not the bare
  defaults).

## Passives (rows)

The form at the top of the Passive tab is one passive row, in four parts:

- **When** – timing, turns, chance, once only;
- **Who** – target, sub-target set;
- **What** – effect (efficacy), how it's calculated, the values;
- **Conditions**.

Dropdowns can be searched by number or by name. The panel on the right explains the chosen effect and
what each value means.

**Sub-target set** (`sub_target_type_set_id`) is a dropdown, the same as on the Leader Skill tab: "0 – no
sub-target" plus the game DB's sets, searchable by number or by name (e.g. "Super Heroes" finds 329). The
line under it, and the panel on the right, show what the chosen set means. A number that isn't in the game
DB can still be typed (Enter); it's shown as "not in the game DB's sub_target_types" and saved unchanged.
The table shows it as `329 – "Super Heroes" category`, and **Search rows** finds a row by the set's number
or name.

A new form starts with the defaults: **When it triggers** 1, **Who it affects** 1, **How it's
calculated** 2, sub-target 0, chance 100, values 0, `efficacy_values` `{}`, no conditions.

- **Add as new row** – adds the form as a new passive. The app picks the ID. The form then goes back to
  the defaults for the next row.
- Click a row in the table to edit it, then **Save changes**.
- **Copy to new** – starts a new row from the selected one (the way to add several similar rows).
- **Delete row** – asks first.
- **Clear** – puts the form back to the defaults.
- Changing the **Effect** (`efficacy_type`) by hand resets `eff_value1`–`3` to 0 and `efficacy_values` to
  `{}`. Loading a row or a template keeps their values.
- **Effect ID (intros)** (`passive_skill_effect_id`): leave it empty for none. Empty or 0 is saved as
  NULL, never 0. (The first time 2.0.1 opens a patches DB, rows in your mods that still have 0 are changed
  to NULL in one save with a backup, and the mods list says how many. Mods made before the app aren't
  touched.)

Every save or delete makes a backup first (see *Backups*).

**Search rows** (above the table) filters the rows by ID, effect (number or name), timing, target or
condition ID. With several words, a row must match all of them.

Shortcuts in the editor:

| Shortcut | Does |
|---|---|
| Ctrl+S | Save changes (or add, for a new row; the form then goes back to the defaults) |
| Ctrl+Enter | Add as new row |
| Ctrl+N | Clear the form |
| Ctrl+B | Open the condition builder |

## Conditions and the builder

You can type the condition IDs straight into the box, for example `2122|(1742&1743)`:

- `&` = AND;
- `|` = OR;
- brackets group conditions.

Or click **Builder…**:

- Add conditions from three tabs:
  - **New** – makes a new condition. It shows as `new1`, `new2`, … and gets a real ID when the passive
    is saved.
  - **This mod's** – the own conditions of the **base and every form** of this mod, grouped by owner
    (*Base 149966*, *Form 1 – SSB Gogeta 449966* …), the one you're editing first. Each shows its ID, plain
    words and where it's used. Picking another form's (or the base's) condition only uses its ID: it
    isn't copied and stays owned by that form. The Leader Skill tab sees the forms' conditions too.
  - **Built-in** – the game's conditions. Search by words or ID; category names work too (typing
    `Fusion` finds the type-34 conditions for category 1).
- **AND / OR** sets how the selected group is joined.
- **Add brackets** starts a group with the other operator. The next conditions you add go inside it.
- **↑ / ↓ / Remove** rearrange the list.
- **Edit as text** lets you type the expression instead.
- The Preview shows exactly what will be saved.
- **Use these conditions** puts the result in the form. Then add or save the row.

### Category conditions

Causality types **34** (category cards present), **45** (category and card set) and **67** (all team members
have… with `0` = category) take a **category ID**. On the **New** tab that value becomes a category picker:
type a number or a name (`fusion`) and pick `1 – Fusion`; the category's name shows under it. For 67 it
switches between the picker and a plain number as the first value changes.

- **Categories…** beside the picker opens the list of all categories (ID, name). Search by number or
  name; click a column header to sort by ID or name. It stays open while you build: double-click a
  category or click **Use** to put its ID in the category field you were last in. **Copy ID** copies it.
- A number that isn't an official category (e.g. `7777`, `69420`) can still be used; it's shown as
  *not an official category*.
- Everywhere a condition is described – the builder's lists and Preview, the details panel, and the
  tooltip on the **Conditions** column of the passive, leader skill and SA effect tables – category values
  show the name, e.g. `1206 – 1+ "Fusion" (1) category allies in the deck`.

## Templates

- **Save as template…** stores the form, including its conditions, under a name.
- **Load template…** lists your templates. Search, then:
  - **Load into the form** – the template's own conditions are re-created for the mod you're in;
  - rename a template;
  - delete a template.

Templates live in `app_data\templates.json`.

## Codes

**Codes** (top right) shows the code lists from the `codes` folder: exec timing, efficacy, target, calc
options and causality. Battle params can be viewed but not edited. **Categories (game DB)** lists the
game's categories (the same list as the builder's **Categories…**), view only.

- Search a list and select a code to edit its name, description, notes, and what each value means.
- **+ New code…** adds a code that's missing, for example target type 11.
- **Mark obsolete** greys a code out in the dropdowns.
- **Save** changes only that code's line in its `.txt` file. Changes show in the dropdowns straight away.

## Backups

Before every write, the patches DB is copied to the `backups\` folder (Settings → **Open backups folder**).
Each backup is a pair of files:

- `mine 2_2026-12-01_163000.sqlite` – the database;
- `mine 2_2026-12-01_163000.mods.json` – the matching mods list.

Only the newest backups are kept (20 unless changed in Settings).

**To restore a backup:**

1. Close Dokkan Pulse.
2. Copy the backup `.sqlite` over `mine 2.sqlite`, and rename it to `mine 2.sqlite`.
3. Copy the matching `.mods.json` (same date and time) over `app_data\mods.json`, and rename it to
   `mods.json`.
4. Start the app again.

## Trying things safely (sandbox)

To experiment without touching your real files, work on a copy:

1. Copy `mine 2.sqlite` to `test\test.sqlite`.
2. Run this from the Dokkan Pulse folder:

```
release\DokkanPulse.exe --patch-db "test\test.sqlite" --sandbox "test"
```

In sandbox mode:

- a blue bar shows that sandbox mode is on;
- settings, the mods list, templates and backups are kept in the `test` folder;
- your real `app_data` and `backups` aren't touched.

Other options:

- `--patch-db` and `--game-db` choose the DBs for that run only. They are not saved.
- `--sandbox` alone uses the DBs from the sandbox's own `settings.json`.

## After the app: getting mods into the game

Since 3.1.0 the app makes the SQL file itself – no DB Browser and no formatting script:

1. **Export in Dokkan Pulse:** click **Export** (top right, next to Codes / Settings) or press **Ctrl+E**
   (also inside a mod).
   - The first time, it asks where to save (e.g. `patch.sql`) and remembers it as the **Export file** in
     Settings; after that, Export overwrites that file without asking. Change it in Settings → Export.
   - **Export as…** asks every time (starting where you last saved with it) and doesn't change the Export file.
   - If the open mod has unsaved changes, it asks first: **Save** (as each tab's Save), **Don't save** (export
     what's in the DB) or **Cancel**.
   - Afterwards a summary shows the rows per table, the total, the file size and the path, with **Open folder**
     and **Copy path**.
2. **Patcher:** give that file to the patcher.

The file is what DB Browser's export (data only, column names kept, one row per INSERT) gave after the
formatting script: only `INSERT OR REPLACE INTO "table" (…) VALUES (…);` lines, UTF-8, `\n` line endings.
One difference: a line break stored as CRLF in a description is now one line break; the old route
turned it into two (an extra blank line). The export only reads the patches DB (no backup needed), and the
file is written to a temporary file first, so a failed export never leaves half a file. In sandbox mode it
exports the sandbox DB and remembers the Export file in the sandbox's settings.

Everything the app writes to the patches DB ends up in the export: the passive rows and conditions, and
since V2 also the cards, categories, Super Attacks (`special_sets`, `specials`, `card_specials`), leader
skill and active skill rows (with `card_active_skills` and any own ultimate special). Since V3 it also
includes the forms' rows (the same tables), the transformations' `battle_params`, and the own card
identities (`card_unique_infos`, `card_unique_info_set_relations`). The export always contains every table
that has rows, like the manual export did.

The app keeps its own data (mods list, templates, settings) in `app_data\`, outside the DB, so it never
ends up in the SQL export.
