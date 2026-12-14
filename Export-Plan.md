# Side quest – Export (DB Browser export + patch_cleaner in the app)

Replaces the manual steps 2–3 of *After the app*: DB Browser → *Export → Database to SQL file* (data only),
then `patch_cleaner.py`. The patcher stays manual.

## Decided
- **Scope**: the **whole patches DB**, every table's rows, exactly like the manual export today.
- **Format** = DB Browser's *data only* export, then cleaned by `patch_cleaner.py`:
  - only `INSERT` statements (no `CREATE TABLE`, no `BEGIN TRANSACTION;` / `COMMIT;`);
  - every `INSERT INTO` becomes `INSERT OR REPLACE INTO`;
  - no blank lines at the top / bottom; UTF-8 (no BOM); `\n` line endings; a final newline.
  - My DB Browser settings: **Export data only**, **Keep column names in INSERT INTO** ticked, **Multiple
    rows (VALUES) per INSERT statement** not ticked → one row per statement, with the column list, e.g.
    `INSERT INTO "cards" ("id","name",…) VALUES (1499660,'Gogeta',…);` (exact quoting from the reference).
  - Exact statement layout (quoting of table / column names, column list kept or not, one row per INSERT,
    table order, how text with line breaks / quotes / NULL / numbers / blobs is written) must match my
    DB Browser export **byte for byte** – checked against a reference file (see *Needed from me*).
  - Values written by their stored type (`typeof`), not the declared column type, as DB Browser does
    (e.g. `created_at` stored as the number 2024 stays `2024`, not `'2024'`).
- **Where**:
  - **Export** (one click): writes to the path saved in Settings (*Export file*); the first time, or if
    it's not set, it asks with a Save dialog and remembers the choice. Overwrites that file.
  - **Export as…**: Save dialog every time, starting in the last folder with the last name (default
    `patch.sql`). It does **not** change the one-click Export path (decided).
  - Both on the mods list toolbar (top right, next to Codes / Settings); Ctrl+E = Export.
- **Before**: if the open tab has unsaved changes, ask *Save / Don't save / Cancel* first.
- **After**: a summary – rows per table (only tables with rows), total rows, file size, the path, and
  **Open folder** / **Copy path**.
- **Safety**: the DB is only **read** (one read transaction, so the file is a consistent snapshot); no
  backup needed. Writing goes to a temp file first and replaces the target only when complete, so a
  failed export never leaves half a file. The game DB is never involved.

## What the reference export shows (`test\reference-export.sql`, 19,666 INSERTs, 40 tables)
- First line `BEGIN TRANSACTION;`, last `COMMIT;`, Windows line endings (CRLF), no BOM.
- One statement per row: `INSERT INTO "table" ("col1","col2",…) VALUES (…);` – table and column names in
  double quotes, the column list on every row.
- **Table order = `sqlite_master` order**, only tables with rows; **`sqlite_sequence` is left out** (41
  tables have rows, 40 exported).
- Values by stored type: integers / reals bare, text in single quotes with `'` doubled (`''`), NULL as
  `NULL`, empty text as `''`. No blobs in the DB.
- Line breaks inside text are written raw inside the quotes. The DB has both CRLF (173 passive
  descriptions) and lone LF (55); the export has them **all as CRLF**.
- After `patch_cleaner.py` (Python `splitlines()` + `"\n".join`): every line break – between statements
  **and inside text values** – becomes **LF**. So the final file has only `\n`, and descriptions reach the
  patcher with `\n` line breaks whichever way they're stored. The app must produce exactly that.
- Edge cases of the script to copy exactly (or decide): `splitlines()` also splits on `\x0b \x0c \x1c–\x1e
  \x85 \u2028 \u2029`; the INSERT INTO → INSERT OR REPLACE INTO change is per **line**, so a text value line
  containing the words "INSERT INTO" would be changed too (none in the reference).

## Build (for Claude Code)
- Core `SqlExporter`: `Export(patchDbPath, outputPath)` → counts per table. Reads tables in the order DB
  Browser uses, writes the cleaned format directly (no second pass), streaming (the DB has ~250 tables).
- Core `PatchCleaner`: the same rules as `patch_cleaner.py` (strip blank edges, drop BEGIN/COMMIT, INSERT
  INTO → INSERT OR REPLACE INTO), also usable on an existing `.sql` (tests: it must give the same output
  as the Python script for the same input).
- App: Export / Export as… buttons, Settings field *Export file*, unsaved-changes prompt, summary dialog.
- Tests: on a copy of `mine 2.sqlite`, the app's export equals `patch_cleaner.py(reference DB Browser
  export)` byte for byte; tricky values (quotes, line breaks, NULL, '' vs NULL, numbers stored as text,
  blobs, unicode/kana); temp-file safety; settings remembered.
- `HowToUse.md`: *After the app* becomes: Export in Dokkan Pulse → give the file to the patcher.
- Version **3.1.0**.

## Needed from me
1. ~~A **reference export**~~ – done (`test\reference-export.sql` + `.sqlite`, 14 Dec).
   Original request: a **reference export**: in DB Browser, open a copy of `mine 2.sqlite` (or the real one, read only),
   *File → Export → Database to SQL file*, with my usual settings (data only), and save it **uncleaned** as
   `Dokkan Pulse\test\reference-export.sql` – plus the `.sqlite` it came from, saved next to it as
   `test\reference-export.sqlite` (so the test compares like with like).
2. ~~Export settings~~ – done: data only, keep column names, one row per INSERT.

## Decided while building (3.1.0)
- **Line breaks inside text: one LF each.** DB Browser writes every `\n` as `\r\n`, so a stored CRLF comes out
  as `\r\r\n`, which `patch_cleaner.py` reads as **two** breaks (3,570 extra blank lines in the reference).
  Chosen: each break (CRLF, CR or LF) is a single `\n`. Otherwise the app's export equals the cleaned reference
  byte for byte (test: `Version310ExportTests`).
- `patch_cleaner.py` run on Windows writes CRLF line endings (`write_text` translates `\n`); the app writes LF as
  decided above. The test compares the script's output with CRLF → LF.
- Reals are written as SQLite's own text form (`2.05`, `100.0`), matching DB Browser.

## Open points
- (none)
