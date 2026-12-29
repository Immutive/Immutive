"""Recheck only the docs revision against the timed build's captured hashes."""
import argparse
from hashlib import sha256
from pathlib import Path
from tempfile import TemporaryDirectory

from builds import HERE, RSP, environment, prev


def main(candidate):
    docs = {
        "README.md": "62441cde6f87d540a9624ae44b3cbc0a42cd4ad394f8711b48214923ecf475c9",
        "README.ja.md": "093912d05f0d0365e18d4a41f0b693ef1e91506877557b77b0b8f5b1894908c8",
    }
    for name, digest in docs.items():
        data = (candidate / RSP.parent.parent / name).read_bytes()
        original = data.replace(b" &&\n", b"\n")
        prev.need(sha256(original).hexdigest() == digest and len(data) - len(original) == 6,
                  "Unaccounted changes to " + name)
        print(name, "source +6 B, original hash matches after removing the two command separators")
    with TemporaryDirectory(dir=HERE) as temp:
        _, package, _ = prev.package(candidate, Path(temp), "reviewed")
        recorded = (HERE / "builds.txt").read_text().splitlines()
        for name, data in sorted(package.items()):
            if name.endswith((".dll", ".cs.txt", ".rsp")):
                label = "response" if name.endswith(".rsp") else name
                [line] = [row for row in recorded if row.startswith(label + " ")]
                prev.need(sha256(data).hexdigest() == line.split()[-1], "Different " + name)
                print(name, "same SHA256 as timed candidate")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("candidate", type=Path)
    environment()
    main(parser.parse_args().candidate.resolve())
