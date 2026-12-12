# Prompt for Claude Code

This file is rewritten for each new task. Do the **Current task** below, following the standing rules.

## Standing rules (every task)

- Read `Concept.md` and `BuildPlan.md` for the rules of the app; anything here that conflicts with them is a mistake, so ask.
- Tests and manual tries only ever use **copies** of `mine 2.sqlite` (e.g. `test\test.sqlite` with `--sandbox "test"`). Never open or change the real `mine 2.sqlite`. `database_decrypted.db` is read-only.
- **Tell me to close Dokkan Pulse before you build**, so the `.exe` isn't locked and the build actually updates it.
- All tests must pass before committing.
- Commit when the task is done, with a clear message, then **stop** and summarise what changed.

## Current task

**Side quest – passive text formatting (3.0.1).** Work on `main`.

The passive's **In-game description** (`passive_skill_sets.itemized_description`) uses the game's text
markup. Add two formatting tools for it.

### Where
- In the **full-screen editor** (⤢) when it's opened for the passive's In-game description: a small
  toolbar above the text with the two buttons below.
- Also next to the In-game description field on the Passive tab header (same two buttons, acting on that
  field), so I don't have to open the full-screen editor.
- Only for the passive description (not the SA / leader / active texts) for now; build it so it's easy to
  turn on for the others later.

### 1. ★ Line (wrap the current line in `*`)
- Adds `*` to the **start and end of the line the cursor is on** (the whole line, not a selection):
  `ATK +50%` → `*ATK +50%*`.
- If the line already starts **and** ends with `*`, the button removes them instead (toggle).
- An empty line is left alone. The cursor stays on the same line.
- Shortcut: **Ctrl+Shift+8**.

### 2. Auto format (whole text)
In this order, over the whole text:
1. Every `!1` → `{passiveImg:once}` (exact, case-sensitive).
2. Every `perm` → `{passiveImg:forever}` (exact, case-sensitive, **only as a whole word**: not inside
   other words like `permanent`, and not inside an existing `{passiveImg:…}` tag).
3. After **every** `%`, insert `{passiveImg:up_g}` — but **not** if it's already followed by
   `{passiveImg:up_g}`, so pressing Auto format twice doesn't double them.
- Nothing else changes: line breaks (`\r\n`), spaces and every other character stay exactly as they are.
- Shortcut: **Ctrl+Shift+F**. A short toast says what changed (e.g. "2 once, 1 forever, 5 up_g") or
  "Nothing to format".

### Both
- **Ctrl+Z** undoes a format step like any other edit.
- Nothing is saved to the DB until the usual Save (full-screen editor: OK puts the text back in the field,
  Cancel discards, as now).
- Put the text logic in Core (`PassiveTextFormat`: `ToggleStarLine(text, caretIndex)` returning the new
  text and caret, `AutoFormat(text)` returning the new text and the counts), so it's tested without the UI.

### Then
- Tests: star toggle on first / middle / last line, CRLF kept, empty line, caret position; Auto format:
  `!1`, `perm` as a word vs inside `permanent` / `{passiveImg:forever}`, `%` with and without an existing
  up_g, running it twice changes nothing the second time, a real description from `mine 2.sqlite` (copy)
  round-trips with only the expected changes.
- Add a short *Side quest – passive text formatting* section to `Concept.md` (what each button does) and
  update `HowToUse.md`.
- Version **3.0.1**, republish `release\DokkanPulse.exe`, commit on `main`, tag `v3.0.1`. Then stop.
