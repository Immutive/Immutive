"""Build both hosts from the exact C# sources in the downloadable project."""

import argparse
import json
from pathlib import Path
import re
import shutil
import subprocess
from tempfile import TemporaryDirectory
from textwrap import dedent, indent
from xml.etree import ElementTree as ET
from zipfile import ZipFile, ZipInfo, ZIP_DEFLATED

from branding import product_source

HERE = Path(__file__).resolve().parent
ROOT = HERE.parent
CORE = "Immutive.StructuralView"


def specialize(source, editing, validation, *, query=False):
    """Keep only the selected release's example code, including conditional attributes."""
    pattern = r"^#if (EDITING|VALIDATION|!INVARIANTS_1_0)\n(.*?)(?:^#else\n(.*?))?^#endif\n"
    enabled = {"EDITING": editing, "VALIDATION": validation, "!INVARIANTS_1_0": query}
    source = re.sub(pattern, lambda m: m[2] if enabled[m[1]] else (m[3] or ""), source, flags=re.M | re.S)
    if re.search(r"^#(if|else|endif)", source, re.M):
        raise ValueError("Unsupported conditional in sample")
    return source


def snippets(sample):
    result = {}
    for file in sorted(sample.glob("*.cs")):
        text = file.read_text(encoding="utf-8")
        matches = re.findall(r"^ *// <snippet (\w+)>\n(.*?)^ *// </snippet>$", text, re.M | re.S)
        if len(matches) != text.count("// <snippet ") or len(matches) != text.count("// </snippet>"):
            raise ValueError(f"Check snippet boundaries in {file}")
        for key, code in matches:
            if key in result or not code.strip():
                raise ValueError(f"Duplicate or empty snippet {key}")
            result[key] = dedent(code).strip()
    return result


def project(version, editing, validation, invariants_version=None):
    # Keep exactly one reference mode. Pin every dependency in a release download.
    props = ET.parse(HERE / "sample" / "Sample.props").getroot()
    group = props.find("PropertyGroup")
    for key in ("SampleEditing", "SampleValidation", "DefineConstants"):
        for prop in group.findall(key):
            group.remove(prop)
    for items in props.findall("ItemGroup"):
        if (items.find("ProjectReference") is not None) != (version == "next"):
            props.remove(items)
            continue
        del items.attrib["Condition"]
        for item in list(items):
            if ("Condition" in item.attrib and
                    not (validation if "SampleValidation" in item.attrib["Condition"] else editing)):
                items.remove(item)
            else:
                item.attrib.pop("Condition", None)
                if item.tag == "PackageReference":
                    item.set("Version", f"[{version}]")
        if version != "next" and validation and invariants_version:
            ET.SubElement(items, "PackageReference", Include="Immutive.Invariants", Version=f"[{invariants_version}]")
    ET.indent(props)
    return ET.tostring(props, encoding="utf-8")


def program(data, body):
    """Put the schema before its first use. C# requires an explicit entry point here."""
    return f"""using System;
using System.Collections.Immutable;
using System.Linq;
using Immutive.StructuralView;

{data["basicModel"]}

internal static class Program
{{
    public static void Main()
    {{
{indent(body, "        ")}
    }}
}}"""


def starter(data):
    return program(data, f"""{data["basicBefore"]}
{data["basicAfter"]}

{data["basicBoth"]}

foreach (var change in diff.Changes)
{{
    var id = change.Path.Select(s => s.Key)
        .OfType<string>().Single();
    Console.WriteLine(
        $"{{id}}: {{change.Before?.Value}} -> {{change.After?.Value}}");
}}""")


def walkthrough(data):
    """Compile the same excerpts together as a reader moving from chapter to chapter."""
    cases = []
    for inputs in ("basicAfter", "basicKeep"):
        for scope in ("basicBoth", "basicA", "basicB"):
            names = ["basicBefore", inputs, "lookup", "reversePoints", "allPoints",
                     "missing", scope, "basicDisplay", "restore"]
            code = "\n".join(data[key] for key in names)
            code += "\nConsole.WriteLine(diff.Changes.Count());"
            cases.append("{\n" + indent(code, "    ") + "\n}")
    return program(data, "\n".join(cases))


def download(destination, version, sha, editing, validation, invariants, invariants_version=None):
    with ZipFile(destination, "w") as archive:
        def put(path, data):
            archive.writestr(ZipInfo(path.as_posix()), data, compress_type=ZIP_DEFLATED)

        tours = ["core"] + (["validation"] if validation else []) + (["editing", "lists"] if editing else [])
        commands = "\n".join(f"dotnet run --project website/sample -- --{tour}" for tour in tours)
        if invariants:
            commands += "\ndotnet run --project website/invariants"
        if validation:
            commands += "\ndotnet run --project website/validation"
        steps = f"""```sh
dotnet run --project website/quickstart
dotnet run --project website/sample
{commands}
```"""
        source = product_source(sha, "tree") + "/website"
        put(Path("README.md"), f"""# StructuralView · {version}

[日本語](README.ja.md)

Run the comparison and checks from this folder. Use a .NET 10 SDK or a .NET 11 SDK with the .NET 10 runtime.

{steps}

The first command runs the Core-only example from the guide.

The browser and console hosts share website/sample/Review.cs. All data is fictional and held in memory.

{source}
""")
        put(Path("README.ja.md"), f"""# StructuralView · {version}

[English](README.md)

このフォルダーから比較と検査を実行します。.NET 10 SDK または .NET 11 SDK と .NET 10 ランタイムを使用します。

{steps}

最初のコマンドは入門の最小例を Core だけで実行します。

ブラウザーとコンソールは website/sample/Review.cs を共有します。すべて架空のデータで、メモリ上で扱います。

{source}
""")
        for folder in ("sample", "browser"):
            for file in sorted((HERE / folder).iterdir()):
                if file.suffix not in (".cs", ".csproj", ".resx", ".props", ".js"):
                    continue
                data = file.read_bytes()
                if file.suffix == ".cs":
                    data = specialize(file.read_text(encoding="utf-8"), editing, validation).encode()
                elif file.name == "Sample.props":
                    data = project(version, editing, validation, invariants_version)
                put(file.relative_to(ROOT), data)
        quick = Path("website/quickstart")
        put(quick / "Quickstart.csproj", (HERE / "sample/Review.csproj").read_bytes())
        put(quick / "Sample.props", project(version, False, False))
        put(quick / "Program.cs", starter(snippets(HERE / "sample")))
        if invariants:
            folder = Path("website/invariants")
            source = (ROOT / folder / "Program.cs").read_text(encoding="utf-8")
            # A StructuralView release can still target the independent Invariants 1.0 floor.
            query = not (invariants_version or version).startswith("1.0.")
            put(folder / "Program.cs", specialize(source, editing, validation, query=query))
            for resource in sorted((ROOT / folder).glob("Text*.resx")):
                put(resource.relative_to(ROOT), resource.read_bytes())
            path = folder / "Factories.csproj"
            example = ET.parse(ROOT / path).getroot()
            if version != "next":
                references = example.find("ItemGroup")
                references.clear()
                ET.SubElement(references, "PackageReference", Include="Immutive.Invariants", Version=f"[{invariants_version or version}]")
            ET.indent(example)
            put(path, ET.tostring(example, encoding="utf-8"))
        if validation:
            # A standalone consumer proves that validation works without Editing even in the full ZIP.
            folder = Path("website/validation")
            put(folder / "Sample.props", project(version, False, True, invariants_version))
            put(folder / "Validation.csproj", """<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
  </PropertyGroup>
  <Import Project="Sample.props" />
  <ItemGroup>
    <Compile Include="../sample/ValidationTour.cs" Link="ValidationTour.cs" />
    <EmbeddedResource Include="../sample/Labels*.resx" Link="%(Filename)%(Extension)" />
  </ItemGroup>
</Project>
""")
            put(folder / "Program.cs", """using Immutive.StructuralView;

[assembly: StructureDisplayResource(typeof(Checkout.Labels))]
Basics.ValidationTour.Run(Console.Out);

namespace Checkout { public static class Labels; }
""")
        put(Path("LICENSE"), (ROOT / "LICENSE").read_bytes())
        if version == "next":
            for props in (Path("Directory.Build.props"), Path("src/Directory.Build.props")):
                put(props, (ROOT / props).read_bytes())
            names = ["StructuralView", "StructuralView.Generator"]
            if invariants:
                names.extend(["Immutive.Invariants", "Immutive.Invariants.Generator"])
            if validation:
                names.append("StructuralView.Validation")
            if editing:
                names.append("StructuralView.Editing")
            shared = set()
            for name in names:
                folder = ROOT / "src" / name
                for item in ET.parse(folder / (name + ".csproj")).findall("ItemGroup/Compile[@Include]"):
                    include = item.get("Include")
                    if include.startswith("../Inputs/"):
                        shared.add((folder / include).resolve().relative_to(ROOT))
                for file in sorted(folder.rglob("*")):
                    if set(file.relative_to(folder).parts) & {"bin", "obj"}:
                        continue
                    if file.suffix in (".cs", ".csproj", ".resx", ".md"):
                        put(file.relative_to(ROOT), file.read_bytes())
            for source in sorted(shared):
                put(source, (ROOT / source).read_bytes())


def check_invariants_readme(project):
    """Compile each paired example in isolation. Never join two unrelated code fences."""
    def examples(name):
        readme = (project.parents[1] / "src/Immutive.Invariants" / name).read_text(encoding="utf-8")
        return re.findall(r"^```csharp\n((?:(?!^```).)*?)\n```\s+^```text\n((?:(?!^```).)*?)\n```",
                          readme, re.M | re.S)

    pairs = examples("README.md")
    if pairs != examples("README.ja.md"):
        raise ValueError("Invariants README examples or expected results differ between languages")
    expected = [["20", "Order"], ["RangeAttribute True", "Order False", "Order"],
                ["Missing Count", "1..64", "Automatic"]]
    if [output.splitlines() for _, output in pairs] != expected:
        raise ValueError("Expected the construction, individual rule and partial input examples")
    first = pairs[0][0]
    if not first.index("class Window") < first.index("static void Main()") < first.index("Window.Create("):
        raise ValueError("Define Window before running the README example")
    for index, (code, output) in enumerate(pairs):
        folder = project.parent / f"readme{index}"
        folder.mkdir()
        shutil.copyfile(project / "Factories.csproj", folder / "Readme.csproj")
        (folder / "Program.cs").write_text(code, encoding="utf-8")
        subprocess.run(["dotnet", "build", folder, "-c", "Release", "--disable-build-servers"], cwd=ROOT, check=True)
        lines = subprocess.check_output(["dotnet", folder / "bin/Release/net10.0/Readme.dll"], cwd=ROOT, text=True)
        if lines.splitlines() != output.splitlines():
            raise ValueError(f"Unexpected Invariants README result in example {index + 1}: {lines}")


def build(out: Path, version: str, sha: str, packages: list[str], *, console_only=False, invariants_version=None):
    if CORE not in packages or (version != "next" and not re.fullmatch(r"\d+\.\d+\.\d+", version)):
        raise ValueError("Expected Core and an explicit package version or next")
    out.mkdir(parents=True, exist_ok=True)
    archive = out / "sample.zip"
    invariants = "Immutive.Invariants" in packages
    download(archive, version, sha, CORE + ".Editing" in packages, CORE + ".Validation" in packages, invariants, invariants_version)
    with TemporaryDirectory() as folder:
        root = Path(folder)
        with ZipFile(archive) as project_zip:
            project_zip.extractall(root)
        sample = root / "website" / "sample"
        data = snippets(sample)
        if invariants:
            data.update(snippets(root / "website/invariants"))
        quick = root / "website" / "quickstart"
        data["starter"] = (quick / "Program.cs").read_text(encoding="utf-8")
        if data["starter"] != starter(data):
            raise ValueError("The starter differs from the examples for this version")
        (out / "snippets.json").write_text(json.dumps(data, ensure_ascii=False), encoding="utf-8")

        def dotnet(*args):
            subprocess.run(["dotnet", *args], cwd=ROOT, check=True)

        # Build the actual download. Its assertions are independent of the generated site.
        options = ["-c", "Release", "--disable-build-servers"]
        dotnet("build", quick, *options)
        output = subprocess.check_output(["dotnet", quick / "bin/Release/net10.0/Quickstart.dll"],
                                         cwd=ROOT, text=True)
        if sorted(output.splitlines()) != ["A: 10 -> 15", "B: 20 -> 25"]:
            raise ValueError(f"Unexpected guide result: {output}")
        # Only the temporary extraction changes. The ZIP retains the minimal two-point example.
        (quick / "Program.cs").write_text(walkthrough(data), encoding="utf-8")
        dotnet("build", quick, *options, "--no-restore")
        counts = subprocess.check_output(["dotnet", quick / "bin/Release/net10.0/Quickstart.dll"],
                                        cwd=ROOT, text=True).splitlines()
        if counts != ["2", "1", "1", "1", "1", "0"]:
            raise ValueError(f"Unexpected counts from the combined guide snippets: {counts}")
        if invariants:
            folder = root / "website/invariants"
            if version == "next":
                check_invariants_readme(folder)
            dotnet("build", folder, *options)
            output = folder / "bin/Release/net10.0"
            if list(output.glob(CORE + "*.dll")):
                raise ValueError("Standalone invariants pulled in StructuralView")
            result = subprocess.check_output(["dotnet", output / "Factories.dll"], cwd=ROOT, encoding="utf-8")
            if result.splitlines() != ["10–20", "Order: Start, End",
                                       "End cannot be earlier than start.", "終了時刻を開始時刻以降にしてください。"]:
                raise ValueError(f"Unexpected invariant factory results: {result}")
        dotnet("build", sample, *options)
        program = sample / "bin/Release/net10.0/Review.dll"
        dotnet(program, "--snapshots", out.resolve())
        def exercise(name):
            return subprocess.check_output(["dotnet", program, "--" + name], cwd=ROOT, text=True).splitlines()

        if exercise("core")[0] != "x: 10 -> 15":
            raise ValueError("Unexpected initial comparison")
        if CORE + ".Validation" in packages:
            dotnet("build", root / "website/validation", *options)
            output = root / "website/validation/bin/Release/net10.0"
            if (output / (CORE + ".Editing.dll")).exists():
                raise ValueError("Standalone validation pulled in Editing")
            standalone = subprocess.check_output(["dotnet", output / "Validation.dll"], cwd=ROOT, text=True)
            if standalone.splitlines() != exercise("validation") or not standalone.startswith("101: RangeAttribute $/Points"):
                raise ValueError("Validation results diverged")
        if CORE + ".Editing" in packages:
            if "Accepted: False, retry: True, calls: 2" not in exercise("editing"):
                raise ValueError("Missing failed save and retry")
            values = subprocess.check_output(["dotnet", program, "--lists"], cwd=ROOT, text=True).splitlines()
            if values != ["Original: [5, 5]", "Draft: [5, 6]", "Undo: [5, 5]", "Redo: [5, 6]",
                          "back/A.X: 20 -> 25", "front/A.X: 10 -> 10"]:
                raise ValueError(f"Unexpected list editing results: {values}")
        if console_only:
            return
        publish = root / "publish"
        dotnet("publish", root / "website/browser", *options, "-o", publish)
        runtime = out / "runtime"
        shutil.copytree(publish / "wwwroot/_framework", runtime / "_framework")
        shutil.copyfile(root / "website/browser/run.js", runtime / "run.js")


def verify_core():
    """Run the current Core-only download without restoring a previous StructuralView release."""
    sha = subprocess.check_output(["git", "rev-parse", "HEAD"], cwd=ROOT, text=True).strip()
    with TemporaryDirectory() as output:
        build(Path(output), "next", sha, [CORE], console_only=True)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=verify_core.__doc__)
    parser.add_argument("--verify-core", action="store_true", required=True)
    parser.parse_args()
    verify_core()
