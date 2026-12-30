"""Run separately from the official unmodified package measurements."""
import argparse
import csv
import itertools
from pathlib import Path
import shutil
import subprocess
import tempfile

here = Path(__file__).resolve().parent


def instrument(text, filename, isolate):
    def change(old, new):
        nonlocal text
        if text.count(old) != 1:
            raise ValueError((filename, old))
        text = text.replace(old, new)

    if filename == 'Inspection.cs':
        change('method = method.PartialImplementationPart ?? method;', '''
        if (method.Name == "Add") Counts.Checks++;
        method = method.PartialImplementationPart ?? method;''')
        old = 'private static string MemberName(IMethodSymbol method) => method.ContainingType.Name + "." +'
        change(old, '''private static string MemberName(IMethodSymbol method)
        {
            Counts.Labels++;
            return Label(method);
        }
        private static string Label(IMethodSymbol method) => method.ContainingType.Name + "." +''')
        change('int start = children.Count;', 'int start = children.Count; if (owner.Name == "Add") Counts.Bindings++;')
        if isolate:
            change('contracts.ScalarHelper is { } proof', 'Counts.HelperHits && contracts.ScalarHelper is { } proof')
    if filename == 'Inputs.cs':
        change('foreach (var member in row.GetMembers())', 'Counts.Scans++; foreach (var member in row.GetMembers())')
        if isolate:
            change('contracts.ScalarStorage is { } proof', 'Counts.StorageHits && contracts.ScalarStorage is { } proof')
    return text


def ablate(dest, command):
    # Change only the two hit paths. Keep writes, eligibility checks and other caches.
    results = []
    for helper, storage in itertools.product((0, 1), repeat=2):
        flags = ([] if helper else ['--no-helper']) + ([] if storage else ['--no-storage'])
        data = subprocess.check_output(command + flags, cwd=dest, text=True)
        if helper and storage and data != (here / 'candidate.csv').read_text():
            raise ValueError('Both hits enabled must match the independent candidate run')
        rows = list(csv.DictReader(data.splitlines()))
        if len(rows) != 6:
            raise ValueError('Missing input cases')
        for row in rows:
            callers = int(row['callers'])
            visits = 1 if helper and row['edit'] != 'clock' else callers
            scans = 1 if storage else callers
            if int(row['bodyVisits']) != visits or int(row['rowScans']) != scans:
                raise ValueError((helper, storage, row))
            results.append(dict(helperHits=helper, storageHits=storage, **row))
    with (here / 'ablation.csv').open('w', newline='') as out:
        writer = csv.DictWriter(out, fieldnames=results[0].keys(), lineterminator='\n')
        writer.writeheader()
        writer.writerows(results)


def run(repo, prior, isolate):
    with tempfile.TemporaryDirectory() as tmp:
        dest = Path(tmp)
        for file in ['Program.cs', 'Work.csproj']:
            shutil.copy2(here / file, dest)
        source = repo / 'products/Purity'
        shutil.copy2(source / 'global.json', dest)
        for file in (source / 'src/Immutive.Purity').glob('*.cs'):
            (dest / file.name).write_text(instrument(file.read_text(), file.name, isolate))
        subprocess.run(['dotnet', 'build', '-c', 'Release', '-m:1', '--disable-build-servers', '-p:NuGetAudit=false'],
                       cwd=dest, check=True)
        command = ['dotnet', 'bin/Release/net11.0/Work.dll']
        if isolate:
            ablate(dest, command)
        else:
            data = subprocess.check_output(command, cwd=dest, text=True)
            (here / ('beta9.csv' if prior else 'candidate.csv')).write_text(data)


if __name__ == '__main__':
    parser = argparse.ArgumentParser()
    parser.add_argument('repo', type=Path)
    mode = parser.add_mutually_exclusive_group()
    mode.add_argument('--before', action='store_true')
    mode.add_argument('--isolate', action='store_true')
    args = parser.parse_args()
    run(args.repo.resolve(), args.before, args.isolate)
