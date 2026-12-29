"""Measure #372's fixed QQS caller in isolation. Print CSV to stdout.

Run python3 -B Baseline/compare.py /path/to/retry-guarantees from this spike.
Inputs are from 637c24323460b232d8c354e0f9148ba83f178df9db22fabc7fcb54c1a3ab530f.
The old model explores missing promises and split writes. Its state counts
and timings describe a different search problem.
"""
import hashlib
import os
from pathlib import Path
import subprocess
import sys
import tempfile


SOURCES = {
    "Derive.cs": "1216f619ae32206061a1c96b58a38c668be00286bb027bdced9199a31ad25bb1",
    "Protocol.cs": "ab835f1cd10a53f368ac4d6a3d39a0c87faeae840055e8b24aaace8b805b42af",
    "Cuts.cs": "61f38f547275c110344e33af7dafcc6bb7bf67f6340e951fc81ccd4b3cde6ac0",
    "Cases.cs": "df04ddef99329b4ed77e85dda43e37f18a2cc223b5ccd997e2eb4be684bdf675",
    "Business/Goals.cs": "b6692c3b996b4840d816a62b4e1a88efdfef84ec25622aa104e194a913addeef",
    "NuGet.Config": "93ccc65d964a29195559068cca34e3060164342c1c287418b3faa99370617650",
    "Retry.csproj": "4ff593a46b3c672141b846313296b2b1cb49a0a4fc5bdeb9ea076a55269f2cb9",
}


def compare(source):
    with tempfile.TemporaryDirectory() as directory:
        output = Path(directory)
        for name, digest in SOURCES.items():
            data = (source / name).read_bytes().replace(b"\r\n", b"\n")
            if hashlib.sha256(data).hexdigest() != digest:
                raise SystemExit(f"Expected #372 at 637c243, differing file {name}")
            (output / name).parent.mkdir(exist_ok=True)
            (output / name).write_bytes(data)
        (output / "Program.cs").write_bytes(Path(__file__).with_name("Measure.cs.txt").read_bytes())
        env = dict(os.environ, DOTNET_TieredCompilation="0", DOTNET_NOLOGO="1")
        subprocess.run(["dotnet", "build", "Retry.csproj", "-c", "Release"], cwd=directory,
                       env=env, check=True, stdout=sys.stderr)
        result = subprocess.check_output(["dotnet", "bin/Release/net10.0/Retry.dll"],
                                         cwd=directory, env=env, text=True)
        print(result, end="")


if __name__ == "__main__":
    if len(sys.argv) != 2:
        raise SystemExit(__doc__)
    compare(Path(sys.argv[1]))
