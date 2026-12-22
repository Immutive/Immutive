"""Compare two verified ValueCollections builds by digest. Compare only digests after the Windows checks."""
import argparse
from hashlib import sha256
import json
from pathlib import Path
import re
from struct import unpack_from
import subprocess
from xml.etree import ElementTree as ET
from zipfile import ZipFile
import zlib

PACKAGE = "Immutive.ValueCollections"
SPEC = PACKAGE + ".nuspec"
DLLS = [f"lib/{tfm}/{PACKAGE}.dll" for tfm in ("netstandard2.0", "net10.0")] + [
    f"analyzers/dotnet/cs/{PACKAGE}.Analyzers.dll"]
KEYS = {"package", "manifest", "manifestLf", *DLLS, *(name + ".pdb" for name in DLLS)}


def require(condition, message):
    if not condition:
        raise ValueError(message)


def digest(data):
    return sha256(data).hexdigest()


def pdb(data):
    """Hash input is the uncompressed portable PDB from IMAGE_DEBUG_TYPE_EMBEDDED_PORTABLE_PDB."""
    require(data[:2] == b"MZ", "Missing DOS header")
    pe, = unpack_from("<I", data, 60)
    require(data[pe:pe+4] == b"PE\x00\x00", "Missing PE signature")
    count, = unpack_from("<H", data, pe + 6)
    size, = unpack_from("<H", data, pe + 20)
    offset = pe + 24
    magic, = unpack_from("<H", data, offset)
    require(magic in (0x10b, 0x20b), "Unsupported PE kind")
    directory = offset + (96 if magic == 0x10b else 112) + 6 * 8
    require(directory + 8 <= offset + size, "No debug directory")
    address, length = unpack_from("<II", data, directory)
    require(length and length % 28 == 0, "Invalid debug size")
    offsets = []
    for index in range(count):
        va, raw_size, file_pos = unpack_from("<III", data, offset + size + index * 40 + 12)
        if 0 <= address - va <= raw_size - length:
            offsets.append(file_pos + address - va)
    require(len(offsets) == 1 and offsets[0] + length <= len(data), "Missing or ambiguous PE section")
    records = []
    for ptr in range(offsets[0], offsets[0] + length, 28):
        kind, nbytes, _, start = unpack_from("<IIII", data, ptr + 12)
        if kind == 17:
            require(8 < nbytes <= len(data) - start, "Invalid debug payload")
            records.append(data[start:start+nbytes])
    require(len(records) == 1 and records[0][:4] == b"MPDB", "Expected one embedded PDB")
    length, = unpack_from("<I", records[0], 4)
    require(0 < length <= 64 * 1024 * 1024, "Invalid PDB length")
    stream = zlib.decompressobj(-15)
    payload = stream.decompress(records[0][8:], length + 1)
    require(len(payload) == length and stream.eof and not stream.unused_data and
            payload.startswith(b"BSJB"), "Invalid portable PDB")
    return payload


def collect(feed, platform, commit):
    files = list(feed.glob("*.nupkg"))
    require(len(files) == 1 and not files[0].is_symlink(), "Expected one candidate")
    package = files[0]
    hashes = {"package": digest(package.read_bytes())}
    with ZipFile(package) as archive:
        names = archive.namelist()
        require(len(set(n.casefold() for n in names)) == len(names), "Duplicate candidate entry")
        require(set(n for n in names if n.lower().endswith(".dll")) == set(DLLS), "Unexpected DLLs")
        raw = archive.read(SPEC)
        meta = ET.fromstring(raw).find("{*}metadata")
        repo = meta.find("{*}repository")
        version = meta.findtext("{*}version")
        require(meta.findtext("{*}id") == PACKAGE and package.name == f"{PACKAGE}.{version}.nupkg"
                and repo.get("commit") == commit and repo.get("url") == "https://github.com/Immutive/Immutive",
                "Unexpected source or candidate identity")
        hashes["manifest"] = digest(raw)
        hashes["manifestLf"] = digest(raw.replace(b"\r\n", b"\n"))
        for name in DLLS:
            data = archive.read(name)
            hashes[name] = digest(data)
            hashes[name + ".pdb"] = digest(pdb(data))
    return dict(schema=1, package=PACKAGE, platform=platform, commit=commit, version=version, hashes=hashes)


def validate(row, platform):
    require(row["schema"] == 1 and row["package"] == PACKAGE and row["platform"] == platform,
            "Unexpected package or platform")
    require(re.fullmatch("[a-f0-9]{40}(?:[a-f0-9]{24})?", row["commit"]) and row["commit"].strip("0")
            and re.fullmatch(r"\d+\.\d+\.\d+(?:-[a-z0-9.-]+)?", row["version"]), "Invalid revision")
    require(set(row["hashes"]) == KEYS and all(re.fullmatch("[a-f0-9]{64}", value)
            for value in row["hashes"].values()), "Invalid digest set")


def verify_input(feed, commit, version):
    record = json.loads((feed / "vc-hashes-linux.json").read_bytes())
    validate(record, "linux")
    require(record["commit"] == commit and record["version"] == version, "Stale candidate")
    require(collect(feed, "linux", commit) == record, "Candidate differs from verified Linux input")
    return feed / f"{PACKAGE}.{version}.nupkg"


def compare(linux, windows):
    validate(linux, "linux")
    validate(windows, "windows")
    require((linux["version"], linux["commit"]) == (windows["version"], windows["commit"]),
            "Compare the same version and full source commit")
    equal = {key: linux["hashes"][key] == windows["hashes"][key] for key in sorted(KEYS)}
    return dict(commit=linux["commit"], version=linux["version"], equal=equal,
                different=[key for key, same in equal.items() if not same],
                identicalPackage=equal["package"], publication=False)


def save(path, data):
    path.write_text(json.dumps(data, indent=2) + "\n", encoding="utf-8")
    print(json.dumps(data))


def write(feed, path, platform, commit):
    data = collect(feed, platform, commit)
    validate(data, platform)
    save(path, data)


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    mode = parser.add_subparsers(dest="mode", required=True)
    capture = mode.add_parser("collect")
    capture.add_argument("feed", type=Path)
    capture.add_argument("out", type=Path)
    capture.add_argument("platform", choices=("linux", "windows"))
    diff = mode.add_parser("compare")
    for arg in ("linux", "windows", "out"):
        diff.add_argument(arg, type=Path)
    diff.add_argument("--require-identical", action="store_true")
    args = parser.parse_args()
    if args.mode == "collect":
        write(args.feed, args.out, args.platform, subprocess.check_output(["git", "rev-parse", "HEAD"], text=True).strip())
    else:
        result = compare(json.loads(args.linux.read_bytes()), json.loads(args.windows.read_bytes()))
        save(args.out, result)
        require(not args.require_identical or not result["different"], "Candidate changed between platforms")
