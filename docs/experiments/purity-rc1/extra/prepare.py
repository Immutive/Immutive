"""Create a temporary Field runner restricted to two additional runtime projects."""
from pathlib import Path
from shutil import copyfile
from sys import argv

if len(argv) < 3 or argv[3:] not in ([], ["--checked"]):
    raise SystemExit("prepare.py <repo> <empty runner directory> [--checked]")

source = Path(argv[1]) / "products/Purity/tests/Field"
target = Path(argv[2])
target.mkdir(parents=True, exist_ok=False)
copyfile(source / "ProjectSources.cs", target / "ProjectSources.cs")
copyfile(source / "ExplainOptions.cs", target / "ExplainOptions.cs")
census = (source / "ProductCensus.cs").read_text()
assert census.count("Distinct().Count() != 4") == 1
(target / "ProductCensus.cs").write_text(census.replace("Distinct().Count() != 4", "Distinct().Count() != 2"))
project = (source / "Field.csproj").read_text().replace("<OutputType>", """<ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <OutputType>""")
(target / "Field.csproj").write_text("".join(line for line in project.splitlines(True)
    if not line.strip().startswith(("<Compile ", "<ProjectReference "))))
program = (source / "Program.cs").read_text()

def replace(start, end, replacement=""):
    global program
    a = program.index(start)
    b = program.index(end, a)
    program = program[:a] + replacement + program[b:]

# Leave the original package loader, compilation, diagnostic mapping and injected controls intact.
replace("using Immutive.Purity;", "using Microsoft.CodeAnalysis;")
replace("ExternalBody.Check();", "ProjectSources.Check();")
replace('    "StructuralView/src/Immutive.Invariants"', "})", '''    "Optimize/src/Immutive.Optimize",
    "StateMachines/src/Immutive.StateMachines"
''')
replace('project == "StructuralView/src/StructuralView"', "[markers], report);")
replace("// The separate sample cohort", "report?.Write", '''if (hits.Values.Any(n => n != covered))
    throw new InvalidOperationException("Probe count mismatch.");
''')
replace('    if (label == "Immutive.Immutability")', '    Console.WriteLine($"{label} methods=')
replace("    if (command.Length == 0)", "    if (command is not")
program = program[:program.index("static ISourceGenerator JsonGenerator()")]

# For a separate sensitivity run, apply the overflow default in StateMachines/Directory.Build.props.
if argv[3:] == ["--checked"]:
    needle = "nullableContextOptions: NullableContextOptions.Enable"
    assert program.count(needle) == 1
    program = program.replace(needle, needle + ', checkOverflow: label == "Immutive.StateMachines"')
(target / "Program.cs").write_text(program)
