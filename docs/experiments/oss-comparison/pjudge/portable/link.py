"""Prepare an isolated net10.0 parser test. Run only on local disposable copies."""
from pathlib import Path
import argparse
import re
import shutil
import xml.etree.ElementTree as ET

parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("tree", type=Path, help="PowerToys root for code under test")
parser.add_argument("fixture", type=Path, help="PowerToys tree for official test cases")
parser.add_argument("out", type=Path, help="new scratch directory outside the source tree")
parser.add_argument("--base", action="store_true", help="use unmodified original tests only")
parser.add_argument("--extra", action="append", default=[], help="additional production file relative to ui/")
args = parser.parse_args()
here = Path(__file__).resolve().parent
out = args.out.resolve()
root = args.tree.resolve(strict=True)
source = args.fixture.resolve(strict=True)
for tree in (root, source):
    if tree in out.parents or not all((tree / name).is_file() for name in ("LICENSE", "NOTICE.md")):
        parser.error("need independent paths and original notices")
out.mkdir(parents=True, exist_ok=False)
for notice in ("LICENSE", "NOTICE.md"):
    shutil.copy(source / notice, out)
    if (root / notice).read_bytes() != (source / notice).read_bytes():
        (out / "production-notices").mkdir(exist_ok=True)
        shutil.copy(root / notice, out / "production-notices")
shutil.copy(here / "Parse.csproj", out)
sub = Path("src/modules/imageresizer")
ui = (root / sub / "ui").resolve(strict=True)
files = [ui / p for p in ("Models/CliOptions.cs", "Models/ResizeUnit.cs", "Models/ResizeFit.cs",
                          "Properties/Resources.cs", *args.extra)]
for part in ("Commands", "Options"):
    files.extend(sorted((ui / "Cli" / part).glob("*.cs")))
if any(ui not in p.resolve(strict=True).parents for p in files):
    parser.error("all production files must be within ui")
files.append(here / "StandIns.cs")
tests = (source / sub / "tests/Models/CliOptionsTests.cs").read_text(encoding="utf-8-sig")
if not args.base:
    # Use the matching public API for both candidates. Do not compile extra tests
    # for the upstream private CLI entry point or unrelated bundle processing.
    groups = re.split(r"(?=^        \[(?:Data)?TestMethod\])", tests, flags=re.M)
    prefix = groups.pop(0)
    if not groups:
        parser.error("test fixture format changed")
    in_additions = False
    kept = []
    for group in groups:
        name = re.search(r"public void (\w+)\(", group).group(1)
        if name.startswith(("Parse_WithConversionError_", "Parse_WithNegativeWidth_",
                            "Parse_WithNonFiniteDimension_", "Parse_WithBothCustomDimensionsZero_",
                            "Parse_WithOnlyZeroWidth_", "Parse_WithDimensionAboveInt32Range_",
                            "Parse_WithGroupedDimensionAboveInt32Range_")):
            kept.append(group)
        elif name == "Parse_WithUnknownLongOption_ReturnsError":
            in_additions = True
        elif not in_additions:
            kept.append(group)
    if not kept or kept[-1] != groups[-1] or not in_additions:
        parser.error("review upstream test boundaries")
    tests = prefix + "".join(kept)
    files.append(here / "Independent.cs")
local_tests = out / "CliOptionsTests.cs"
local_tests.write_text(tests)
files.append(local_tests)
project = ET.Element("Project")
items = ET.SubElement(project, "ItemGroup")
for f in files:
    ET.SubElement(items, "Compile", Include=str(f.resolve(strict=True)))
ET.SubElement(items, "None", Include=str(ui / "Strings/en-us/Resources.resw"),
              Link="Resources.resw", CopyToOutputDirectory="Always")
ET.ElementTree(project).write(out / "Linked.props", encoding="utf-8")
