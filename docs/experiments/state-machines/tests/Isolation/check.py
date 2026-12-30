"""Exercise a process boundary and inspect both files with Python's SQLite implementation."""
import json
from pathlib import Path
import sqlite3
import subprocess
from tempfile import TemporaryDirectory
import time

DLL = Path("tests/Isolation/bin/Release/net10.0/Isolation.dll").resolve(strict=True)


def check(folder, blocked):
    (folder / "crash-test").touch()
    with subprocess.Popen(["dotnet", DLL, "--crash", str(blocked)], cwd=folder) as child:
        try:
            deadline = time.monotonic() + 20
            while not (folder / "received").exists():
                if child.poll() is not None or time.monotonic() > deadline:
                    raise RuntimeError(f"Failed to observe first result from {1-blocked}")
                time.sleep(.005)
            if child.poll() is not None:
                raise RuntimeError("Exited before forced kill")
        finally:
            child.kill()
            child.wait(timeout=10)

    for i in [0, 1]:
        db = sqlite3.connect(folder / f"{i}.db")
        try:
            data = json.loads(db.execute("SELECT body FROM live").fetchone()[0])
            receipts = db.execute("SELECT id FROM receipts").fetchall()
            expected = (0, 0, "A", []) if i == blocked else (1, 1, None, [("A",)])
            pending = data.get("Pending")
            observed = (data["Version"], data["State"], pending and pending["Key"]["RequestId"], receipts)
            if expected != observed:
                raise RuntimeError((blocked, i, expected, observed))
        finally:
            db.close()
    subprocess.run(["dotnet", DLL, "--recover", str(blocked)], cwd=folder, check=True, timeout=30)
    for i in [0, 1]:
        if (folder / f"effect-{i}").read_text() != "A":
            raise RuntimeError(f"Missing or repeated external effect {i}")


if __name__ == "__main__":
    for blocked in [0, 1]:
        with TemporaryDirectory() as scratch:
            check(Path(scratch), blocked)
    print("2 kills immediately after first result. Confirmed receipt, unresolved peer and physical counts matched.")
