"""Inspect a pinned comparison. Optionally prepare local, non-distributable test overlays."""
import argparse
import csv
from pathlib import Path
import re
import subprocess

parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("number", choices=["49854", "50846", "51353", "51928"])
parser.add_argument("source", type=Path, help="local repository containing both revisions")
parser.add_argument("pins", type=Path)
parser.add_argument("--out", type=Path, help="new local scratch folder outside source (omit for inspection only)")
args = parser.parse_args()
source = args.source.resolve(strict=True)
with args.pins.open(encoding="utf-8-sig", newline="") as f:
    pin, = (p for p in csv.DictReader(f) if p["pr"] == args.number)
parent, merged = pin["parent"], pin["merged"]


def git(*opts):
    return subprocess.check_output(["git", "-C", str(source), *opts])


for name, revision in [("parent", parent), ("merged", merged)]:
    if not re.fullmatch("[a-f0-9]{40}", revision):
        parser.error("invalid revision")
    if git("rev-parse", revision + "^{tree}").decode().strip() != pin[name + "_tree"]:
        parser.error("unexpected tree")
if git("rev-parse", merged + "^1").decode().strip() != parent:
    parser.error("unexpected parent")


def read(revision, path):
    return git("show", revision + ":" + path).decode("utf-8").replace("\r\n", "\n")


def selected(text, prefixes, expected_methods, expected_rows):
    # These layouts are specific to the fixed image-resizing fixtures.
    starts = list(re.finditer(r"^        \[(?:Data)?TestMethod\]\n", text, re.M))
    blocks = []
    rows = 0
    for start in starts:
        end = text.index("\n        }\n", start.end()) + len("\n        }\n")
        method = text[start.start():end]
        identifier = re.search(r"public (?:async Task|void) (\w+)\(", method)
        if identifier and identifier[1].startswith(prefixes):
            blocks.append(method)
            rows += max(1, method.count("[DataRow("))
    if (len(blocks), rows) != (expected_methods, expected_rows):
        parser.error("unexpected method selection")
    print("added methods", len(blocks), "cases", rows)
    return "\n".join(blocks)


files = {}
if args.number == "49854":
    prefix = "src/modules/imageresizer/tests/"
    options = prefix + "Models/CliOptionsTests.cs"
    operation = prefix + "Models/ResizeOperationTests.cs"
    executor = prefix + "Cli/ImageResizerCliExecutorTests.cs"
    suffix = "\n    }\n}\n"
    for key, methods, size in (
        (options, ("Parse_WithConversionError_", "Parse_WithNegativeWidth_",
                   "Parse_WithNonFiniteDimension_", "Parse_WithBothCustomDimensionsZero_",
                   "Parse_WithOnlyZeroWidth_", "Parse_WithDimensionAboveInt32Range_",
                   "Parse_WithGroupedDimensionAboveInt32Range_"), (8, 11)),
        (operation, ("TransformRejectsScaledDimensions", "TransformRejectsNegativeFractional",
                     "TransformRoundsPositiveFractionalFill"), (3, 3)),
    ):
        old = read(parent, key)
        new = read(merged, key)
        if not old.endswith(suffix):
            parser.error("unexpected fixture ending")
        if key == options:
            old = old.replace("using System;\n", "using System;\nusing System.Globalization;\n", 1)
        files[key] = old[:-len(suffix)] + "\n\n" + selected(new, methods, *size).rstrip() + suffix
    new = read(merged, executor)
    header = new[:new.index("        [TestMethod]")]
    files[executor] = header + selected(new, ("Run_WithOutOfRangePresetAndReplace_",), 1, 1).rstrip() + suffix
    files[prefix + "Independent.cs"] = (Path(__file__).parent / "portable" / "Independent.cs").read_text()
elif args.number == "51353":
    prefix = "src/modules/cmdpal/Tests/Microsoft.CmdPal.UI.ViewModels.UnitTests/"
    for fixture in ("PersistenceService", "ProviderFallbackSettings", "SettingsService"):
        path = prefix + fixture + "Tests.cs"
        files[path] = read(merged, path)
    files[prefix + "IndependentSettings.cs"] = (Path(__file__).parent / "51353" / "IndependentSettings.cs").read_text()
    files[prefix + "FollowUp.cs"] = (Path(__file__).parent / "51353" / "FollowUp.cs").read_text()
elif args.number == "51928":
    print("Reference-only internal helper test. Run live UI suites separately.")
    path = "src/modules/poweraccent/PowerAccent.Core.UnitTests/CharacterDescriptionTests.cs"
    files[path] = read(merged, path)
else:
    print("No upstream tests added. Verify OS activation separately.")
print("fixture files", len(files))
if files and args.out:
    out = args.out.resolve()
    if source in out.parents or out == source:
        parser.error("output must be separate from the Git repository")
    out.mkdir(parents=False, exist_ok=False)
    # Keep the notices separate from the overlay to avoid overwriting variant notices.
    for name, revision in (("parent", parent), ("merged", merged)):
        folder = out / name
        folder.mkdir()
        for filename in ("LICENSE", "NOTICE.md"):
            (folder / filename).write_bytes(git("show", revision + ":" + filename))
    for relative, content in files.items():
        target = out / "tests-only" / relative
        target.parent.mkdir(parents=True, exist_ok=True)
        target.write_bytes(content.encode("utf-8"))
