I have the ability to patch in mods for dokkan battle.

The way this works is by giving the 'patcher' an SQL file containing all

that i want to add into the game.

The issue is manual SQL writing is very long, and I had many different patches, so I created a database file to store all these patches. I also add new entries directly into the database, and then I generate an SQL file from that database to give to the 'patcher'.

Adding entries to a DB Makes the process faster, but I want to go a step above that now.


When adding patches, I add them directly via SQLLiteStudio, then use DB Browser to get an SQL file, then run a script to format it properly, then finally give it to the patcher.


I want 1 tool, a windows application, that can accelerate the whole process.


## Features

The main process i want to expedite is the data entry.

The following is an example entry into the 'passive_skills' table.

```SQL
5137942	Strongest in the Universe	1	0	81	1	0		2	1	0	100	{"source":"868","compiled":868}	0	0	100	{}	2024	2024
```

Its structure is

[id, name, exec_timing_type (int; when exactly this passive is triggered), exec_game_type (always 0 for my purposes), efficacy_type (int; the passive effect itself), target_type (int; who this passive affects [self, allies, enemies, etc.]), sub_target_type (int; narrows down target_type [for example, "Super Saiyan" allies], it links to a different table called sub_target_type_set), passive_skills_effect_id (int, can be null; its for intros, linked to another table), calc_option (int, the way a buff should be applied if the efficacy_type is for increasing stats), turn (int; how many turns the passive lasts for), is_once (bool [0 or 1], if this passive entry is only once), probability (int, chance of activating), causality_condition (json, used to call stuff from a different table. its the condition for if this passive skill activates or not), eff_value 1 (int, parameter for efficacy_type), eff_value 2 (int, parameter for efficacy_type), eff_value 3 (int, parameter for efficacy_type), efficacy_values (json, also a parameter for efficay_type), created_at, updated_at]

I can provide the database schema if needed.

The following parts of the passive_skills table have values understood by the game and are not determined by me, i use the value i want to correspond to the effect I want:

- exec_timing_type
- efficacy_type
- target_type
- calc_option


I can provide all the values for these and what they mean aswell


This application is meant to look like a database entry thing. I want this application to help speed up inserting data into the db by having a dropdown option on everything that has a predefined value by the game, so i dont have to look up things each time. For example, i want to give my character the 'guard' ability, the app should have a drop down for "efficacy_type" listing all the ones available so i can scroll through and easily find "78", which gives guard to that passive.

For V1, i want to focus on just adding data into "passive_skills", "passive_skill_set_relations", "passive_skill_sets" and "skill_causalities", later versions will automatically generate data for other tables as needed.


## V1 Decisions

### Scope
- V1 covers **data entry only**: the app reads and writes rows in my existing patches database (.db).
- Exporting to SQL, formatting, and feeding the patcher stay manual for now (DB Browser + my script). Automating those is a later version.
  - 3.1.0: **Export** in the app replaces DB Browser's export + the formatting script (same file, written directly; a stored CRLF is now one line break). Feeding the patcher stays manual.
- V1 tables: `passive_skills`, `passive_skill_set_relations`, `passive_skill_sets` and `skill_causalities` (see below).
- V1 is for **new mods only**. Mods already in the DB (made before the app) aren't loaded or edited; editing/deleting applies to mods created in the app.

### Working with the database
- I choose which `.sqlite` file the app opens (it remembers the last one).
- The app **backs up the database automatically before every write**, so a mistake can always be undone by restoring the backup.
- I design every character in a Word doc first and give them their mod ID there; the app is where that design gets entered.

### Mods and IDs
- The app is organised around **mods**. Creating a mod always asks for the **mod ID** (always 6 digits, e.g. `123456` for Super Saiyan 2 Gohan).
- Passive skill IDs are derived from the mod ID automatically:
  - 1st passive row: `123456`
  - 2nd: `1123456`
  - 3rd: `2123456`
  - 4th: `3123456`, then `4123456`, and so on.
  - The prefix keeps counting past 9: the 11th row is `10123456`, the 12th `11123456`, etc.
- The app works out the next ID for the mod, so I never type passive IDs by hand.
- New mod IDs must be **6 digits** (the standard). 7-digit IDs (e.g. `7793057`) are all old mods; the patcher accepts them, but the app doesn't create new ones.
- The app checks that a new mod ID isn't already used in `passive_skills`, `passive_skill_set_relations` or `passive_skill_sets` before creating it.
- The check covers **both databases**, because patching a row whose ID already exists in the game replaces the official one:
  - my patches DB: `passive_skills`, `passive_skill_set_relations`, `passive_skill_sets`, `skill_causalities`
  - the game DB: the same four tables
  - A mod ID is refused if any of its future rows (the mod ID itself or any prefixed ID) already exists. About 2,600 of the possible 6-digit IDs would hit an official game row within their first 50 rows (e.g. `100000`, whose rows `2100000`, `3100000`… are official relation IDs), so the app suggests a free ID instead.
- The app keeps **its own list of mods**, each with a mod ID and a name (e.g. "SSJ2 Gohan – 123456"), and shows passive rows grouped under their mod.
- The **passive name** (e.g. "Strongest in the Universe") is set once on the mod and filled into the `name` of every `passive_skills` row automatically.
- Older rows with longer IDs (e.g. `60040248790`, `90040248790`) use an old numbering scheme. The app ignores them and never edits them; they stay in the DB because the patcher still accepts them.

### Passive skill set relations (V1)
- Every time the app adds a `passive_skills` row, it also adds the matching `passive_skill_set_relations` row:
  - `id` = the passive skill's ID
  - `passive_skill_set_id` = the mod ID
  - `passive_skill_id` = the passive skill's ID
  - e.g. passive `2137942` → relation `(2137942, 137942, 2137942)`
- Deleting a passive row also deletes its relation row, so nothing is left orphaned.
- `created_at` / `updated_at` are filled the same way as for passive rows.

### Passive skill set (V1)
- Creating a mod also creates its `passive_skill_sets` row:
  - `id` = the mod ID
  - `name` = the passive name
  - `itemized_description` = the passive's in-game description text, which I type into the mod (multi-line)
  - `sougou_only_itemized_description` / `kobetu_only_itemized_description` are left empty (no existing row uses them)
- Changing the mod's passive name or description updates this row.

### Dropdowns (game-defined values)
- `exec_timing_type`, `efficacy_type`, `target_type` and `calc_option` are dropdowns that show the number plus its meaning (e.g. `78 – Guard`).
- The code → meaning lists are read directly from the `codes\*.txt` files, and I can also edit them inside the app as I discover new codes (edits are saved back to the same files).
- Dropdowns should be searchable (type "guard" to jump to 78).
- The starting lists come from the `codes` folder (see **Code Reference** below).

### Efficacy details (V1)
- When I pick an `efficacy_type`, the form uses `efficacy type.txt` to:
  - **Relabel** `eff_value1`, `eff_value2`, `eff_value3` and `efficacy_values` to what they mean for that code (e.g. `90 – Critical Hit` → "Crit chance %", "% of DEF ignored"). Unused values are shown as "not used".
  - **Show the code's description and notes** in a details panel beside the form (e.g. Guard: "Leave all 3 eff values at 0, use probability for chance…").
  - Show the option lists inline where the file gives them (e.g. Type: 0 = AGL, 1 = TEQ…).
- The same details panel works for `exec_timing_type`, `target_type` and `calc_option` (name + notes for the selected code).

### Conditions builder (V1)
How conditions work (confirmed from existing data):
- Each condition is a row in `skill_causalities`: `causality_type` (from `causality conditions.txt`) + `cau_val1`, `cau_val2`, `cau_val3`.
- A passive row points to its conditions through `causality_conditions` JSON:
  - one condition: `{"source": "154976", "compiled": 154976}`
  - OR: `{"source": "1317|2035", "compiled": ["|", 1317, 2035]}`
  - AND: `{"source": "1595&141", "compiled": ["&", 1595, 141]}`
  - grouped: `{"source": "2129|(1742&1743)", "compiled": ["|", 2129, ["&", 1742, 1743]]}`
  - `source` is the readable expression; `compiled` is the same thing as a nested list (operator first).
- No condition = `NULL`.

What the app does:
- On a passive row, I add one or more conditions. For each: pick the **causality type** from a searchable dropdown (e.g. `1 – HP is above %`), and the value fields relabel themselves (e.g. "HP Percent") using the causality file.
- I combine conditions with **AND / OR**, with grouping in brackets.
- The app creates the `skill_causalities` rows and writes both `source` and `compiled` correctly, so I never hand-write the JSON.
- Causality IDs follow the same scheme as passives (confirmed by mod `154976`: causalities `154976`, `1154976` … `4154976`): `modID`, `1modID`, `2modID`, …
- The same condition can be reused on several rows of a mod (e.g. rows `40154976` and `41154976` both use `154976`), so the app lets me pick one of the mod's existing conditions instead of making a duplicate.
- Raw JSON stays editable for anything the builder can't express.

Reusing the game's built-in conditions:
- The game already has ~3,750 conditions of its own (see **Game Database** below), and I often reuse them instead of making new ones.
- The builder lets me **search and pick a built-in condition** from the game DB. Each is shown in plain words using the causality file, e.g. `2122 – Card is in slot position (slot 0)` or `2380 – Collects Orb type bitset 63, 3 orbs`.
- I can also just type a built-in ID; the app shows what it means, or warns if it doesn't exist anywhere.
- New conditions I create must **never use an ID that exists in the game DB**, so I can't accidentally change a built-in condition the whole game uses.

### Other linked fields
- `sub_target_type_set_id` and `passive_skill_effect_id` are **typed manually** in V1. Smarter pickers come in later versions.

### Fixed / default values
- `exec_game_type` is always `0`, so it's pre-filled.
- Passive form defaults (2.0.1): `exec_timing_type` **1**, `target_type` **1**, `calc_option` **2**. *Clear* and adding a row reset the form to these defaults.
- Changing `efficacy_type` resets the eff values to 0 and `efficacy_values` to `{}` (not when a row or template is loaded).
- `passive_skill_effect_id`: 0 / empty = none = **NULL** in the DB, never 0.
- **Super Attack effects (`specials`) and active skill effects (`active_skills`)** use the same defaults as passives (decided): `target_type` **1**, `calc_option` **2**, sub-target 0, values 0, `efficacy_values` `{}`; Clear / adding a row reset to them; changing the efficacy resets the values. (The transformation's 103 row is separate: target 1, calc 0.)
- `created_at` / `updated_at` don't matter to the game, but **every row the app writes gets the accurate current date and time**, so I can track mod history.
  - Format matches the real datetimes already in the DB: `YYYY-MM-DD HH:MM:SS` (e.g. `2026-11-30 17:09:00`).
  - `created_at` is set when a row is added; `updated_at` is set when it's added and again every time it's edited.
  - Applies to all three V1 tables.

### Layout
- **Form + table**: a form with labelled fields and dropdowns for the row being created, and a table underneath showing the mod's existing rows.

### V1 speed-up features
- **Saved templates**: save common setups (e.g. a Guard passive) and reuse them.
- **Edit and delete** existing rows in the app, not just add.
- **Search/filter** existing rows by name, ID or effect.

### Tech stack
- C# / .NET 10 + WPF (see `BuildPlan.md`). Source code lives in `dokkan_pulse\` in this folder.

## Database Findings (from `mine 2.sqlite`)

- The patches database is SQLite (`.sqlite`) and holds a copy of the game's table structure (~250 tables, most empty). `passive_skills` has 4,359 rows.
- Real column names in `passive_skills` (the app must use these exactly):
  `id, name, exec_timing_type, exec_game_type, efficacy_type, target_type, sub_target_type_set_id, passive_skill_effect_id, calc_option, turn, is_once, probability, causality_conditions, eff_value1, eff_value2, eff_value3, efficacy_values, created_at, updated_at`
  - Note: `sub_target_type_set_id` (not `sub_target_type`) and `causality_conditions` (plural).
- The ID scheme is confirmed by existing data: mod `137942` has rows `137942`, `1137942` … `17137942` (18 rows, prefix up to 17).
- Every row of a mod shares the same `name` (e.g. all 18 rows of 137942 are "Strongest in the Universe").
- `causality_conditions` is JSON in the form `{"source":"2122","compiled":2122}`. Conditions can be combined, e.g. `{"source":"2123|2124","compiled":["|",2123,2124]}`. The numbers are IDs in the `skill_causalities` table.
- `efficacy_values` is usually `{}`.
- `created_at` / `updated_at` hold a mix of plain numbers (2024, 2025, 2026, 2202…) and real datetimes, which confirms the game ignores them.
- Values currently in use:
  - `exec_timing_type`: 0, 1, 3, 4, 5, 6, 7, 9, 11, 12, 15
  - `efficacy_type`: 44 different values (1–131)
  - `target_type`: 0, 1, 2, 3, 4, 12, 13
  - `calc_option`: 0, 1, 2, 3 (4 rows have a blank value, which may be a data error)
- `passive_skill_set_relations` follows the rule above for mod 137942 (all 18 rows). About 1,200 older relation rows don't follow it; the app leaves those alone.
- `passive_skill_sets` has one row per mod with `id` = mod ID, plus `name` (the passive name) and `itemized_description` (the passive's in-game description text).
- Some recent mods use **7-digit** IDs, e.g. `7793057` ("Two Bodies Merging in One"), whose rows are `7793057`, `17793057` … `157793057`. Same scheme, one digit longer.
- 175 different causality IDs are referenced by passives, but only 30 exist in `skill_causalities` in this DB. The rest (e.g. `113`, `2122`, `2380`) are the game's own built-in conditions, which already exist in the game.
- Possible data problems spotted are listed under **To Do**.
- Related tables for later versions: `battle_params`, `sub_target_type_sets` / `sub_target_types`, `passive_skill_effects`.

## Game Database (`database_decrypted.db`)

- A decrypted copy of the game's own data: 233 tables, e.g. 28,229 `passive_skills` rows.
- The app opens it **read-only** as a reference, alongside my patches DB (which it writes to). I choose its location in settings, like the patches DB.
- V1 uses only its `skill_causalities` table: 3,749 built-in conditions, IDs `4`–`3938`.
  - 144 of the 175 condition IDs my passives use are built-in ones from here; 30 are my own (in `mine 2.sqlite`).
  - Built-in IDs are all under 4,000, and my mod-based IDs are 6+ digits, so new conditions made by the app won't clash.
- Later versions can use more of it (e.g. browsing official passives to copy from).

## Code Reference (`codes` folder)

Source files (tab-separated text) that seed the app's lookup file:

| File | Used for | Contents |
|---|---|---|
| `exec timing types.txt` | `exec_timing_type` dropdown | 13 codes (1, 3–7, 9, 11, 12, 14, 15, 17, 18) with name + notes |
| `efficacy type.txt` | `efficacy_type` dropdown | ~90 codes (1–131) with name, description, **what eff_value1/2/3 and efficacy_values mean for that code**, and notes |
| `target types.txt` | `target_type` dropdown | 10 codes (1–5, 12–16) with name + notes |
| `calc options.txt` | `calc_option` dropdown | 5 codes (0–4): add/subtract fixed, add/subtract %, equal |
| `causality conditions.txt` | `skill_causalities.causality_type` dropdown in the conditions builder | ~68 condition types (0–67, 9001) with what cau_val1/2/3 mean |
| `battle params.txt` | `battle_params` for efficacy 103 (Transformation) and 79 (Giant Form) (later versions) | what each param index means |

Notes:
- `target_type` **0** isn't in the file but is needed (efficacy 63 "Reduce Ki Cost" requires `target_type` = 0), so the dropdown includes `0 – None`.
- Some codes are marked unused/obsolete (e.g. exec timing 17 "Does not exist anymore", target 5 "Completely unused"). They stay in the list but are greyed out.

## To Do

Data problems found in `mine 2.sqlite` (to fix by hand or in a later version; V1 only touches new mods):
- [ ] Passive `193745`: broken JSON in `causality_conditions`: `{"source":"1193745",compiled:1193745}` (missing quotes around `compiled`).
- [ ] 8 passives have an empty string in `causality_conditions` instead of `NULL`: `6167793`, `7467793`, `8137934`, `9137934`, `9467793`, `22167793`, `26167793`, `27138648`.
- [ ] Passive `32167995`: `source` and `compiled` don't match: `{"source": "1679955", "compiled": 167995}`. `1679955` doesn't exist anywhere; `167995` does, so `source` is probably a typo.
- [ ] Condition `2547` in my DB **overwrites a built-in game condition**: the game's `2547` is "HP below 70%", mine is "HP below 100%". Patching it changes every official card that uses `2547`. No passive in my DB references it, so it may be safe to delete.
- [ ] 4 passives have a blank `calc_option` instead of a number.
- [ ] **4 relation rows in my DB overwrite official game relations**, which unlinks a passive from an official card when patched:
  - `420000`: mine → set `420000`; game → set `42`, passive `42`
  - `100120000`: mine → set `120000`; game → set `10012`
  - `100420000`: mine → set `420000`; game → set `10042`
  - `200120000`: mine → set `120000`; game → set `20012`
  - Cause: mods `120000` and `420000` use IDs the game already has. Those mods need new IDs.
- [ ] 35 `passive_skills` IDs in my DB also exist in the game (e.g. `4572`, `4600`, `1004572`, `3003525`), plus sets `3525`, `3526`, `4572`, `4600`. Check whether these are deliberate edits of official cards; if not, they overwrite official passives.
- [ ] `target types.txt` has no type 11, but efficacy 125 (HP Damage) and 126 (Reflect Damage) say to use target type 11 for enemies.
- [ ] Active skill 149966 (103) points to `battle_params` 149966, which is in neither DB. Most of my other transformations reuse official params (1637, 1780, 1661 …) whose returning card is an unrelated official card; fine while permanent, wrong if they ever get a turn limit.
- [ ] 73 `card_unique_info_id` values used by my cards exist in **neither** DB (e.g. `120000`, `137523`, `143972`, `424282`, `4141`). Those cards have no identity name; give them `card_unique_infos` rows (V3 does this for new mods/forms only).

## Open Questions
- (none right now)

---

# V2 – Playable Character

**Goal:** everything a modded character needs to be playable in-game, entered in the app, on top of the V1 passive work.

## V2 tables

Essential:
- `cards` – the card itself (stats, element, rarity, links, which passive / leader skill it uses …)
- `card_card_categories` – the card's categories
- `card_specials` – which Super Attacks the card has, and when they fire
- `special_sets` – a Super Attack (name, description, multiplier)
- `specials` – the effects of a Super Attack (ATK/DEF up, stun …)
- `leader_skill_sets` – the leader skill (name, description)
- `leader_skills` – the effects of the leader skill

Wanted in V2 (not essential):
- `active_skill_sets` – the active skill (name, descriptions, conditions, animation)
- `active_skills` – the effects of the active skill
- `card_active_skills` – which card has the active skill

(Note: the leader skill table is `leader_skill_sets`, plural.)

## What existing mods look like (from `mine 2.sqlite`)

Using mod `154976` (Goku Ultra Instinct) as the example:

- **Two cards per mod:** `1549760` and `1549761` – card ID = mod ID × 10, ending in **0** (base) and **1** (awakened). 205 mods follow this exactly; the game's own cards also end in 0 / 1.
  - Both cards point to `passive_skill_set_id = 154976` and `leader_skill_set_id = 154976`.
  - The two cards mostly share values; differences seen: `lv_max`, `grow_type`, `potential_board_id` (only on the 1 card), sometimes `skill_lv_max`.
- **Leader skill:** `leader_skill_sets` id = mod ID; `leader_skills` rows use the mod-ID prefix scheme (`154976`, `1154976`…), e.g. efficacy 104 with `efficacy_values` `[250, 220, 220]`.
- **Super Attacks:** `special_sets` use the prefix scheme (`154976` = 12-Ki SA, `1154976` = 18-Ki SA). `specials` (their effects) use the prefix scheme too, continuing across both sets (`154976` … `8154976`).
- **card_specials:** one row per card per SA, prefix scheme counted across both cards (`154976`, `1154976` = 12-Ki on card 0 / 1; `2154976`, `3154976` = 18-Ki on card 0 / 1). Fields: `style` (Normal / Hyper / Extra / Condition), `eball_num_start` (12, 18 …), `view_id` (the animation, different per card), `special_bonus_id1` 5 at lv 20.
- **Active skill:** `active_skill_sets` id = mod ID (conditions reuse the mod's `skill_causalities`, e.g. `154976`), `active_skills` id = mod ID, `card_active_skills` = `(mod ID, awakened card 1549761, mod ID)` – only the awakened card has it.
- **Categories:** two ID schemes are in use:
  - older mods: `card ID × 1000 + n` (e.g. `1379420001` …)
  - newer mods: the prefix scheme counted across both cards (`154976` … `35154976`)
  - `num` is the category's order (1, 2, 3 …).
  - Some category IDs are **not** official categories: `7777` (134 uses), `438520` (160), `7001`, `7000`, `1966`, `6000`, `555666`, `4444`, `8210`, `19722431`, and `69420` "My Personal Units" (the only row in my `card_categories`).
- 23 of my card IDs also exist as official game cards (deliberate edits, or clashes – same question as the passive IDs in the To Do list).

## Reference data available in the game DB (for pickers)

`characters` (1,242), `card_unique_infos` (1,069 – the card's name/identity), `link_skills` (133), `card_categories` (99), `ultimate_specials` (129), `special_views` (13,163 – SA animations), `special_bonuses` (19), `potential_boards` (45), `card_exps`, `optimal_awakening_growths`, `sub_target_type_sets`, `passive_skill_effects`.

These can become searchable pickers with names, instead of typing raw numbers.

## V2 Decisions

### Cards
- Creating a mod **always makes both cards**: `modID×10` (base, ends in 0) and `modID×10 + 1` (awakened, ends in 1). Shared fields are entered once; the few that differ are set per card.
- `passive_skill_set_id` and `leader_skill_set_id` = the mod ID on both cards.
- `optimal_awakening_grow_type` is always `NULL`.

### Starting point
When creating a mod, three ways to start:
1. **Copy an official card** from the game DB – stats, links, categories, visuals and SAs are copied into the mod's own IDs, then edited.
2. **Copy one of my mods** – same, from my patches DB.
3. **From scratch** – the app first asks **TUR or LR** and fills in the defaults below.

### Defaults from scratch (worked out from the game's own cards)

| Field | TUR (rarity 4) | LR (rarity 5) |
|---|---|---|
| `rarity` | 4 | 5 |
| `cost` | 58 | 77 |
| `lv_max` | 100 on the 0 card, 120 on the 1 card | 150 on both |
| `skill_lv_max` | 10 | 20 |
| `grow_type` | 40 on the 0 card, 41 on the 1 card | 50 on both |
| `price` | 29466 | 50176 |
| `exp_type` | 15 | 25 |
| `training_exp` | 6045 | 7980 |
| `eball_mod_min` / `eball_mod_num100` | 40 / 4 | 40 / 3 |
| `eball_mod_mid` / `eball_mod_mid_num` | 0 / 0 | 150 / 12 |
| `eball_mod_max` / `eball_mod_max_num` | 140 / 12 | 200 / 24 |

Same for both rarities: `max_level_reward_id` 1, `max_level_reward_type` "1", `collectable_type` 1, `selling_exchange_point` 15000, `special_motion` 1, `is_aura_front` 0, `is_selling_only` 0, `awakening_number` NULL, `optimal_awakening_grow_type` NULL.

Worked out from the element (official cards follow these almost without exception):
- `awakening_element_type` = **1** for Super (10–14), **2** for Extreme (20–24).
- `potential_board_id` = **20 + type** on the 1 card only (AGL 20, TEQ 21, INT 22, STR 23, PHY 24); `NULL` on the 0 card.

`open_at` (required datetime) = the time the mod is created, unless changed.

### Element list
| Code | Element | Code | Element |
|---|---|---|---|
| 10 | Super AGL | 20 | Extreme AGL |
| 11 | Super TEQ | 21 | Extreme TEQ |
| 12 | Super INT | 22 | Extreme INT |
| 13 | Super STR | 23 | Extreme STR |
| 14 | Super PHY | 24 | Extreme PHY |

### Effects (codes)
- **Super Attack effects (`specials`) and active skill effects (`active_skills`) use the same efficacy codes as passives**, so they reuse `efficacy type.txt` and its dropdown.
- **Leader skills:** no code list. The leader skill efficacy dropdown is built from the codes already used by leader skills in the game DB and my DB, each shown with an example from an official leader skill that uses it.

### Super Attacks
- By default a new mod gets **one 12-Ki Super Attack** on both cards (`style` Normal, `eball_num_start` 12, `special_bonus_id1` 5 at lv 20). More (18-Ki Hyper etc.) are added by hand.

### Categories
- New mods use the **prefix scheme** for `card_card_categories` IDs, counted across both cards (`modID`, `1modID`, `2modID` …), with `num` = the category's order (1, 2, 3 …).
- Only **official** categories (from the game DB's `card_categories`) are offered. The custom category IDs in my old mods (7777, 438520, 69420 …) are ignored.

### ID clashes
- The new-mod check now covers **every V2 table** in both databases: the two card IDs and every prefixed row in `card_card_categories`, `card_specials`, `special_sets`, `specials`, `leader_skill_sets`, `leader_skills`, `active_skill_sets`, `active_skills`, `card_active_skills`. A mod ID is refused if any of them would overwrite an existing row.

### Leader skills (decided)
- New leader skill rows are built with efficacy codes that **already exist** in leader skills (game DB + my DB), shown with an example from an official leader skill. Not by copying a whole leader skill (though copying an official card copies its leader skill too).

### Visuals and identity (decided)
- `character_id`, `card_unique_info_id`, link skills, categories, SA animations (`view_id`), `special_bonus_id`, `ultimate_special_id` and other game references are chosen with **searchable pickers from the game DB**, showing names, even when starting from scratch.
- `face_x` / `face_y`, `aura_*`, `bg_effect_id`, `special_motion` are copied from the starting card, or left at defaults from scratch, and can be edited as plain numbers.
- `resource_id`: in the game it points to **the card whose artwork is used** (e.g. card `1003911` shows `1001880`'s art); empty means the card's own ID is used. My mods leave it empty (`''`). The app leaves it **NULL** by default, with an optional field to borrow an official card's art.

### Super Attacks on both cards (decided)
- The 1 card automatically gets the **same SAs** as the 0 card: its own `card_specials` rows pointing to the **same** `special_set_id` (so the effects are shared, not duplicated).
- Only `view_id` differs per card: the 1 card defaults to the 0 card's `view_id` **+1** (195 of my SA pairs; 148 use the same view, 22 use +2), and can be changed.


# V3 – Active Skill Transformations

Goal: a mod can have **forms** it transforms into through its active skill (efficacy **103**), e.g.
149966 Gogeta → 449966 SSB Gogeta. Passive / standby / giant-form / exchange transformations are not in V3.

## How the game does it (from `database_decrypted.db`, 144 official active transformations)

- **One `active_skills` row** in the transforming card's active skill set: `efficacy_type` 103,
  `eff_val1` = transformed card ID (the awakened `…1` card), `eff_val2` = turn requirement (1 in 100 rows,
  0 in 44), `eff_val3` = `battle_params.param_no`. Always target 1, calc 0, sub-target 0, `efficacy_values` `{}`.
  The set can also hold other effects (Ki, heal, ATK …) next to the 103 row.
- **`battle_params`**: 9 rows per transformation (`param_no` + `idx` 0–8, `value`), see `codes\battle params.txt`:

| idx | Meaning | Official use |
|---|---|---|
| 0 | Maximum turns (0 = permanent) | mostly 0 |
| 1 / 2 | Begin / end movie (`effect_packs.id`) | mostly 0 |
| 3 / 4 / 5 | Ends if HP above / HP below / probability | mostly 0 |
| 6 | Returning card ID | the transforming card (138 of 144) |
| 7 | Label type (`transformation_type_names.battle_param_value`: 1 Transformation, 2 Special Fusion, 3 Fusion, … 34) | 1 most |
| 8 | Begin BGM ID | mostly 0 |

- The transformed form is a **full second character**: its own two cards, passive set, categories, SAs,
  and optionally its own active skill. `transformation_descriptions` exists but is **not used** (decided).

## What my mods look like (from `mine 2.sqlite`, ~55 active transformations)

- Form card IDs start with **4** instead of 1: mod 149966 (cards 1499660/1) → form mod **449966** (cards
  4499660/1) with its own passive set 449966, SA, categories and own active skill 449966; its
  `leader_skill_set_id` stays the base mod's (149966).
- Later forms go up by 10,000 (464933 → 474933 → 484933).
- Most reuse an official `param_no` (1637, 1780, 1661 …) — fine while permanent, but their returning card
  (idx 6) is some unrelated official card. Some use `param_no` = mod ID, with `battle_params.id` in the
  mod prefix scheme (184629 → ids 1846290 … 1846298). Mod 149966 points to `param_no` 149966, which exists
  in **neither** DB (added to To Do).

## V3 Decisions

### Forms inside the mod (decided)
- The mod editor gets a **form switcher**: *Base*, *Form 1*, *Form 2* … Each form has its own **Card,
  Categories, Passive, Super Attacks, Active Skill** tabs, working exactly like the base's. **Leader
  Skill** is shared: forms' cards use the base mod's `leader_skill_set_id`.
- A form is stored in the app's mod entry (mods.json) as a list of forms, each with its own form mod ID.
- A form can itself transform into a later form (chains), through its own active skill.
- **Delete mod** also deletes all its forms. Deleting one form asks first and also removes the
  transformation rows that point to it.

### Form IDs (decided)
- **Form card IDs must start with 4.** The form gets its own 6-digit form mod ID; all its rows (cards,
  passives, SAs, categories, active skill …) use the normal mod-ID scheme with that ID.
- Suggested: form 1 = the mod ID with its first digit changed to **4** (149966 → 449966, 126782 →
  426782); each later form +10,000 (449966 → 459966). If the base mod already starts with 4, form 1 is
  +10,000. Always editable, must start with 4, checked free in **both** DBs like a new mod ID.

### Creating a form (decided)
- **+ Add form** asks for the form ID (see above) and how to start, like New mod:
  1. **From the transforming form** (default) – copies its two cards (rarity, element, character, stats,
     links) with the new IDs; empty passive set and the default 12-Ki SA.
  2. **Copy an official card** / **Copy one of my mods / cards** – everything that character uses (cards,
     categories, passive, SAs, active skill) is copied into the form's own IDs, exactly like New mod's copy.
  3. **From scratch** – TUR / LR defaults, as New mod.
- Whatever the start: `passive_skill_set_id` = form mod ID, `leader_skill_set_id` = **base** mod ID.
  Everything is then editable on the form's tabs.

### Copying a character that has transformations (decided)
- When New mod (or Add form) copies a card whose active skill transforms (103), the app **asks each time**:
  copy only this card, or also its forms. With forms: each form becomes a form of the new mod (IDs suggested
  as above, all checked), and every transformation is re-pointed to the new forms with its own battle
  params; the official / source rows are never changed.

### Card identity (`card_unique_infos`) (decided – applies to new mods and forms)
- Every new mod and every form gets **its own real identity row**: `card_unique_infos.id` = the mod / form
  ID, and both of its cards use `card_unique_info_id` = that ID. (My older forms already point to
  their own ID, e.g. 449966, but most never had the row – see To Do.)
- `card_unique_infos` has `id`, `name`, `kana`, `created_at`, `updated_at`.
  - **Copying a card**: duplicate the source card's identity (name + kana) into the new row.
  - **From scratch / From the transforming form**: name typed on the Card tab (default: the card name;
    from the transforming form, a copy of its identity), kana copied when there is one, else NULL.
- Its `card_unique_info_set_relations` (the sets the identity belongs to) are copied too, with prefix IDs
  (`modID`, `1modID` …).
- The identity name is editable on the Card tab; deleting the mod / form deletes its identity row and
  relations. The ID check covers `card_unique_infos` and `card_unique_info_set_relations` in both DBs.

### The transformation (on the transforming form's Active Skill tab)
- A **Transformation** section: *Transforms into* (picker of this mod's forms), turn requirement
  (default **1**), and the battle params below. Saved as the 103 row in that form's active skill set
  (made if missing), next to any other active effects.
- **Own `battle_params` rows, always** (decided): `param_no` = the transforming form's mod ID,
  `battle_params.id` in the prefix scheme (idx 0 → mod ID, idx n → n‖mod ID). Fields with defaults:
  maximum turns **0** (permanent), begin/end movie **0**, end-if-HP-above / below / probability **0**,
  returning card = the transforming form's awakened card (filled automatically), label type **1**
  (picker over `transformation_type_names`), begin BGM **0**.
- `card_active_skills` stays on the awakened card only (as V2). The form's own active skill (if any) goes
  on the form's awakened card.

### Shared conditions (decided, 3.0.2)
- The base and all forms of a mod can use each other's **own conditions**: the builder's *This mod's* tab lists
  them all, grouped by owner. Using another owner's condition only references its ID; it stays owned by that
  owner (its ID scheme). Cleanup counts uses across the whole mod (every table, every owner), so a condition
  still used anywhere is never deleted; Delete form keeps such a condition and says who uses it. Copying with
  forms re-points a reference to another copied character's condition to that character's copy.

### Not in V3
- Passive transformations (103 in `passive_skills`), standby / finish skills, giant form (79),
  reversible exchange (131), Dokkan awakening routes, `transformation_descriptions`.
- Editing pre-app mods' forms.

## Side quest – passive text formatting (3.0.1)

The passive's in-game description (`passive_skill_sets.itemized_description`) uses the game's text
markup. Two tools help write it, in the full-screen editor (⤢) for that field and next to the field on the
mod's header. Only the passive description has them for now; the other long texts can get them later
(the ⤢ button's `Formatting` setting).

- **★ Line** (Ctrl+Shift+8): wraps the line the cursor is on in `*` (`ATK +50%` → `*ATK +50%*`); if
  the line already starts and ends with `*`, removes them. An empty line is left alone; the cursor stays on
  the line.
- **Auto format** (Ctrl+Shift+F), over the whole text, in this order: `!1` → `{passiveImg:once}`; the
  whole word `perm` (not inside `permanent` or a `{passiveImg:…}` tag) → `{passiveImg:forever}`; after
  every `%` not already followed by it, `{passiveImg:up_g}`. Case-sensitive; running it twice changes
  nothing the second time. A toast says what changed ("2 once, 1 forever, 5 up_g") or "Nothing to format".
- Nothing else in the text changes (line breaks, spaces). Ctrl+Z undoes a step; nothing is saved until the
  usual Save. The logic is `PassiveTextFormat` in Core.

## Side quest – category list in the condition builder (3.0.2)

Conditions about a **category** pick it from a list instead of looking up its ID.

- `CausalityValueKinds` in Core says which value of which causality type is a category: **34** → `cau_val2`
  (`cau_val3` = amount), **45** → `cau_val2`, **67** → `cau_val2` only when `cau_val1` = 0 (1 = name set,
  2 = element bitset). One row per value, so more types / kinds (element bitset, card_unique_info_set) can be
  added later.
- Categories come from the game DB's `card_categories` (99). A number that isn't official can still be typed and
  is shown as "not an official category" (my custom ones such as 7777, 69420 included).
- Builder, New tab: a category value becomes a searchable category picker with the name under it; for 67 it
  switches with `cau_val1`. **Categories…** opens the list of all categories (ID, name; searchable, sortable),
  non-modal: Use / double-click fills the focused category field, Copy ID copies it. The details panel explains
  the field ("Category ID – the category the cards must have") and shows the chosen category.
- Conditions are described with the name everywhere (builder lists / Preview, Built-in and This mod's tabs,
  details panel, the tables' condition tooltips), e.g. `1206 – 1+ "Fusion" (1) category allies in the deck`.
  The Built-in search matches category names.
- The Codes screen has a read-only **Categories** view of the same list.
