"""Recheck the fixed release bytes before staging any historical test input."""
import argparse
from hashlib import sha256
import json
import os
from pathlib import Path
import re
import subprocess
import sys
from tempfile import TemporaryDirectory
from urllib.parse import quote
from xml.etree import ElementTree
from zipfile import ZipFile

if __package__:
    from . import provenance
else:
    import provenance

ROOT = Path(__file__).resolve().parents[1]
VC = ROOT / "products/ValueCollections"
SIGNED = "e878d69946e85ef14c7f801a535a6a218cca5474706a7ba8a70bdd0e2e1c7cfd"
require = provenance.check

# Reuse the product's manifest, gallery, signature-content and consumer contracts.
sys.path.insert(0, str(VC / "eng"))
try:
    from publish_nuget import read_stable
    import verify_public_nuget as nuget
finally:
    sys.path.pop(0)


def pins(tag):
    table = json.loads(provenance.read(ROOT / "eng/cutover.json"), object_pairs_hook=provenance.unique)
    return table["assets"]["ValueCollections"][tag]


def github(path, *, binary=False):
    args = ["gh", "api", "--method", "GET", "repos/Immutive/Immutive/" + path]
    if binary:
        args += ["-H", "Accept: application/octet-stream"]
    data = subprocess.check_output(args, timeout=90)
    return data if binary else json.loads(data, object_pairs_hook=provenance.unique)


def download(tag, original, names):
    migrated = "valuecollections/" + tag
    ref = github("git/ref/tags/" + migrated)
    require(ref["ref"] == "refs/tags/" + migrated, "Unexpected baseline tag")
    obj = ref["object"]
    if obj["type"] == "tag":
        require(re.fullmatch(r"[0-9a-f]{40}(?:[0-9a-f]{24})?", obj["sha"]), "Invalid tag object")
        note = github("git/tags/" + obj["sha"])
        require(note["tag"] == migrated, "Unexpected annotated tag")
        obj = note["object"]
    require(obj["type"] == "commit" and obj["sha"] == original["archive"], "Wrong baseline commit")

    release = github("releases/tags/" + quote(migrated, safe=""))
    require(release["tag_name"] == migrated and release["draft"] is False and release["prerelease"] is False
            and release["published_at"], "Expected a published stable baseline")
    expected = pins(tag)
    rows = release["assets"]
    require(len(rows) == len(names) and {a["name"] for a in rows} == names == set(expected)
            and len({a["id"] for a in rows}) == len(names), "Unexpected baseline assets")
    require(all(a["state"] == "uploaded" and type(a["id"]) is int and a["id"] > 0
                and type(a["size"]) is int and a["size"] > 0 for a in rows)
            and sum(a["size"] for a in rows) <= 16 * 1024**2, "Invalid baseline asset metadata")
    files = {}
    for row in rows:
        name = row["name"]
        data = github(f"releases/assets/{row['id']}", binary=True)
        require(len(data) == row["size"] and sha256(data).hexdigest() == expected[name]
                and row.get("digest") in (None, "sha256:" + expected[name]), f"Historical asset mismatch: {name}")
        files[name] = data
    return files


def stage(version, directory):
    """Validate every byte and the original manifest before exposing the baseline."""
    require(version in ("1.0.0", "1.0.2"), "Unknown baseline")
    if directory.exists() or directory.is_symlink():
        raise FileExistsError(directory)
    tag = "v" + version
    original = provenance.manifest()["imports"]["ValueCollections"]["tags"][tag]
    filename = f"Immutive.ValueCollections.{version}.nupkg"
    files = download(tag, original, {"SHA256SUMS", "release-manifest.json", filename})
    with TemporaryDirectory(dir=directory.parent) as temp:
        work = Path(temp) / "verified"
        work.mkdir()
        for name, data in files.items():
            (work / name).write_bytes(data)
        manifest = verify(work, filename, tag, original["target"])
        work.rename(directory)
    return manifest


def verify(directory, filename, tag, commit):
    manifest, _ = read_stable(directory)
    require(manifest["tag"] == tag and manifest["commit"] == commit and manifest["tag_verified"] is True
            and manifest["prerelease"] is False, "Release identity changed")
    with ZipFile(directory / filename) as package:
        spec, = (n for n in package.namelist() if n.endswith(".nuspec"))
        meta = ElementTree.fromstring(package.read(spec)).find("{*}metadata")
        repository = meta.find("{*}repository")
        require(meta.findtext("{*}id") == manifest["package_id"] and meta.findtext("{*}version") == manifest["version"]
                and repository.get("url") == "https://github.com/" + manifest["repository"]
                and repository.get("commit") == commit, "Historical package metadata changed")
    return manifest


def owner(html):
    # Unlisted versions need not appear in NuGet's search service. Fail closed if the gallery changes.
    lists = re.findall(r'<ul class="list-unstyled owner-list">(.*?)</ul>', html, re.S)
    require(len(lists) == 1, "Missing or ambiguous owner list")
    names = re.findall(r'<a class="username" href="/profiles/([^"/]+)"', lists[0])
    require(len(names) == lists[0].count("<li"), "Unexpected gallery owner entry")
    nuget.verify_owner({"owners": names})


def public(directory, manifest):
    """Check the exact unlisted version without depending on discovery in search."""
    package, version = manifest["package_id"], manifest["version"]
    owner(nuget.fetch(f"https://www.nuget.org/packages/{package}/{version}").decode())
    feed = directory.parent / "public-nuget" / manifest["package_file"]
    feed.parent.mkdir()
    data = nuget.fetch(f"https://api.nuget.org/v3-flatcontainer/{package.lower()}/{version}/{feed.name.lower()}")
    require(sha256(data).hexdigest() == SIGNED, "Unexpected signed NuGet.org package")
    feed.write_bytes(data)
    nuget.compare_packages(directory / feed.name, feed)
    subprocess.run(["dotnet", "nuget", "verify", str(feed), "--all"], check=True, cwd=VC)
    subprocess.run(["dotnet", "run", "--file", "eng/check_debug_symbols.cs", "--", str(feed), manifest["commit"]],
                   check=True, cwd=VC)
    nuget.check_consumer(version, nuget.INDEX, expected_package=feed)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("version", choices=["1.0.0", "1.0.2"])
    parser.add_argument("directory", type=Path)
    args = parser.parse_args()
    folder = args.directory.absolute()
    manifest = stage(args.version, folder)
    print("Verified", manifest["tag"], manifest["commit"], manifest["package_sha256"])
    if args.version == "1.0.2":
        # Do not pass GitHub credentials to the public-feed consumer or SDK.
        for key in ("GH_TOKEN", "GITHUB_TOKEN"):
            os.environ.pop(key, None)
        public(folder, manifest)
