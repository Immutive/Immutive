"""Run the package consumer across abrupt process exits in isolated directories."""
import json
from pathlib import Path
import subprocess
import sys
from tempfile import TemporaryDirectory


def verify(folder, mode, stage, writes):
    local = json.loads((folder / "local.json").read_text(encoding="utf-8"))
    applied = json.loads((folder / "external.json").read_text(encoding="utf-8"))
    if (local["Stage"], local["RequestId"], local["Effect"], local["ReplaySafety"], applied) != (
            stage, "job-1", 3, mode, writes):
        raise ValueError(f"Unexpected durable records: {local}, writes={applied}")


def check(dll, mode):
    with TemporaryDirectory() as directory:
        folder = Path(directory)
        (folder / ".recovery-test").touch()
        crash = subprocess.run(["dotnet", dll, "cut", mode], cwd=folder, timeout=30)
        if crash.returncode != 73:
            raise ValueError(f"Did not exit after external success: {mode}, {crash.returncode}")
        verify(folder, mode, "Dispatching", 1)
        review = mode == "None"
        stage, stock = ("NeedsReview", 8) if review else ("Completed", 5)
        for sends in (0 if review else 1, 0):
            result = subprocess.check_output(["dotnet", dll, "restart", mode], cwd=folder,
                                             text=True, timeout=30).strip()
            if result != f"{stage} {stock} 0 {sends}":
                raise ValueError(f"Unexpected recovery: {mode}, {result!r}")
            verify(folder, mode, stage, 2 if mode == "Idempotent" else 1)


if __name__ == "__main__":
    if len(sys.argv) != 2:
        raise SystemExit("usage: python3 -B tests/Recovery/restart.py <path-to-Recovery.dll>")
    for policy in ("None", "Deduplicated", "Idempotent"):
        check(Path(sys.argv[1]).resolve(strict=True), policy)
    print("3 process exits after dispatch, 6 fresh launches, no repeated decisions.")
