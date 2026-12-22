"""Exercise a minimum and a newer Invariants package with the same StructuralView binaries."""
import argparse
from hashlib import sha256
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
from tempfile import TemporaryDirectory
from xml.etree import ElementTree as ET
from zipfile import ZipFile

import candidate
from package_set import EDITING, INVARIANTS, NAME, VALIDATION, check_member, verify_hashes
from verify_matrix import TARGETS, launch

ROOT = Path(__file__).resolve().parents[1]
APP = "InvariantsEditingContracts"
DLL = INVARIANTS + ".dll"


def digest(path):
    return sha256(path.read_bytes()).hexdigest()


def check_upgrade(path, expected, minimum, commit=None):
    if digest(path) != expected:
        raise ValueError("Invariants upgrade SHA-256 mismatch")
    with ZipFile(path) as archive:
        metadata = ET.fromstring(archive.read(INVARIANTS + ".nuspec"))
        version = metadata.findtext(".//{*}version", "")
        if not re.fullmatch(r"[1-9][0-9]*(?:\.(?:0|[1-9][0-9]*)){2}", version):
            raise ValueError("Expected a stable v1+ Invariants version")
        major, *rest = map(int, version.split("."))
        base, *floor = map(int, minimum.split("."))
        if major != base or rest <= floor or path.name != f"{INVARIANTS}.{version}.nupkg":
            raise ValueError("Expected a newer Invariants package in the same major")
        source = metadata.find(".//{*}repository")
        recorded = source.get("commit", "") if source is not None else ""
        if not re.fullmatch(r"[0-9a-f]{40}(?:[0-9a-f]{24})?", recorded):
            raise ValueError("Missing Invariants source commit")
        check_member(archive, INVARIANTS, version, commit or recorded)
        return version, archive.read("lib/net10.0/" + DLL)


def check_restore(client, cache, packages):
    assets = json.loads((client / "obj/project.assets.json").read_text(encoding="utf-8-sig"))
    for target in TARGETS:
        restored = {key for key in assets["targets"][target] if key.lower().startswith("immutive.")}
        if restored != packages.keys():
            raise ValueError(f"Unexpected {target} restore: {sorted(restored)}")
    for key, checksum in packages.items():
        name, version = key.lower().split("/")
        if digest(cache / name / version / f"{name}.{version}.nupkg") != checksum:
            raise ValueError(f"Restored package SHA-256 mismatch: {key}")


def consumer(app, feed, sv, inv, hashes, *, direct):
    app.mkdir()
    for file in (ROOT / "tests" / APP).iterdir():
        if file.suffix in (".cs", ".resx"):
            shutil.copy(file, app)
    # The floor must resolve transitively. A direct consumer can request the newer version.
    upgrade = f'<PackageReference Include="{INVARIANTS}" Version="[{inv}]" />' if direct else ""
    (app / f"{APP}.csproj").write_text(f"""<Project Sdk="Microsoft.NET.Sdk">
<PropertyGroup>
  <TargetFrameworks>{";".join(TARGETS)}</TargetFrameworks>
  <OutputType>Exe</OutputType><Nullable>enable</Nullable><ImplicitUsings>enable</ImplicitUsings>
  <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
</PropertyGroup>
<ItemGroup><PackageReference Include="{EDITING}" Version="[{sv}]" />{upgrade}</ItemGroup>
</Project>""", encoding="utf-8")
    cache = app / "cache"
    env = dict(os.environ, NUGET_PACKAGES=str(cache))
    subprocess.run(["dotnet", "restore", "--source", feed], cwd=app, env=env, check=True)
    versions = {NAME: sv, VALIDATION: sv, EDITING: sv, INVARIANTS: inv}
    check_restore(app, cache, {f"{k}/{v}": hashes[f"{k}.{v}.nupkg"] for k, v in versions.items()})
    subprocess.run(["dotnet", "build", "--no-restore", "--disable-build-servers", "-c", "Release", "-m:1"],
                   cwd=app, env=env, check=True)
    for target in TARGETS:
        output = app / "bin/Release" / target
        for name, version in versions.items():
            with ZipFile(feed / f"{name}.{version}.nupkg") as archive:
                if (output / (name + ".dll")).read_bytes() != archive.read(f"lib/net10.0/{name}.dll"):
                    raise ValueError(f"Unexpected {target} binary for {name}")
        subprocess.run(launch(output / f"{APP}.dll", target), cwd=app, env=env, check=True)


def verify(feed, checksum, upgrade=None, upgrade_sha256=None):
    if (upgrade is None) != (upgrade_sha256 is None):
        raise ValueError("Supply both --upgrade and --upgrade-sha256")
    commit = subprocess.check_output(["git", "rev-parse", "HEAD"], cwd=ROOT, text=True).strip()
    hashes = candidate.inspect_feed(feed, checksum, commit)
    sv = minimum = candidate.VERSION
    with TemporaryDirectory() as folder:
        root = Path(folder)
        shutil.copy(ROOT / "global.json", root)
        local = root / "feed"
        shutil.copytree(feed, local)
        verify_hashes(local, hashes)
        rehearsal = upgrade is None
        if rehearsal:
            major, minor, patch = minimum.split(".")
            version = f"{major}.{minor}.{int(patch) + 1}"
            subprocess.run(["dotnet", "pack", ROOT / "src" / INVARIANTS, "-c", "Release",
                            "--artifacts-path", root / "build", "-o", root / "pack",
                            "-warnaserror", "-p:Version=" + version], cwd=ROOT, check=True)
            upgrade = root / "pack" / f"{INVARIANTS}.{version}.nupkg"
            upgrade_sha256 = digest(upgrade)
        version, binary = check_upgrade(upgrade, upgrade_sha256, minimum, commit if rehearsal else None)
        shutil.copy(upgrade, local)
        mixed = {**hashes, upgrade.name: upgrade_sha256}
        verify_hashes(local, mixed)
        consumer(root / "floor", local, sv, minimum, mixed, direct=False)
        consumer(root / "updated", local, sv, version, mixed, direct=True)
        # Re-run the unchanged floor client (including its generated code) with just the new runtime DLL.
        for target in TARGETS:
            output = root / "floor/bin/Release" / target
            (output / DLL).unlink()  # Never modify a hard link into the restore cache.
            (output / DLL).write_bytes(binary)
            subprocess.run(launch(output / f"{APP}.dll", target), cwd=output, check=True)
        verify_hashes(local, mixed)
    verify_hashes(feed, hashes)
    mode = "same-source rehearsal" if rehearsal else "supplied upgrade"
    print(f"{mode}: StructuralView {sv}, Invariants {minimum} -> {version}, {upgrade_sha256}. "
          "Candidate tests only; published compatibility not established.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--feed", type=Path, required=True, help="Unpublished candidate directory")
    parser.add_argument("--sha256", required=True, help="Digest from candidate pack")
    parser.add_argument("--upgrade", type=Path, help="Trusted newer Invariants nupkg, or rehearse on this source")
    parser.add_argument("--upgrade-sha256", help="Independently recorded SHA-256 of the upgrade")
    args = parser.parse_args()
    verify(args.feed.resolve(), args.sha256, args.upgrade, args.upgrade_sha256)
