"""Build and run the Invariants contracts in isolation, or export a development tree."""
import argparse
from pathlib import Path
import shutil
import subprocess
from tempfile import TemporaryDirectory
from xml.etree import ElementTree as ET

ROOT = Path(__file__).resolve().parents[1]
# The release projects retain their tracked paths for NuGet and Source Link.
SOURCE = ROOT if (ROOT / "src").is_dir() else ROOT.parent / "StructuralView"
PROJECTS = ("src/Immutive.Invariants", "src/Immutive.Invariants.Generator", "tests/InvariantsContracts")
SUPPORT = ("global.json", "LICENSE", "Directory.Build.props", "src/Directory.Build.props",
           "tests/Directory.Build.targets", "tests/UseCase.cs")


def inputs():
    files = {SOURCE / path for path in SUPPORT}
    for name in PROJECTS:
        folder = SOURCE / name
        project = folder / (folder.name + ".csproj")
        for item in ET.parse(project).iter("Compile"):
            if "Include" in item.attrib:
                link = Path(item.get("Include").replace("\\", "/"))
                if link.parent != Path("../Inputs") or link.suffix != ".cs":
                    raise ValueError(f"Unexpected linked source in {project}: {link}")
                files.add(SOURCE / "src/Inputs" / link.name)
        for file in folder.rglob("*"):
            if {"bin", "obj", "artifacts", "__pycache__", ".git"}.intersection(file.relative_to(folder).parts):
                continue
            if file.is_symlink():
                raise ValueError(f"Unexpected symlink: {file}")
            if file.is_file():
                files.add(file)
    for file in files:
        if file.resolve(strict=True) != file or not file.is_file():
            raise ValueError(f"Not a regular source file: {file}")
    return sorted(files)


def export(destination):
    files = inputs()
    destination = destination.resolve()
    if any(destination.is_relative_to(SOURCE / name) for name in PROJECTS):
        raise ValueError("Choose a destination outside the source projects")
    destination.mkdir(parents=True, exist_ok=False)
    for source in files:
        target = destination / source.relative_to(SOURCE)
        target.parent.mkdir(parents=True, exist_ok=True)
        shutil.copyfile(source, target)
    (destination / "eng").mkdir()
    shutil.copyfile(__file__, destination / "eng/ci.py")


def check(work):
    for target in ("net10.0", "net11.0"):
        command = ["dotnet", "run", "--project", "tests/InvariantsContracts", "-c", "Release", "-f", target]
        print("+", *command, flush=True)
        subprocess.run(command, cwd=work, check=True)


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--export", type=Path, help="create a new standalone directory and exit without building")
    args = parser.parse_args(argv)
    if args.export:
        export(args.export)
    elif SOURCE == ROOT:
        check(ROOT)
    else:
        with TemporaryDirectory() as folder:
            work = Path(folder) / "Invariants"
            export(work)
            check(work)


if __name__ == "__main__":
    main()
