"""Collect candidate-v1 package facts from the staged nupkg without executing its code."""
from pathlib import Path
import shutil
from tempfile import TemporaryDirectory
import xml.etree.ElementTree as ET
from zipfile import ZipFile

from eng import route

require = route.require
VERSION_FIELDS = {route.INV: "InvariantsVersion", route.STATE_MACHINES: "StateMachinesVersion"}


def contents(name, path):
    """Preserve the candidate-v1 order and its unique dependency pairs across target frameworks."""
    with ZipFile(path) as archive:
        spec = ET.fromstring(archive.read(name + ".nuspec"))
        metadata, = spec.findall("{*}metadata")
        licenses = metadata.findall("{*}license")
        require(len(licenses) == 1 and licenses[0].get("type") == "expression"
                and (licenses[0].text or "").strip(), f"Invalid inventory license for {name}")
        dlls = sorted(n for n in archive.namelist() if n.endswith(".dll"))
        for dll in dlls:
            with archive.open(dll) as stream:
                require(stream.read(2) == b"MZ", f"Invalid inventory DLL for {name}: {dll}")
        require(archive.testzip() is None, "Corrupted archive")
        deps = {(d.get("id"), d.get("version")) for d in metadata.findall(".//{*}dependency")}
        require(all(key and version for key, version in deps), f"Incomplete inventory dependency for {name}")
    return dict(bytes=path.stat().st_size, license=licenses[0].text, assets=dlls,
                dependencies=[list(pair) for pair in sorted(deps)])


def check(row, path):
    """Compare the claims to the same staged package used for the identity checks."""
    actual = contents(row["id"], path)
    for field, value in actual.items():
        require(type(row.get(field)) is type(value) and row[field] == value,
                f"Candidate inventory mismatch for {row['id']}: {field}")


def packed(products, feed, commit):
    """Re-use the product-specific tag, package and dependency checks on isolated subsets."""
    require(feed.is_dir() and not feed.is_symlink(), "Expected a local candidate directory")
    pending = {p.name for p in feed.iterdir()}
    rows = []
    for group, product in products.items():
        xml = ET.parse(route.ROOT / product["root"] / "Directory.Build.props")
        field = VERSION_FIELDS.get(group, "Version")
        version = xml.findtext("PropertyGroup/" + field)
        require(route.candidate_version(group, version), f"Invalid version for {group}")
        with TemporaryDirectory() as directory:
            target = Path(directory)
            files = {}
            for package in product["packages"]:
                path = feed / f"{package}.{version}.nupkg"
                require(path.is_file() and not path.is_symlink(), f"Missing {path.name}")
                pending.remove(path.name)
                files[package] = Path(shutil.copyfile(path, target / path.name))
            hashes = route.candidate(products, group, version, target, commit)["sha256"]
            for package, path in files.items():
                rows.append(dict(product=group, id=package, version=version, stage="candidate",
                                 commit=commit, sha256=hashes[path.name], **contents(package, path)))
    require(not pending, f"Unexpected feed entries {sorted(pending)}")
    return rows
