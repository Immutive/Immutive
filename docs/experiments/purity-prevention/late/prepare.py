"""Usage: python3 prepare.py <rc.3 products/Purity> <Field build output> <empty dir>."""
from pathlib import Path
import re
import shutil
import sys

product, binaries, dst = (Path(p).resolve() for p in sys.argv[1:])
field = product / "tests/Field"
dst.mkdir(parents=True, exist_ok=False)
for name in field.glob("*.cs"):
    shutil.copyfile(name, dst / name.name)
csproj = (field / "Field.csproj").read_text()
csproj = csproj.replace("<OutputType>", "<ImplicitUsings>enable</ImplicitUsings>\n    <Nullable>enable</Nullable>\n    <OutputType>")
csproj = re.sub(r'<Compile Include="([^"]+)"',
                lambda m: f'<Compile Include="{(field / m[1]).resolve()}"', csproj)
asm = binaries / "Immutive.Purity.Analyzers.dll"
assert asm.is_file()
csproj = re.sub(r'<ProjectReference [^>]+/>', f'<Reference Include="{asm.stem}" HintPath="{asm}" />', csproj)
(dst / "Field.csproj").write_text(csproj)
src = (field / 'Prevention.cs').read_text()
start, stop = src.index('        ("clock"'), src.index('    ];')
src = src[:start] + '''        ("late-output", "global::System.Console.WriteLine(1)", "global::System.Console.WriteLine(1);"),
        ("late-clock", "global::System.Environment.TickCount",
            "if (global::System.Environment.TickCount == 0) throw new global::System.InvalidOperationException();")
''' + src[stop:]
changes = {
    "        var helper =": """        methods = methods.Where(m => m.Body is { Statements.Count: >= 2 } body &&
            body.Statements.Last() is ReturnStatementSyntax last &&
            clean.GetSemanticModel(m.SyntaxTree).AnalyzeControlFlow(last) is
                { Succeeded: true, StartPointIsReachable: true }).ToArray();
        if (methods.Length == 0) return;
        var helper =""",
    "Insert(0,": "Insert(body.Statements.Count - 1,",
    "Statements[0]": "Statements[^2]"
}
for a, b in changes.items():
    assert src.count(a) == 1
    src = src.replace(a, b)
(dst / "Prevention.cs").write_text(src)
