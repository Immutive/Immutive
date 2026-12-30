"""Compile only the decision method and the actual retry loop in an isolated project."""
from pathlib import Path
import argparse
import shutil

p = argparse.ArgumentParser(description=__doc__)
p.add_argument("source", type=Path)
p.add_argument("out", type=Path)
args = p.parse_args()
root = args.source.resolve(strict=True)
out = args.out.resolve()
if root in out.parents:
    p.error("use a new, independent directory")
out.mkdir(exist_ok=False)
for name in ["LICENSE", "NOTICE.md"]:
    shutil.copy(root / name, out)
for name in ["Paste.csproj", "Tests.cs"]:
    shutil.copy(Path(__file__).resolve().parent / name, out)
code = (root / "src/modules/AdvancedPaste/AdvancedPaste/Helpers/ClipboardHelper.cs").read_text(encoding="utf-8-sig")
header = code[:code.index("using ")]
if "Copyright" not in header or "MIT" not in header:
    p.error("review file notice")
body = code[code.index("    internal static async Task TryCopyPasteAsync("):code.index("    internal static void SetTextContent(")]
body += code[code.index("    private static bool Flush()"):code.index("    private static async Task<bool> FlushAsync()")]
(out / "Subject.cs").write_text(header + "internal static partial class Paste\n{\n" + body + "}\n")
