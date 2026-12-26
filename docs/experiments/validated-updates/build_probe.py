"""Same DeliveryPlan source and Move operation. Run after the Release comparison build."""
from pathlib import Path
import csv
import subprocess
import sys
import tempfile
import time

here = Path(__file__).resolve().parent
sv = here.parents[2] / 'products/StructuralView'
libs = here / 'Run/bin/Release/net10.0'
manual = (here / 'Run/Delivery.cs').read_text()
adapter = '    internal static DeliveryPlan? '
common = 'using Factories;\nnamespace P4a;\ninternal static class Plan {\n'
cases = {
    'base': '', 'off': '',
    'A': (here / 'A/Adapter.cs').read_text().split('    internal static void Verify()')[0] + '}\n',
    'B': (here / 'B/Adapter.cs').read_text().split('    internal static void Verify()')[0] + '}\n',
    'C': common + adapter + 'Move(' + manual.split(adapter+'Manual(')[1].split(adapter+'Editing(')[0] + '}\n',
    'D': manual.split(adapter+'Move(')[0] + adapter + 'Move(' + manual.split(adapter+'Editing(')[1]
}

def run(path, *args):
    start = time.perf_counter()
    subprocess.run(['dotnet', *args], cwd=path, check=True, stdout=sys.stderr)
    return round(1000 * (time.perf_counter()-start), 1)

def prepare(root, case, source):
    folder = root / case
    folder.mkdir()
    refs = [libs / 'Immutive.Invariants.dll']
    analyzers = [sv / 'src/Immutive.Invariants.Generator/bin/Release/netstandard2.0/Immutive.Invariants.Generator.dll']
    if case in ('off','A'):
        analyzers = [here / 'AGenerator/bin/Release/netstandard2.0/AGenerator.dll']
    if case == 'B':
        analyzers.append(here / 'BGenerator/bin/Release/netstandard2.0/BGenerator.dll')
    if case == 'D':
        refs.extend(sorted(libs.glob('Immutive.StructuralView*.dll')))
        analyzers.append(sv / 'src/StructuralView.Generator/bin/Release/netstandard2.0/Immutive.StructuralView.Generator.dll')
    for dependency in refs + analyzers:
        if not dependency.is_file():
            raise FileNotFoundError(dependency)
    items = [f'<Reference Include="{p}" />' for p in refs] + [f'<Analyzer Include="{p}" />' for p in analyzers]
    (folder / 'Consumer.csproj').write_text('<Project Sdk="Microsoft.NET.Sdk"><ItemGroup>' +
        ''.join(items) + '</ItemGroup></Project>')
    (folder / 'Shipping.cs').write_bytes((sv / 'website/invariants/Program.cs').read_bytes())
    (folder / 'Move.cs').write_text(source)
    (folder / 'Other.cs').write_text('internal class Other {}')
    run(folder, 'restore', '--disable-build-servers', '-p:NuGetAudit=false', '-m:1')

def main():
    dest = here / 'obj'
    dest.mkdir(exist_ok=True)
    with tempfile.TemporaryDirectory(dir=dest) as name:
        root = Path(name)
        for case, source in cases.items():
            prepare(root, case, source)
        writer = csv.writer(sys.stdout, lineterminator='\n')
        writer.writerow(['case','round','clean_ms','edit_ms','generated_cs_B','dll_B','adapter_lines'])
        for turn in range(4):
            order = list(cases)
            if turn % 2:
                order.reverse()
            for case in order:
                folder = root/case
                args = ['build', '--no-restore', '--disable-build-servers', '-m:1', '-c', 'Release']
                clean = run(folder, *args, '-t:Rebuild')
                dll = folder / 'bin/Release/net10.0/Consumer.dll'
                initial = dll.read_bytes()
                (folder / 'Other.cs').write_text('internal class Other { public int Value => '+str(turn)+'; }')
                edit = run(folder, *args)
                if dll.read_bytes() == initial:
                    raise RuntimeError('Edited source was not compiled')
                files = list((folder / 'obj/Release/net10.0/generated').rglob('*.cs'))
                if len(files) < 3:
                    raise RuntimeError('Missing factories')
                if turn:
                    writer.writerow([case,turn,clean,edit,sum(f.stat().st_size for f in files),
                                     dll.stat().st_size,len(cases[case].strip().splitlines())])
                    sys.stdout.flush()

if __name__ == '__main__':
    main()
