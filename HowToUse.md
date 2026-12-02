# How to use Dokkan Pulse (V2)

Dokkan Pulse builds whole characters in your patches database (`mine 2.sqlite`): the cards, categories,
leader skill, Super Attacks, active skill and passive skills. It reads the game database only to look
things up and never changes it.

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

The start screen lists your mods. Type in the search box to filter by name or mod ID.

- **+ New mod…** creates a mod. The app suggests the next free 6-digit mod ID. Give it a passive name
  (every row uses it), a display name for the app, and the in-game description. Then choose how to start:
  - **Copy an official card** / **Copy one of my mods / cards** – search for the card (either card of a
    pair copies both). Its passive name and description are filled in. Everything the character uses is
    copied into the new mod's own IDs in one save, and the mod opens on the Card tab with a summary.
    The source is never changed.
  - **From scratch** – TUR or LR, element, character, card identity; makes both cards and starts the
    default 12-Ki SA on the Super Attacks tab.
  - **Passive only** – just the mod and its passive set (as in V1).
- **Open** a mod to edit it. **← Mods** goes back.
- **Delete mod…** (under the mod ID in the editor) deletes the whole mod. It asks first, naming the mod
  and listing what goes: its cards, category rows, Super Attacks (effects and card rows), leader skill,
  active skill (and card row), its own ultimate special, its passive set (rows and relations), its own
  conditions, and its entry in the app's list. It's one save with a backup first. Rows that aren't the
  mod's, and the game's built-in conditions, are never touched. An own condition or ultimate special that
  something outside the mod still uses is kept, and the question says so.

## The editor's tabs

Every tab saves only its own rows, makes a backup first, and asks before deleting. The panel on the right
explains the field you're in. Every ID is picked by the app from the mod's ID.

- **Card** – both cards (base `<mod>0` and awakened `<mod>1`): identity, element, links, stats and the
  rest of the card columns. **Save card changes**, **Revert**, **Remove cards**. With no cards yet, it
  makes them (TUR or LR, element, character, card identity).
- **Categories** – the categories on both cards: add, remove, reorder (↑ / ↓ or drag), then save.
- **Leader Skill** – the leader skill set (name, description) and its rows (timing, target, sub-target,
  effect, the values). **Remove leader skill** deletes the set and its rows.
- **Super Attacks** – one entry per SA: the SA (name, multiplier, Lv bonus, description), its card rows
  (style, Ki to launch, animation, bonuses, conditions) and its effects. **+ Add SA** starts the next one
  (12 Ki first, then 18 Ki Hyper). **Delete SA** removes the SA, its effects and its card rows.
- **Active Skill** – the active skill (name, texts, turn, uses, attack, animation, conditions), the mod's
  own ultimate special if wanted, and its effects. The card row goes on the awakened card automatically.
  **Remove active skill** deletes it (and asks separately about the own ultimate special).
- **Passive** – the passive rows, as below.

Conditions on every tab use the same **Builder…** (see *Conditions and the builder*). Conditions a tab
made are deleted with its row when nothing else uses them.

## Passives (rows)

The form at the top of the Passive tab is one passive row, in four parts:

- **When** – timing, turns, chance, once only;
- **Who** – target, sub-target set;
- **What** – effect (efficacy), how it's calculated, the values;
- **Conditions**.

Dropdowns can be searched by number or by name. The panel on the right explains the chosen effect and
what each value means.

A new form starts with the defaults: **When it triggers** 1, **Who it affects** 1, **How it's
calculated** 2, chance 100, values 0, `efficacy_values` `{}`, no conditions.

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
  - **This mod's** – conditions this mod already made.
  - **Built-in** – the game's conditions. Search by words or ID.
- **AND / OR** sets how the selected group is joined.
- **Add brackets** starts a group with the other operator. The next conditions you add go inside it.
- **↑ / ↓ / Remove** rearrange the list.
- **Edit as text** lets you type the expression instead.
- The Preview shows exactly what will be saved.
- **Use these conditions** puts the result in the form. Then add or save the row.

## Templates

- **Save as template…** stores the form, including its conditions, under a name.
- **Load template…** lists your templates. Search, then:
  - **Load into the form** – the template's own conditions are re-created for the mod you're in;
  - rename a template;
  - delete a template.

Templates live in `app_data\templates.json`.

## Codes

**Codes** (top right) shows the code lists from the `codes` folder: exec timing, efficacy, target, calc
options and causality. Battle params can be viewed but not edited.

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

The app doesn't do these steps. Do them as before:

1. **Close Dokkan Pulse** (or at least don't save while exporting).
2. **DB Browser for SQLite:** open `mine 2.sqlite` and export it to an SQL file
   (File → Export → Database to SQL file).
3. **Format:** run your usual formatting script on the exported SQL.
4. **Patcher:** give the formatted SQL file to the patcher.

Everything the app writes to the patches DB ends up in the export: the passive rows and conditions, and
since V2 also the cards, categories, Super Attacks (`special_sets`, `specials`, `card_specials`), leader
skill and active skill rows (with `card_active_skills` and any own ultimate special).

The app keeps its own data (mods list, templates, settings) in `app_data\`, outside the DB, so it never
ends up in the SQL export.
