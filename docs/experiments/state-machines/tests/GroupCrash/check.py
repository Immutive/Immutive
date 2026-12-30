"""Process-cut tests with expected snapshots independent of the batch runner."""
from pathlib import Path
import subprocess
import sys
from tempfile import TemporaryDirectory
import time


EMPTY = "0/10/- 0/20/-"
PENDING = "0/10/Uncertain 0/20/Uncertain"
MIXED = "1/8/- 0/20/Uncertain"
CONFIRMED = "1/8/- 1/17/-"
# Phase -> visible host state on reopening, external calls made before the cut.
CUTS = {
    "intent-head-changed": (EMPTY, ""),
    "intent-witness-changed": (EMPTY, ""),
    "batch-intent-ready": (EMPTY, ""),
    "batch-intent-committed": (PENDING, ""),
    "applied-L": (PENDING, "L"),
    "before-R": (PENDING, "L"),
    "applied-R": (PENDING, "LR"),
    "receipt-staged": (PENDING, "LR"),
    "final-head-changed": (PENDING, "LR"),
    "final-witness-changed": (PENDING, "LR"),
    "batch-final-ready": (PENDING, "LR"),
    "batch-final-committed": (CONFIRMED, "LR"),
    "mixed-committed": (MIXED, "LR"),
}


def run(folder, command, expected=""):
    got = subprocess.check_output(["dotnet", DLL, command], cwd=folder, text=True, timeout=30).strip()
    if got != expected:
        raise ValueError(f"{folder.name}/{command} expected {expected!r}, got {got!r}")


def device(folder, expected):
    for name in ("calls", "device"):
        record = folder / name
        actual = record.read_text() if record.exists() else ""
        if actual != expected:
            raise ValueError(f"{folder.name}/{name} expected {expected!r}, got {actual!r}")


def fresh(folder):
    folder.mkdir()
    (folder / "group-test").touch()
    run(folder, "create")
    return folder


def crash(folder, phase, snapshot, sent):
    with subprocess.Popen(["dotnet", DLL, phase], cwd=folder) as host:
        try:
            deadline = time.monotonic() + 30
            while not (folder / "paused").exists():
                if host.poll() is not None or time.monotonic() > deadline:
                    raise ValueError(f"Did not reach {phase}")
                time.sleep(0.01)
            if (folder / "returned").exists() or host.poll() is not None:
                raise ValueError(f"Host returned before {phase}")
        finally:
            host.kill()
            host.wait(timeout=10)

    # An interrupted intent never dispatched, so the original identifiers can be used.
    # A committed intent blocks both resources until each external outcome is established.
    device(folder, sent)
    effects = "LR" if snapshot == EMPTY else sent
    left = 8 if "L" in effects else 10
    right = 17 if "R" in effects else 20
    run(folder, "recover", f"{snapshot}\n1/{left}/- 1/{right}/-")
    device(folder, effects)
    final = f"2/{left - 1}/- 2/{right - 1}/-"
    run(folder, "next", final)
    run(folder, "history", final)
    device(folder, effects + "lr")


def snapshots(root):
    source = fresh(root / "clean")

    def pair():
        return (source / "group.db").read_bytes(), (source / "protected.db").read_bytes()

    def copy(name, data, witness):
        folder = root / name
        folder.mkdir()
        (folder / "group-test").touch()
        (folder / "group.db").write_bytes(data)
        (folder / "protected.db").write_bytes(witness)
        return folder

    initial = pair()
    run(source, "mixed", MIXED)
    mixed = pair()
    run(source, "review-R", "1/8/- 0/20/NeedsReview")
    review = pair()
    run(source, "independent", "2/7/- 0/20/NeedsReview")
    device(source, "LRl")
    latest = pair()
    for label, old, new in (("admission", initial, mixed), ("stale-R", mixed, review),
                            ("stale-L", review, latest),
                            ("witness", latest, mixed)):
        folder = copy(label, old[0], new[1])
        run(folder, "stale")
        device(folder, "")
        if (folder / "group.db").read_bytes() != old[0] or (folder / "protected.db").read_bytes() != new[1]:
            raise ValueError("Reopening a mismatched pair changed a file")
    # Restoring both earlier files hides a later completed request and an outstanding review.
    run(copy("both-old", *mixed), "inspect", MIXED)


if __name__ == "__main__":
    if len(sys.argv) != 2:
        raise ValueError("Usage: check.py <path-to-GroupCrash.dll>")
    DLL = Path(sys.argv[1]).resolve(strict=True)
    with TemporaryDirectory() as work:
        root = Path(work)
        for cut, (state, calls) in CUTS.items():
            crash(fresh(root / cut), cut, state, calls)
        snapshots(root)
    print(f"{len(CUTS)} batch process kills. Snapshots, review, shared request IDs and dispatch counts matched.")
    print("Independent progress checked. Four stale pairs rejected. Joint rollback hid later work.")
