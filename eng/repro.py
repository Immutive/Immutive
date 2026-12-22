"""Check independent local packs of the same HEAD, down to the archive members."""
from candidate import checkout, git, ROOT, PROJECT, run
from hashlib import sha256
import json
from pathlib import Path
import tempfile
from zipfile import ZipFile

def snapshot(path):
    with ZipFile(path) as archive:
        return {"package": sha256(path.read_bytes()).hexdigest(),
                "entries": {x.filename: [sha256(archive.read(x)).hexdigest(), x.date_time] for x in archive.infolist()}}


def main():
    with tempfile.TemporaryDirectory() as tmp:
        work = Path(tmp)
        builds = []
        for key in ("a", "longer-path-b"):
            root = checkout(work / key)
            run(root, "dotnet", "restore", "tests/Contracts")
            run(root, "dotnet", "build", "tests/Contracts", "--no-restore", "-c", "Release")
            feed = work / ("f-" + key)
            run(root, "dotnet", "pack", PROJECT, "-c", "Release", "--no-restore", "-o", str(feed))
            package, = feed.glob("*.nupkg")
            report = snapshot(package)
            print("ARCHIVE", json.dumps(report), flush=True)
            builds.append(report)
        a,b = builds
        for name, (digest,stamp) in a["entries"].items():
            new,other = b["entries"][name]
            print(name, "content equal", digest == new, "timestamp equal", stamp == other)
        if a["package"] != b["package"]:
            raise ValueError("Same product and commit produced different packages")
        print("PASS identical packages", git(ROOT,"rev-parse","HEAD"))


if __name__ == "__main__":
    main()
