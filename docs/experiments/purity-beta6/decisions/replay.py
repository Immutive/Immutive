"""Run from the pinned StateMachines experiment with SDK 10 and its local alpha.2."""
from hashlib import sha256
import json
import os
from pathlib import Path
import re
import subprocess
import sys
from tempfile import TemporaryDirectory
from zipfile import ZipFile

sys.path.insert(0, str(Path.cwd() / 'analysis/Static'))
from check import SAMPLE, compiler, NAME, projections, require

os.environ['DOTNET_CLI_UI_LANGUAGE'] = 'en-US'
package, companion = map(Path, sys.argv[1:])
source = SAMPLE.read_text()
models = (Path("src") / NAME / "Decision.cs").read_text().split("/// <summary>The result of evaluating a local transition.")[0]
require(models.count("public readonly struct") == 2, "Missing decision models")
clock = re.sub(r"\bDecide\([^()]*\)\s*\{", lambda m: m[0] +
               "\n        if (Environment.TickCount == 0) return default;", source)
array = re.sub(r"(record struct (?:Order|Station|Totals|Catalog)\([^)]*)\);",
               r"\1, byte[]? Buffer = null);", source)
hidden = models.replace("=> (Change, Effect) = (change, effect);",
                        "{ _ = Environment.TickCount; (Change, Effect) = (change, effect); }")
require(clock.count("TickCount") == array.count("Buffer") == 4 and models != hidden, "Bad controls")
small = """using Immutive.StateMachines;
internal static class Extra {
    public static Decision<int, string> Decide() => default;
}
"""
mutable = small.replace("string", "Holder") + "internal sealed class Holder { public int X { get; set; } }"
strict = "is_global = true\ndotnet_diagnostic.PURE002.severity = error\ndotnet_diagnostic.PURE005.severity = error\n"
_, csc = compiler()
with TemporaryDirectory() as directory:
    work = Path(directory)
    with ZipFile(package) as archive:
        (work / "Immutive.Purity.Analyzers.dll").write_bytes(archive.read("analyzers/dotnet/cs/Immutive.Purity.Analyzers.dll"))
    (work / "Immutive.Immutability.Analyzers.dll").write_bytes(companion.read_bytes())
    with ZipFile(f"packages/{NAME}.0.1.0-alpha.2.nupkg") as archive:
        (work / "Immutive.StateMachines.dll").write_bytes(archive.read(f"lib/net10.0/{NAME}.dll"))
    (work / 'Strict.globalconfig').write_text(strict)
    for file in (package, companion, work / 'Immutive.StateMachines.dll'):
        print(file.name, sha256(file.read_bytes()).hexdigest(), flush=True)

    def run(name, code=source, definition=models, policy='method', throws=False):
        inputs = [*csc, "-target:library", "-out:Result.dll", "-analyzer:Immutive.Purity.Analyzers.dll", "Global.cs", "Rule.cs"]
        global_code = 'global using System;\n'
        if policy == 'assembly':
            global_code += '[assembly: Immutive.Immutability.ImmutableByDefault]\n[assembly: Immutive.Purity.PureByDefault]\n'
            inputs.append('-analyzer:Immutive.Immutability.Analyzers.dll')
        else:
            code = code.replace('    public static Decision<', '    [Immutive.Purity.Pure]\n    public static Decision<')
            require(code.count("Immutive.Purity.Pure") == code.count(" Decide(") > 0, "Missing methods")
        if definition is None:
            inputs.append('-r:Immutive.StateMachines.dll')
        else:
            (work / 'Decision.cs').write_text(definition)
            inputs.append("Decision.cs")
        if throws:
            inputs.append('-analyzerconfig:Strict.globalconfig')
        (work / 'Global.cs').write_text(global_code)
        (work / 'Rule.cs').write_text(code)
        result = subprocess.run(inputs, cwd=work, text=True, stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
        lines = result.stdout.splitlines()
        require(result.returncode == int(bool(lines)) and
                all(re.search(r'error (PURE00[1-5]|IMM001):', line) for line in lines), result.stdout)
        print(name, json.dumps(lines), flush=True)

    run("original", definition=None, policy="assembly")
    run("original-clock", clock, None, "assembly")
    run("tuple", projections(source)[0], None, "assembly")
    run("dll", definition=None)
    run("source")
    run("source-clock", clock)
    run("source-constructor", definition=hidden)
    run("source-array", array)
    run("source-reference", mutable)
    run("source-default", small)
    run("source-throws", throws=True)
