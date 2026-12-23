"""Verify the immutable release archive without querying former repositories."""
from hashlib import sha256
import json
from pathlib import Path
from zipfile import ZipFile

if __package__:
    from . import provenance
else:
    import provenance

HERE = Path(__file__).resolve().parent
SOURCES = ("StructuralView", "ValueCollections")
check = provenance.check


def read(name):
    return json.loads((HERE / name).read_bytes(), object_pairs_hook=provenance.unique)


def assets(path=HERE.parent / "evidence/legacy-assets.zip"):
    frozen = read("cutover.json")["assets"]
    tags = read("provenance.json")["imports"]
    check(set(frozen) == set(SOURCES), "Missing historical product")
    for repo in frozen:
        check(set(frozen[repo]) == set(tags[repo]["tags"]), f"Missing historical tag for {repo}")
    expected = {f"{repo}/{tag}/{name}": digest for repo, versions in frozen.items()
                for tag, files in versions.items() for name, digest in files.items()}
    check(path.is_file() and not path.is_symlink(), "Missing release archive")
    with ZipFile(path) as archive:
        check(len(archive.namelist()) == len(expected) == 19 and set(archive.namelist()) == expected.keys(),
                "Unexpected release inventory")
        check(sum(row.file_size for row in archive.infolist()) <= 16 * 1024**2, "Oversized archive")
        result = {}
        for name, digest in expected.items():
            data = archive.read(name)
            check(sha256(data).hexdigest() == digest, f"Historical asset mismatch: {name}")
            result[name] = data
    return result


if __name__ == "__main__":
    print(f"Verified {len(assets())} archived assets")
