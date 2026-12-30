"""Reconstruct an initial or repaired #501 submission from the pinned Umbraco tree."""
import argparse
import csv
import hashlib
import json
from pathlib import Path
import subprocess

HERE = Path(__file__).resolve().parent


def reconstruct(recipe, originals):
    sources = [originals[p].splitlines() for p in recipe["sources"]]

    def fragment(part):
        if isinstance(part, str):
            return part.encode()
        index, number, *columns = part
        line = sources[index][number - 1]
        return line[slice(*columns)] if columns else line

    result = {}
    added = removed = 0
    for path, data in recipe["files"].items():
        lines = originals.get(path, b"").splitlines(keepends=True)
        for offset, count, *insert in reversed(data["edits"]):
            lines[offset:offset + count] = [
                (line.encode() if isinstance(line, str) else b"".join(map(fragment, line))) + b"\n"
                for line in insert
            ]
            added += len(insert)
            removed += count
        result[path] = b"".join(lines)
        if hashlib.sha256(result[path]).hexdigest() != data["sha256"]:
            raise ValueError(f"Result differs from submission: {path}")
    return result, added, removed


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("repo", type=Path)
    parser.add_argument("pr", choices=["23127", "23834", "23967", "24441"])
    parser.add_argument("arm", choices=["A", "B", "A2"], help="A2 is the repair for 23967")
    parser.add_argument("--apply", action="store_true", help="write files in a disposable checkout")
    args = parser.parse_args()
    if args.arm == "A2" and args.pr != "23967":
        parser.error("A2 is available only for 23967")
    root = args.repo.resolve()

    def git(*command):
        return subprocess.check_output(["git", "-C", root, *command])

    with (HERE.parent / "pins.csv").open(encoding="utf-8") as pins:
        tree = next(r["parent_tree"] for r in csv.DictReader(pins) if r["pr"] == args.pr)
    recipe = json.loads((HERE / f"{args.pr}-{args.arm}.json").read_bytes())
    originals = {path: git("show", f"{tree}:{path}") for path in recipe["sources"]}
    result, added, removed = reconstruct(recipe, originals)
    if args.apply:
        if Path(git("rev-parse", "--show-toplevel").decode().strip()).resolve() != root:
            parser.error("Specify the root of a disposable checkout")
        if git("rev-parse", "HEAD^{tree}").decode().strip() != tree:
            parser.error("Wrong HEAD tree")
        for path in result:
            target = root / path
            if target.resolve() != target or not target.parent.is_dir():
                parser.error(f"Unexpected path: {path}")
            if path in originals:
                if target.read_bytes() != originals[path]:
                    parser.error(f"Modified file: {path}")
            elif target.exists():
                parser.error(f"File already exists: {path}")
        for path, content in result.items():
            (root / path).write_bytes(content)
    print(args.pr, args.arm, len(result), f"+{added}", f"-{removed}", "applied" if args.apply else "verified")


if __name__ == "__main__":
    main()
