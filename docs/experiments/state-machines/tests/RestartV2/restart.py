"""Kill the host between writes, then reopen independent host and receiver records."""
import json
from pathlib import Path
import subprocess
import sys
from tempfile import TemporaryDirectory
import time


def inspect(folder, expected_log, expected_writes):
    log = folder / "host.jsonl"
    entries = [json.loads(line) for line in log.read_text().splitlines()] if log.exists() else []
    device = folder / "device.json"
    writes = json.loads(device.read_text()) if device.exists() else []
    events = [(e["Key"]["RequestId"], e["Status"]) for e in entries]
    applied = [(w["Key"]["ResourceId"], w["Key"]["RequestId"], w["Units"]) for w in writes]
    if events != expected_log or applied != [("device", k, 3) for k in expected_writes]:
        raise ValueError(f"Unexpected journal {events} or receiver {applied}")


def run(dll, cut, hours, stage, effect):
    intent = [("A", "Uncertain")]
    completed = intent + [("A", "Completed")]
    with TemporaryDirectory() as directory:
        folder = Path(directory)
        (folder / "test-owner").touch()
        with subprocess.Popen(["dotnet", dll, cut, "0"], cwd=folder) as host:
            try:
                deadline = time.monotonic() + 20
                while not (folder / "paused").exists():
                    if host.poll() is not None or time.monotonic() > deadline:
                        raise ValueError(f"Failed to reach {cut}")
                    time.sleep(0.01)
            finally:
                host.kill()
                host.wait(timeout=10)
        inspect(folder, [[], intent, completed][stage], effect)

        def restart(command, expected):
            result = subprocess.check_output(["dotnet", dll, command, str(hours)],
                                             cwd=folder, timeout=20, text=True).strip()
            if result != expected:
                raise ValueError(f"{cut}, {hours}h, {command} expected {expected}, got {result}")

        # Output is receipt status and stock, current version, stock, pending ID,
        # new decision count, and number of receiver calls in this process.
        if hours >= 24 and stage == 1:
            for command in ("recover", "review", "review"):
                restart(command, "NeedsReview 8 0 8 A 0 0")
                inspect(folder, intent + [("A", "NeedsReview")], effect)
        else:
            restart("recover", f"Completed 5 1 5 - {int(stage == 0)} {int(stage != 2)}")
            inspect(folder, completed, "A")
            for command, calls in (("history", 1), ("recover", 0)):
                restart(command, f"Completed 5 2 2 - {calls} {calls}")
                inspect(folder, completed + [("B", "Uncertain"), ("B", "Completed")], "AB")


if __name__ == "__main__":
    if len(sys.argv) != 2:
        raise SystemExit("usage: python3 -B tests/RestartV2/restart.py <path-to-RestartV2.dll>")
    dll = Path(sys.argv[1]).resolve(strict=True)
    for point, stage, effect in (("before-intent", 0, ""), ("after-intent", 1, ""),
                                 ("before-delivery", 1, ""), ("after-delivery", 1, "A"),
                                 ("before-confirmation", 1, "A"), ("after-confirmation", 2, "A")):
        run(dll, point, 23, stage, effect)
    for hour in (24, 48):
        run(dll, "after-intent", hour, 1, "")
        run(dll, "after-delivery", hour, 1, "A")
    print("10 forced kills, 30 fresh launches. History, admission, expiry and receiver writes matched.")
