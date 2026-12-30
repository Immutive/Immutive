"""Use the same entry probes on two additional runtime projects in the rc.3 checkout."""
from pathlib import Path
import sys

folder = Path(sys.argv[1])
src = Path(sys.argv[2]) / "tests/Field/Prevention.cs"
(folder / "Prevention.cs").write_text(src.read_text())
census = folder / "ProductCensus.cs"
text = census.read_text()
assert text.count("Distinct().Count() != 4") == 1
census.write_text(text.replace("Distinct().Count() != 4", "Distinct().Count() != 2"))
program = folder / "Program.cs"
text = program.read_text()
text = text[:text.index('    "StructuralView/src/Immutive.Invariants"')] + '''    "Optimize/src/Immutive.Optimize",
    "StateMachines/src/Immutive.StateMachines"
''' + text[text.index("})\n{\n    var folder = Path.Combine(repo.FullName"):]
needle = "nullableContextOptions: NullableContextOptions.Enable"
assert text.count(needle) == 1
text = text.replace(needle, needle + ', checkOverflow: label == "Immutive.StateMachines"')
program.write_text(text)
