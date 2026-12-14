import sys
from pathlib import Path


def clean_patch(input_path: str, output_path: str | None = None) -> None:
    path = Path(input_path)
    if not path.exists():
        print(f"Error: file not found: {input_path}")
        sys.exit(1)

    lines = path.read_text(encoding="utf-8").splitlines()

    # Strip blank lines from top and bottom before checking markers
    while lines and not lines[0].strip():
        lines.pop(0)
    while lines and not lines[-1].strip():
        lines.pop()

    # Remove first line if it's BEGIN TRANSACTION
    if lines and lines[0].strip().upper() in ("BEGIN TRANSACTION;", "BEGIN;"):
        lines.pop(0)
    else:
        print(f"Warning: first line is not BEGIN TRANSACTION — skipping removal.\n  Got: {lines[0]!r}")

    # Remove last line if it's COMMIT
    if lines and lines[-1].strip().upper() in ("COMMIT;", "COMMIT"):
        lines.pop()
    else:
        print(f"Warning: last line is not COMMIT — skipping removal.\n  Got: {lines[-1]!r}")

    # Replace INSERT OR REPLACE INTO with INSERT INTO (case-insensitive)
    cleaned = []
    for line in lines:
        upper = line.upper()
        if "INSERT INTO" in upper:
            # Preserve original casing of the rest of the line
            idx = upper.index("INSERT INTO")
            line = line[:idx] + "INSERT OR REPLACE INTO" + line[idx + len("INSERT INTO"):]
        cleaned.append(line)

    out_path = Path(output_path) if output_path else path
    out_path.write_text("\n".join(cleaned) + "\n", encoding="utf-8")
    print(f"Done. Written to: {out_path}  ({len(cleaned)} lines)")


if __name__ == "__main__":
    if len(sys.argv) < 2:
        # Default to patch.sql in the same directory as this script
        input_file = str(Path(__file__).parent / "patch.sql")
        output_file = None
        print(f"No arguments given — using default: {input_file}")
    else:
        input_file = sys.argv[1]
        output_file = sys.argv[2] if len(sys.argv) > 2 else None
    clean_patch(input_file, output_file)
