"""Run the Release sample on a temporary loopback port for browser tests."""
from contextlib import contextmanager
import os
from pathlib import Path
import socket
import subprocess
import time


@contextmanager
def server(indexed, jobs_per_team=None, validation="Scan"):
    with socket.socket() as sock:
        sock.bind(("127.0.0.1", 0))
        address = sock.getsockname()
    url = f"http://127.0.0.1:{address[1]}/"
    command = ["dotnet", "bin/Release/net10.0/Planning.dll", "--urls", url,
               f"--RowIndex={str(indexed).lower()}", f"--Validation={validation}"]
    if jobs_per_team is not None:
        command.append(f"--JobsPerTeam={jobs_per_team}")
    sample = Path(__file__).resolve().parents[1] / "samples/Planning"
    with subprocess.Popen(command, cwd=sample, env={**os.environ, "Logging__LogLevel__Default": "Warning"}) as proc:
        try:
            for _ in range(100):
                if proc.poll() is not None:
                    raise RuntimeError(f"Planning exited with code {proc.returncode}")
                try:
                    with socket.create_connection(address, timeout=0.5):
                        break
                except OSError:
                    time.sleep(0.1)
            else:
                raise TimeoutError(f"Planning did not start at {url}")
            yield url
        finally:
            if proc.poll() is None:
                proc.terminate()
                try:
                    proc.wait(timeout=5)
                except subprocess.TimeoutExpired:
                    proc.kill()
