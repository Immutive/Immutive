"""Replay the fixed experiments with the standalone product in an isolated copy."""
import argparse
import hashlib
import os
from pathlib import Path
import shutil
import subprocess
import tempfile
from xml.etree import ElementTree as ET

HERE = Path(__file__).resolve().parent
STUDY = HERE.parent
ROOT = STUDY.parents[2]


def prepare(work, name):
    source = STUDY / ("Bench" if name == "Hot" else name)
    dest = work / name
    dest.mkdir()
    for file in source.glob("*.cs"):
        text = file.read_text(encoding="utf-8").replace("using MemoStudy;", "using Immutive.Memoization;")
        text = text.replace("Memoization.By", "Memoize.By")
        if name == "Cases":
            text = text.replace("round < 20", "round < 2")
        if name == "Hot":
            text = text.replace("smoke ? 1 : 20", "smoke ? 1 : 6").replace(
                "foreach (var work in Work.Cases())",
                'foreach (var work in Work.Cases().Where(x => x.Reuse == 100 && '
                '(x.Name == "rate" || x.Name == "reload" && x.Keys == 64)))')
        (dest / file.name).write_text(text, encoding="utf-8")

    project = ET.parse(source / (source.name + ".csproj"))
    group = project.find("ItemGroup")
    for ref in group.findall("ProjectReference"):
        if ref.get("OutputItemType") == "Analyzer":
            for path in ref.get("Include").split(";"):
                dlls = path.rsplit("/", 1)[0] + "/bin/Release/netstandard2.0/*.dll"
                ET.SubElement(group, "Analyzer", Include=dlls)
        group.remove(ref)
    ET.SubElement(group, "ProjectReference", Include="../product/Immutive.Memoization.csproj")
    if name == "Cases":
        for tag, folder in (("P", "products"), ("Examples", "examples")):
            project.find("PropertyGroup/" + tag).text = str(ROOT / folder)
        dlls = source / "bin/Release/$(TargetFramework)/Immutive.*.dll"
        ET.SubElement(group, "Reference", Include=str(dlls))
    else:
        group.find("Compile").set("Include", str(STUDY.parent / "interning/core/InterningContext.cs"))
    project.write(dest / (source.name + ".csproj"), encoding="utf-8")
    subprocess.run(["dotnet", "build", "-c", "Release", "-m:1", "--disable-build-servers",
                    "-p:UseSharedCompilation=false"], cwd=dest, check=True)


def run(product):
    product = product.resolve() / "src/Immutive.Memoization"
    out = HERE / "obj"
    out.mkdir(exist_ok=True)
    work = Path(tempfile.mkdtemp(dir=out))
    print("Output", work, flush=True)
    target = work / "product"
    target.mkdir()
    for file in ("Immutive.Memoization.csproj", "Memoize.cs"):
        shutil.copyfile(product / file, target / file)
    print("Memoize.cs SHA-256", hashlib.sha256((target / "Memoize.cs").read_bytes()).hexdigest())
    for name in ("Cases", "Bench", "Hot"):
        prepare(work, name)
    env = dict(os.environ, DOTNET_TieredCompilation="0")
    for name, prefix in (("Cases", "replay"), ("Bench", "all"), ("Hot", "focus")):
        for v in (10, 11):
            dll = "Cases.dll" if name == "Cases" else "Bench.dll"
            command = ["dotnet", work / name / f"bin/Release/net{v}.0" / dll]
            if name == "Bench":
                command.append("--smoke")
            with (work / f"{prefix}-{v}.csv").open("wb") as output:
                if name == "Cases":
                    with (work / f"replay-{v}.txt").open("wb") as trace:
                        subprocess.run(command, env=env, check=True, stdout=output, stderr=trace)
                else:
                    subprocess.run(command, env=env, check=True, stdout=output)
    return work


if __name__ == "__main__":
    from confirm import confirm
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("product", type=Path, help="Path to products/Memoization")
    confirm(run(parser.parse_args().product))
