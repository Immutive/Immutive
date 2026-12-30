"""Stage a comparison of description selection. No native ICU or keyboard hook."""
from pathlib import Path
import argparse
import shutil

p = argparse.ArgumentParser(description=__doc__)
p.add_argument("source", type=Path)
p.add_argument("out", type=Path)
p.add_argument("--reference", action="store_true", help="include the R-only tests")
args = p.parse_args()
root = args.source.resolve(strict=True)
out = args.out.resolve()
if root in out.parents:
    p.error("use a new, independent directory")
out.mkdir(exist_ok=False)
for name in ["LICENSE", "NOTICE.md"]:
    shutil.copy(root / name, out)
here = Path(__file__).resolve().parent
for name in ["Tests.cs", "Description.csproj"]:
    shutil.copy(here / name, out)
base = root / "src/modules/poweraccent"
code = (base / "PowerAccent.Core/PowerAccent.cs").read_text(encoding="utf-8-sig")
header = code[:code.index("using ")]
if "Copyright" not in header or "MIT" not in header:
    p.error("review file notice")
start = code.index("    private void PrepareCharacters(")
body = code[start:code.index("    private string[] GetCharacters(", start)]
desc = code.index("string GetCharacterDescription(")
begin = code.rfind("\n", 0, desc) + 1
body += code[begin:code.index("    private void SendInputAndHideToolbar(", desc)]
(out / "Subject.cs").write_text(header + "using System.Globalization;\nnamespace PowerAccent.Core;\n"
                                 "public partial class PowerAccent\n{\n" + body + "}\n")
if args.reference:
    shutil.copy(base / "PowerAccent.Core.UnitTests/CharacterDescriptionTests.cs", out)
