"""Run with python3 docs/experiments/538-checking/compare.py and the .NET 10 SDK.

Before.cs.txt preserves the original Verification/Program.cs from 3c81ce36.
Run both sets of assertions on the same working-tree checker to isolate the
effect of changing the requirements. No product build outputs are written.
"""

from pathlib import Path
from shutil import copyfile
from subprocess import run
from tempfile import TemporaryDirectory


here = Path(__file__).resolve().parent
product = here.parents[2] / "products/StateMachines"


def wrap(sample, name):
    # Inject the table as Decide, skip unrelated reservations and logging, and
    # collect all original Require calls. Exceptions from the checker still fail.
    source = sample.read_text(encoding="utf-8")
    imports, body = source.split("\n\n", 1)
    checks, implementation = body.split("Booking.Run();")
    _, helpers = implementation.split("\n};", 1)
    helpers, tail = helpers.split("static void Require(")
    _, enums = tail.split("\n\n", 1)
    checks = "\n".join(line for line in checks.splitlines() if not line.startswith("Console.WriteLine("))
    return enums, f"""{imports}
static class {name}
{{
    public static bool Passes(Func<Phase, Command, Decision<Phase>> Decide)
    {{
        bool passed = true;
        void Require(bool condition) => passed &= condition;
        {checks}
        {helpers}
        return passed;
    }}
}}
"""


with TemporaryDirectory() as directory:
    work = Path(directory)
    old_types, before = wrap(here / "Before.cs.txt", "Before")
    types, after = wrap(product / "samples/Verification/Program.cs", "After")
    if types != old_types:
        raise ValueError("Both samples must use the same Phase and Command declarations")
    (work / "Before.cs").write_text(before, encoding="utf-8")
    (work / "After.cs").write_text(after, encoding="utf-8")
    (work / "Types.cs").write_text(types, encoding="utf-8")
    copyfile(here / "Compare.cs", work / "Compare.cs")
    for source in (product / "src/Immutive.StateMachines").glob("*.cs"):
        copyfile(source, work / source.name)
    copyfile(product / "Directory.Build.props", work / "Directory.Build.props")
    (work / "Compare.csproj").write_text(
        '<Project Sdk="Microsoft.NET.Sdk">\n'
        '  <PropertyGroup><OutputType>Exe</OutputType></PropertyGroup>\n'
        '</Project>\n', encoding="utf-8")
    run(["dotnet", "run", "--configuration", "Release"], cwd=work, check=True)
