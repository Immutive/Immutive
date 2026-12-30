"""Inject visit counts into temporary source, never the release DLL."""
from pathlib import Path
import argparse
import json
import os
import re
import shutil
import subprocess
import tempfile
import sys

here = Path(__file__).resolve().parent

def scoped(src, filename, extra=None):
    slots = {
        'Analyze': 0, 'Check': 1, 'SourceBody': 2, 'Row': 3, 'StoredProperty': 5,
        'AutomaticProperty': 6, 'TrySequence': 7, 'InterceptedQuery': 8,
        'SingleRead': 9, 'CheckProjectReference': 10, 'VisitLambda': 11,
        'RequireInitialized': 12, 'Model': 13, 'Declared': 20, 'CapturedInput': 22,
        'Member': 24, 'Input': 25,
    }
    if extra:
        slots.update(extra)
    if filename == "Contracts.cs":
        slots.update(Check=21, Model=26)
    # Replace expression-bodied methods before injecting the measurement.
    for name, slot in slots.items():
        pat = r'^(    (?:public|private|internal) (?:static )?[\w?]+ ' + name + r'\([^)]*\))\s*=>\s*([^;]*);'
        src = re.sub(pat, r'\1\n    {\n        return \2;\n    }', src, flags=re.M)
        pat = r'^(    (?:public|private|internal) (?:static )?[\w?]+ ' + name + r'\([^)]*\)\s*\{)'
        src = re.sub(pat, r'\1\n        using var measurement = new Count(' + str(slot) + ');', src, flags=re.M)
    for needle, slot in [
        ('foreach (var member in row.GetMembers())', 4),
        ('var model = compilation.GetSemanticModel(tree);', 14),
        ('Inspect(model.GetDeclaredSymbol(method, token), method.Identifier);', 15),
        ('var check = StartInspection();', 16),
        ('var binding = new ProjectBinding(source, marker);', 23)]:
        src = src.replace(needle, 'Count.Hit(' + str(slot) + '); ' + needle)
    src = src.replace('method = method.PartialImplementationPart ?? method;',
        'if (depth > 0) Count.Hit(17); if (method.Name == "Change") Count.Hit(18); method = method.PartialImplementationPart ?? method;')
    src = src.replace('int level = depth + children.Count - start;',
        'Count.Hit(19); int level = depth + children.Count - start;')
    return src


def build(root, product, version, instrument=scoped, counter=here / "Count.cs"):
    sdks = Path(os.environ['DOTNET_ROOT'])
    sdk = sdks / 'sdk' / version
    roslyn = sdk / 'Roslyn/bincore'
    pack = max((sdks / 'packs/Microsoft.NETCore.App.Ref').glob('10.0.*'), key=lambda p: int(p.name.split('.')[-1]))
    common = ['dotnet', roslyn / 'csc.dll', '-langversion:14', '-nologo', '-nullable:enable', '-noconfig', '-nostdlib+', '-optimize+',
            *(f'-reference:{r}' for r in sorted((pack / 'ref/net10.0').glob('*.dll'))),
            *(f'-reference:{roslyn / (r + ".dll")}' for r in ['Microsoft.CodeAnalysis', 'Microsoft.CodeAnalysis.CSharp'])]
    for r in ['Microsoft.CodeAnalysis', 'Microsoft.CodeAnalysis.CSharp']:
        shutil.copy2(roslyn / (r + '.dll'), root)
    dll = 'Immutive.Purity.Analyzers.dll'
    for path in sorted((product / 'src/Immutive.Purity').glob('*.cs')):
        (root / path.name).write_text(instrument(path.read_text(), path.name))
    subprocess.run([*common, '-target:library', '-out:' + dll, *sorted(root.glob('*.cs')), counter], cwd=root, check=True)
    return common, dll


def edges(root, common, dll):
    subprocess.run([*common, '-target:exe', '-out:Edges.dll', here / 'Edges.cs'], cwd=root, check=True)
    (root / 'Edges.runtimeconfig.json').write_text(json.dumps({'runtimeOptions': {'tfm': 'net10.0', 'framework': {'name': 'Microsoft.NETCore.App', 'version': '10.0.0'}}}))
    return json.loads(subprocess.check_output(['dotnet', 'Edges.dll', dll], cwd=root))


def edit(root, suite, common, dll):
    main = (here.parent / suite / 'Program.cs').read_text()
    main = 'global using System;global using System.IO;global using System.Linq;global using System.Threading;global using System.Threading.Tasks;global using System.Collections.Generic;\n' + main
    main = main.replace('var analyzers =', '''var reading = (Func<string>)library.GetType("Immutive.Purity.Count")!.GetMethod("Read")!.CreateDelegate(typeof(Func<string>));
var analyzers =''')
    main = main.replace('var live = await', 'reading(); var live = await').replace('var build = await', 'var selection = reading(); var build = await')
    main = main.replace('diagnostics = build.Length, proof', 'diagnostics = build.Length, proof, selection, complete=reading()')
    # Keep one clock edit and one restoration following the two warm-ups.
    main = main.replace('for (int i = 0; i < 3; ++i)', 'for (int i = 0; i < 1; ++i)')
    (root / 'Main.cs').write_text(main)
    subprocess.run([*common, '-target:exe', '-out:Main.dll', 'Main.cs'], cwd=root, check=True)
    (root / 'Main.runtimeconfig.json').write_text(json.dumps({'runtimeOptions': {'tfm': 'net10.0', 'framework': {'name': 'Microsoft.NETCore.App', 'version': '10.0.0'}}}))
    result = json.loads(subprocess.check_output(['dotnet', 'Main.dll', str(root / 'inputs'), dll, 'True', 'False'], cwd=root))
    for sample in [result['initial'], *result['edits']]:
        for k in ('complete', 'selection'):
            sample[k] = {t.split('=')[0]: [int(v) for v in t.split('=')[1].split(':')] for t in sample[k].split()}
    return result


def inputs(root, perf):
    folder = root / 'inputs'
    folder.mkdir()
    for i in range(128):
        (folder / f"Order{i}.cs").write_text(perf.METHOD.replace('INDEX', str(i)))
    (folder / 'Selection.cs').write_text('[assembly: Immutive.Purity.PureByDefault]')
    (folder / 'Line.cs').write_text('public readonly record struct Line(int Quantity);')
    (folder / 'Adjuster.cs').write_text(perf.HELPER)


if __name__ == '__main__':
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("product", type=Path)
    p.add_argument("output", type=Path)
    args = p.parse_args()
    product = args.product.resolve()
    sys.path.insert(0, str(product))
    from eng import performance as perf
    os.environ.update(DOTNET_PROCESSOR_COUNT="2")
    with tempfile.TemporaryDirectory() as d:
        root = Path(d)
        common, dll = build(root, product, "10.0.405")
        checks = edges(root, common, dll)
        inputs(root, perf)
        results = {suite: edit(root, suite, common, dll) for suite in ['single', 'projects']}
        results["edges"] = checks
        args.output.write_text(json.dumps(results, indent=2) + '\n')
