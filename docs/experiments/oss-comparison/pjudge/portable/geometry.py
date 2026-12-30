"""Optional isolated arithmetic probe. Use on new, disposable link.py outputs only."""
import argparse
from pathlib import Path
import xml.etree.ElementTree as ET
p = argparse.ArgumentParser(description=__doc__)
p.add_argument("out", type=Path)
opt = p.parse_args()
out = opt.out.resolve(strict=True)
props = ET.parse(out / "Linked.props")
items = props.getroot().find("ItemGroup")
models, = [Path(item.get("Include")).parent for item in items.findall("Compile")
           if Path(item.get("Include")).name == "CliOptions.cs"]
for name in ("ResizeSize", "ResizeOperation"):
    code = (models / (name + ".cs")).read_text(encoding="utf-8-sig")
    header = code[:code.index("using System;")]
    if "Copyright" not in header or "MIT" not in header:
        raise ValueError("Review file notice")
    if name == "ResizeSize":
        content = code[code.index("        public bool HasAuto"):code.index("        private static string ReplaceTokens")]
        content += code[code.index("        private double ConvertToPixels"):code.index("        public override string ToString")]
        cls = "Scale"
    else:
        start = "        private (uint ScaledWidth"
        if "        private static void ValidatePixelDimensions" in code:
            start = "        private static void ValidatePixelDimensions"
        content = code[code.index(start):code.index("        private async Task<BitmapEncoder> CreateFreshEncoderAsync")]
        cls = "Geometry"
    # Preserve the selected method bodies and headers. No extracted source goes in the study.
    f = out / (name + ".part.cs")
    with f.open("x") as target:
        target.write(header + "using System;\nusing System.Diagnostics;\nusing System.Globalization;\n"
                     "using ImageResizer.Properties;\nnamespace ImageResizer.Models;\n"
                     "internal partial class " + cls + "\n{\n" + content + "}\n")
    ET.SubElement(items, "Compile", Include=str(f))
ET.SubElement(items, "Compile", Include=str(Path(__file__).resolve().parent / "Geometry.cs"))
props.write(out / "Linked.props")
