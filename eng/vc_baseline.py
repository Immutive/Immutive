"""Recheck the fixed release bytes before staging any historical test input."""
import argparse
from hashlib import sha256
from pathlib import Path
import re
import subprocess
import sys
from xml.etree import ElementTree
from zipfile import ZipFile

if __package__:
    from . import cutover
else:
    import cutover

ROOT = Path(__file__).resolve().parents[1]
VC = ROOT / "products/ValueCollections"
SIGNED = "e878d69946e85ef14c7f801a535a6a218cca5474706a7ba8a70bdd0e2e1c7cfd"
require = cutover.check

# Reuse the product's manifest, gallery, signature-content and consumer contracts.
sys.path.insert(0, str(VC / "eng"))
try:
    from publish_nuget import read_stable
    import verify_public_nuget as nuget
finally:
    sys.path.pop(0)


def stage(version, directory):
    """Write only the three known inputs. Do not extract paths from the ZIP."""
    require(version in ("1.0.0", "1.0.2"), "Unknown baseline")
    tag = "v" + version
    commit = cutover.read("provenance.json")["imports"]["ValueCollections"]["tags"][tag]["target"]
    snapshot = cutover.assets()
    filename = f"Immutive.ValueCollections.{version}.nupkg"
    directory.mkdir()
    for name in ("SHA256SUMS", "release-manifest.json", filename):
        (directory / name).write_bytes(snapshot[f"ValueCollections/{tag}/{name}"])
    manifest, _ = read_stable(directory)
    require(manifest["tag"] == tag and manifest["commit"] == commit and manifest["tag_verified"] is True
            and manifest["prerelease"] is False, "Release identity changed")
    with ZipFile(directory / filename) as package:
        spec, = (n for n in package.namelist() if n.endswith(".nuspec"))
        meta = ElementTree.fromstring(package.read(spec)).find("{*}metadata")
        repository = meta.find("{*}repository")
        require(meta.findtext("{*}id") == manifest["package_id"] and meta.findtext("{*}version") == version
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
        public(folder, manifest)
