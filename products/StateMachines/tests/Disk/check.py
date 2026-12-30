"""Kill a real host and reopen the packaged journal with a separate simulated device."""
import os
from pathlib import Path
import subprocess
import sys
from tempfile import TemporaryDirectory
import time


def run(dll, after):
    with TemporaryDirectory() as work:
        folder = Path(work)
        (folder / "disk-test").touch()
        path = folder / "host.log"
        cut = "after" if after else "before"

        def check(command, expected="", unchanged=False, env=None):
            before = path.read_bytes() if unchanged else None
            result = subprocess.check_output(["dotnet", dll, command], cwd=folder,
                                             env=env, text=True, timeout=30).strip()
            if result != expected:
                raise ValueError(f"{cut} {command} expected {expected!r}, got {result!r}")
            if unchanged and path.read_bytes() != before:
                raise ValueError(f"{cut} {command} unexpectedly modified the journal")

        def device(calls, effects):
            for name, expected in (("calls", calls), ("effects", effects)):
                record = folder / name
                actual = record.read_text() if record.exists() else ""
                if actual != expected:
                    raise ValueError(f"{cut}: {name} expected {expected!r}, got {actual!r}")

        # On Linux the process owning the file and its competitor can independently
        # disable FileShare locks. Neither configuration may allow a second writer.
        explicit_only = dict(os.environ, DOTNET_SYSTEM_IO_DISABLEFILELOCKING="1") if sys.platform == "linux" else None
        with subprocess.Popen(["dotnet", dll, cut], cwd=folder, env=explicit_only if after else None) as host:
            try:
                deadline = time.monotonic() + 30
                while not (folder / "paused").exists():
                    if host.poll() is not None or time.monotonic() > deadline:
                        raise ValueError(f"Did not reach {cut} dispatch")
                    time.sleep(0.01)
                check("locked")
                if explicit_only:
                    check("locked", env=explicit_only)
                if host.poll() is not None:
                    raise ValueError("First owner exited before forced kill")
            finally:
                host.kill()
                host.wait(timeout=10)

        applied = "A" if after else ""
        device("A", applied)
        # The same competitor must be able to reopen once the old owner dies.
        check("review", "NeedsReview 8 0 8 A", env=explicit_only)
        check("review", "NeedsReview 8 0 8 A", unchanged=True)
        device("A", applied)

        # In this single-threaded simulation the old caller is dead and the
        # receiver can irrevocably refuse A before attesting non-application.
        if not after:
            (folder / "blocked-A").touch()
        status, stock = ("Completed", 5) if after else ("NotApplied", 8)
        check("resolve", f"{status} {stock} 1 {stock} -")
        device("A", applied)
        # Retain a complete old prefix separately. Even a valid checksum on every
        # frame cannot establish freshness after B. Never use this copy to send.
        stale = folder / "stale.log"
        stale.write_bytes(path.read_bytes())
        check("next", f"Completed {stock-3} 2 {stock-3} -")
        device("AB", applied + "B")
        check("history", f"{status} {stock} 2 {stock-3} -", unchanged=True)
        device("AB" if after else "ABA", applied + "B")
        if not path.read_bytes().startswith(stale.read_bytes()) or path.stat().st_size <= stale.stat().st_size:
            raise ValueError("Expected a strict historical prefix")
        check("identity", unchanged=True)
        if (folder / "absent.log").exists():
            raise ValueError("OpenFile created a missing journal")

        # Do not claim to detect truncation at a valid record boundary.
        original = path.read_bytes()
        damaged = folder / "damaged.log"
        for kind, data in (("partial frame", original[:-1]),
                           ("corrupt frame", original[:-1] + bytes([original[-1] ^ 1])),
                           ("short header", original[:1])):
            damaged.write_bytes(data)
            check("damaged", unchanged=True)
            if damaged.read_bytes() != data:
                raise ValueError(f"{kind} was silently rewritten")


if __name__ == "__main__":
    if len(sys.argv) != 2:
        raise SystemExit("usage: python3 -B tests/Disk/check.py <path-to-Disk.dll>")
    for after in (False, True):
        run(Path(sys.argv[1]).resolve(strict=True), after)
    print("Two forced kills. Exclusive ownership, review, fencing, history and damaged logs checked. Complete old prefix accepted as expected.")
