"""Exit subprocesses between completed file replacements, then reload in fresh processes.

This tests process loss only. It does not simulate torn writes, lost directory
metadata, storage failure, a physical power cut or a physical dispenser.
"""

import json
from pathlib import Path
import subprocess
import sys
import tempfile


# Cut -> journal stage and externally committed operations before recovery.
CUTS = {
    "Before": (None, 0),
    "Ready": ("Ready", 0),
    "Armed": ("Armed", 0),
    "Applied": ("Armed", 1),
    "Done": ("Done", 1),
}


def read(path):
    return json.loads(path.read_text(encoding="utf-8")) if path.exists() else None


def inspect(folder, mode, stage, writes):
    entry = read(folder / "journal.json")
    receipt = read(folder / "device.json")
    if stage is None:
        expected = None
    else:
        expected = {
            "Key": 42, "Input": {"Units": 3, "GuardClosed": True},
            "Before": {"Stock": 8}, "Next": {"Stock": 5}, "Effect": {"Units": 3},
            "Guarantee": "Keyed" if mode == "Keyed" else "None", "Stage": stage,
            "Current": {"Stock": 5 if stage == "Done" else 8},
        }
    device = {"Key": 42, "Effect": {"Units": 3}, "Writes": writes} if writes else None
    if (entry, receipt) != (expected, device):
        raise ValueError(f"Expected {expected}, {device}, got {entry}, {receipt}")


def check(dll, mode, cut):
    with tempfile.TemporaryDirectory() as temp:
        folder = Path(temp)
        (folder / ".device-test").touch()
        cmd = ["dotnet", dll, "disk", mode]
        crash = subprocess.run([*cmd, cut], cwd=folder, capture_output=True, text=True, timeout=30)
        if crash.returncode != 73 or crash.stdout.strip():
            raise ValueError(f"{mode} {cut}: expected exit before return, got {crash}")
        stage, writes = CUTS[cut]
        inspect(folder, mode, stage, writes)

        # On an unprotected device the durable Armed checkpoint is ambiguous.
        review = mode == "Unprotected" and stage == "Armed"
        result = "Review" if review else "Done"
        for _ in range(2):  # Recovery, then replay after the result was already persisted.
            observed = subprocess.check_output([*cmd, "Resume"], cwd=folder, text=True, timeout=30)
            if observed.strip() != result:
                raise ValueError(f"{mode} {cut}: expected {result}, got {observed!r}")
            inspect(folder, mode, result, writes if review else 1)


if __name__ == "__main__":
    if len(sys.argv) != 2:
        raise SystemExit("usage: python3 -B disk_test.py /path/to/Supported.dll")
    dll = Path(sys.argv[1]).resolve(strict=True)
    for mode in ("Keyed", "Unprotected"):
        for cut in CUTS:
            check(dll, mode, cut)
    print("Device files verified across 10 process exits and 20 relaunches (8 done, 2 review).")
