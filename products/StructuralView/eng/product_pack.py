"""Package exactly one product, using the reviewed dependency floor for StructuralView."""
from hashlib import sha256
from pathlib import Path
import shutil
import subprocess
from tempfile import TemporaryDirectory
from zipfile import ZipFile

from package_set import (INVARIANTS, NAME, check_member, package_modules, project_name,
                         release_digest, ui_config, verify_hashes)
from products import INV, SV, read
from verify_distribution import verify_skills
from verify_source_link import verify_modules


def check_set(feed, selected, commit, source):
    expected = {f"{name}.{selected.version}.nupkg": name for name in selected.packages}
    if {p.name for p in feed.iterdir()} != expected.keys():
        raise ValueError("Unexpected product contents")
    hashes = {}
    for filename, name in expected.items():
        package = feed / filename
        if package.is_symlink() or not package.is_file():
            raise ValueError("Expected an original package")
        with ZipFile(package) as archive:
            verify_skills(archive, source, name, selected.version, commit)
            check_member(archive, name, selected.version, commit, invariants_minimum=selected.minimum)
        hashes[filename] = sha256(package.read_bytes()).hexdigest()
    return hashes


def pack_members(source, output, selected, commit, floor=None, *, rehearsal=False):
    """Build without rewriting a nuspec or any other part of a verified package."""
    with TemporaryDirectory() as tmp:
        home = Path(tmp)
        options = []
        if selected.name == SV:
            if not floor or floor.name != f"{INVARIANTS}.{selected.minimum}.nupkg":
                raise ValueError("Missing verified minimum dependency")
            local = home / "feed"
            local.mkdir()
            shutil.copy(floor, local)
            options = [f"-p:VerifiedInvariantsVersion={selected.minimum}",
                       f"-p:RestoreConfigFile={ui_config(home, website=True)}",
                       f"-p:RestorePackagesPath={home / 'packages'}"]
        for name in selected.packages:
            if name == NAME and not rehearsal:
                continue  # Core passed the standalone checks in pack.py.
            args = ["dotnet", "pack", source / "src" / project_name(name), "-c", "Release",
                    "-o", output, "-m:1", "--disable-build-servers", "-warnaserror",
                    "-p:Version=" + selected.version, *options]
            if rehearsal:
                args.extend(["--artifacts-path", home / "build",
                             "-p:PackageReadmeVersion=" + read(source, SV).version])
            subprocess.run(args, cwd=source, check=True)
        hashes = check_set(output, selected, commit, source)
        projects = {dll: folder for dll, folder in package_modules().items()
                    if (folder.startswith("src/Immutive.Invariants")) == (selected.name == INV)}
        verify_modules([output / f for f in hashes], source, commit, projects,
                       isolated=rehearsal, online=not rehearsal)
        if selected.name == SV:
            actual = home / "packages" / INVARIANTS.lower() / selected.minimum / floor.name.lower()
            if actual.read_bytes() != floor.read_bytes():
                raise ValueError("Validation did not compile against the verified Invariants package")
            if not rehearsal:
                from verify_editing import verify as editing
                from verify_desktop import verify as desktop
                for filename in hashes:
                    shutil.copy(output / filename, local)
                editing(local, selected.version, invariants_version=selected.minimum)
                desktop(local, selected.version, invariants_version=selected.minimum)
        verify_hashes(output, hashes)
        return hashes


def pack_product(source, tag, output, commit):
    from verify_nuget import released_floor
    from verify import consume, run, verify_package
    selected = read(source, tag.partition("/")[0], tag=tag)
    if selected.name == INV:
        return pack_members(source, output, selected, commit)
    with TemporaryDirectory() as tmp:
        floor = released_floor(source, selected.minimum, Path(tmp))
        run("dotnet", "build", "src/StructuralView", "-c", "Release", "-warnaserror", cwd=source)
        if verify_package(output, source) != selected.version:
            raise ValueError("Core version mismatch")
        core = output / f"{NAME}.{selected.version}.nupkg"
        original = sha256(core.read_bytes()).hexdigest()
        for native in (False, True):
            consume(native, package=core, source=source)
        hashes = pack_members(source, output, selected, commit, floor)
        if hashes[core.name] != original:
            raise ValueError("Core changed during validation")
        return hashes


def rehearse(source, feed, digest):
    """Use the checked local candidate in place of the as-yet unpublished dependency."""
    import candidate
    from products import Product, GROUPS
    from mixed_versions import consumer
    commit = subprocess.check_output(["git", "rev-parse", "HEAD"], cwd=source, text=True).strip()
    hashes = candidate.inspect_feed(feed, digest, commit)
    with TemporaryDirectory() as tmp:
        root = Path(tmp)
        shutil.copy(source / "global.json", root)
        floor = feed / f"{INVARIANTS}.{candidate.VERSION}.nupkg"
        selected = Product(SV, "1.1.0", GROUPS[SV], candidate.VERSION)
        pack = root / "product"
        pack.mkdir()
        staged = pack_members(source, pack, selected, commit, floor, rehearsal=True)
        from verify_usage import check_links
        check_links(pack / f"{NAME}.{selected.version}.nupkg", source)
        local = root / "feed"
        shutil.copytree(pack, local)
        shutil.copy(floor, local)
        expected = {**staged, floor.name: hashes[floor.name]}
        consumer(root / "consumer", local, selected.version, selected.minimum, expected, direct=False)
        verify_hashes(local, expected)
        print("Rehearsal only:", selected.tag, "minimum", selected.minimum, release_digest(staged))
    verify_hashes(feed, hashes)
