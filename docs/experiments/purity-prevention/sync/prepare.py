"""Check only the core project whose sources changed when integrating main."""
from pathlib import Path
import sys

folder = Path(sys.argv[1])
src = Path(sys.argv[2]) / "tests/Field/Prevention.cs"
(folder / "Prevention.cs").write_text(src.read_text())
census = folder / "ProductCensus.cs"
text = census.read_text()
assert text.count("Distinct().Count() != 4") == 1
census.write_text(text.replace("Distinct().Count() != 4", "Distinct().Count() != 1"))
program = folder / "Program.cs"
text = program.read_text()
text = text[:text.index('    "StructuralView/src/Immutive.Invariants"')] + '''    "StructuralView/src/Immutive.Invariants"
''' + text[text.index("})\n{\n    var folder = Path.Combine(repo.FullName"):]
program.write_text(text)
