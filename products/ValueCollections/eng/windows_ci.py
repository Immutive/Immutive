"""同一の Windows ジョブで、検証済みパッケージの独立した利用例を実行する。"""

from concurrent.futures import ThreadPoolExecutor
from pathlib import Path
import subprocess
import sys
import time

ROOT = Path(__file__).resolve().parents[1]


def run(name, *args):
    start = time.monotonic()
    print(f"+ {name}: python {' '.join(args)}", flush=True)
    result = subprocess.run([sys.executable, *args], cwd=ROOT)
    print(f"{name}: exit={result.returncode}, elapsed={time.monotonic() - start:.3f}s", flush=True)
    return result.returncode


def main():
    # 復元先・ビルド先は各コマンドの専用領域。失敗時も両方の終了を待ってから証拠を収集する。
    with ThreadPoolExecutor(max_workers=2) as workers:
        framework = workers.submit(run, "Framework", "eng/validate.py", "--legacy")
        aot = workers.submit(run, "trim/AOT", "eng/check_aot.py", "artifacts",
                             "--candidate-report", "artifacts/verification.json", "--rid", "win-x64")
        codes = framework.result(), aot.result()
    return int(any(codes))


if __name__ == "__main__":
    raise SystemExit(main())
