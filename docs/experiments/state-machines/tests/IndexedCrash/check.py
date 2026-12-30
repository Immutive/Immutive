"""Kill and reopen real processes. Mix only clean, closed SQLite snapshots."""
import os
from pathlib import Path
import sqlite3
import subprocess
import sys
from tempfile import TemporaryDirectory
import time


EMPTY = "0 8 - -"
PENDING = "0 8 A Uncertain"
REVIEW = "0 8 A NeedsReview"
DONE = "1 5 - -"
CUTS = {
    "before-intent": (EMPTY, ""),
    "intent-ready": (EMPTY, ""),
    "intent-committed": (PENDING, ""),
    "device-applied": (PENDING, "A"),
    "receipt-staged": (PENDING, "A"),
    "head-changed": (PENDING, "A"),
    "witness-changed": (PENDING, "A"),
    "final-ready": (PENDING, "A"),
    "final-committed": (DONE, "A"),
    "review-ready": (PENDING, "A"),
    "review-committed": (REVIEW, "A"),
}


def run(folder, command, expected=""):
    result = subprocess.check_output(["dotnet", DLL, command], cwd=folder, text=True, timeout=30).strip()
    if result != expected:
        raise ValueError(f"{folder.name}/{command} expected {expected!r}, got {result!r}")


def device(folder, expected):
    for name in ("device", "calls"):
        record = folder / name
        seen = record.read_text() if record.exists() else ""
        if seen != expected:
            raise ValueError(f"{folder.name}/{name} expected {expected!r}, got {seen!r}")


def fresh(folder):
    folder.mkdir()
    (folder / "crash-test").touch()
    run(folder, "create")
    return folder


def crash(folder, phase, state, effects):
    with subprocess.Popen(["dotnet", DLL, phase], cwd=folder) as host:
        try:
            deadline = time.monotonic() + 30
            while not (folder / "paused").exists():
                if host.poll() is not None or time.monotonic() > deadline:
                    raise ValueError(f"Did not reach {phase}")
                time.sleep(0.01)
            if phase == "device-applied":
                run(folder, "locked")
                subprocess.run(["dotnet", DLL, "locked"], cwd=folder, timeout=30, check=True,
                               env=dict(os.environ, DOTNET_SYSTEM_IO_DISABLEFILELOCKING="1"))
            if host.poll() is not None:
                raise ValueError(f"Host exited before kill at {phase}")
        finally:
            host.kill()
            host.wait(timeout=10)

    device(folder, effects)
    run(folder, "inspect", state)
    if state == EMPTY:
        run(folder, "admit", DONE)
        effects = "A"
    elif state in (PENDING, REVIEW):
        run(folder, "review", REVIEW)
        device(folder, effects)
        if not effects:  # A crashed before dispatch. The device blocks every future A.
            (folder / "fenced").touch()
        run(folder, "resolve", DONE if effects else "1 8 - -")
        (folder / "reviewed").touch()

    final = "2 2 - -" if effects else "2 5 - -"
    run(folder, "next", final)
    run(folder, "history", final)
    device(folder, effects + "B")


def snapshots(root):
    def pair(folder):
        return (folder / "data.db").read_bytes(), (folder / "witness.db").read_bytes()

    def copy(name, data, witness):
        folder = root / name
        folder.mkdir()
        (folder / "crash-test").touch()
        (folder / "data.db").write_bytes(data)
        (folder / "witness.db").write_bytes(witness)
        return folder

    source = fresh(root / "source")
    start = pair(source)
    run(source, "lost", PENDING)
    pending = pair(source)
    run(source, "review", REVIEW)
    review = pair(source)
    run(source, "resolve", DONE)
    confirmed = pair(source)
    run(source, "restore-value", "2 8 - -")
    (source / "reviewed").touch()
    run(source, "history", "2 8 - -")
    device(source, "AB")
    current = pair(source)

    # Protect ordinary SQL edits and check individual receipts only on demand.
    damaged = copy("damaged", *current)
    database = sqlite3.connect(damaged / "data.db")
    try:
        for sql in ("DELETE FROM receipts WHERE id='A'", "UPDATE receipts SET body=X'01' WHERE id='A'"):
            try:
                database.execute(sql)
            except sqlite3.IntegrityError:
                database.rollback()
            else:
                raise AssertionError("Unexpected receipt mutation")
        database.execute("DROP TRIGGER prevent_update")
        database.execute("UPDATE receipts SET body=X'01' WHERE id='A'")
        database.commit()
    finally:
        database.close()
    run(damaged, "broken-receipt")
    device(damaged, "")

    alias = root / "alias"
    alias.mkdir()
    (alias / "crash-test").touch()
    for name in ("data.db", "witness.db"):
        (alias / name).symlink_to((source / name).resolve())
    run(alias, "locked")

    other = pair(fresh(root / "unrelated"))
    fork = copy("fork", *start)
    run(fork, "fork", "0 8 X Uncertain")
    for name, old, new in (
        ("wrong-pair", other, start),
        ("missing-intent", start, pending),
        ("missing-review", pending, review),
        ("missing-confirmation", review, confirmed),
        ("missing-next", confirmed, current),
        ("same-value", start, current),
        ("stale-witness", current, confirmed),
        ("same-version-fork", pair(fork), pending),
    ):
        mixed = copy(name, old[0], new[1])
        before = pair(mixed)
        run(mixed, "stale")
        if pair(mixed) != before:
            raise ValueError(f"{name} changed a database during rejected open")
        device(mixed, "")

    # B happened, yet a matched old pair reports no B. Never authorize a send from this copy.
    run(copy("both-old", *confirmed), "rolled-back", DONE)


if __name__ == "__main__":
    if len(sys.argv) != 2:
        raise ValueError("Usage: check.py <path-to-IndexedCrash.dll>")
    DLL = Path(sys.argv[1]).resolve(strict=True)
    with TemporaryDirectory() as tmp:
        root = Path(tmp)
        for cut, (head, applied) in CUTS.items():
            crash(fresh(root / cut), cut, head, applied)
        snapshots(root)
    print(f"{len(CUTS)} forced kills. Receipt, current state, review and dispatch counts matched.")
    print("8 mismatched pairs rejected. Rolling back both files hid B, as expected.")
