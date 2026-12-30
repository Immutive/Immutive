"""Run separately from the official unmodified package measurements."""
import argparse
from pathlib import Path
import shutil
import subprocess
import tempfile

here = Path(__file__).resolve().parent

def instrument(text, filename, prior):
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
        if prior:
            change('private IOperation? SourceBody(IMethodSymbol method) =>', '''private IOperation? SourceBody(IMethodSymbol method)
    {
        if (method.Name == "Add") Counts.Bindings++;
        return LookupBody(method);
    }
    private IOperation? LookupBody(IMethodSymbol method) =>''')
    if filename == 'Inputs.cs':
        change('if (!AutomaticProperty(property)) return false;', 'Counts.Scans++; if (!AutomaticProperty(property)) return false;')
    if filename == 'Contracts.cs' and not prior:
        change('var operation = model.GetOperation(syntax, token);', 'Counts.Bindings++; var operation = model.GetOperation(syntax, token);')
    return text

def run(repo, prior):
    with tempfile.TemporaryDirectory() as tmp:
        dest = Path(tmp)
        for file in ['Program.cs','Work.csproj']:
            shutil.copy2(here / file,dest)
        source = repo / 'products/Purity'
        shutil.copy2(source / 'global.json',dest)
        for file in (source / 'src/Immutive.Purity').glob('*.cs'):
            (dest/file.name).write_text(instrument(file.read_text(), file.name, prior))
        subprocess.run(['dotnet','build','-c','Release','-m:1','--disable-build-servers','-p:NuGetAudit=false'],
                       cwd=dest,check=True)
        data = subprocess.check_output(['dotnet','bin/Release/net11.0/Work.dll'],cwd=dest,text=True)
        (here / ('beta8.csv' if prior else 'beta9.csv')).write_text(data)

if __name__ == '__main__':
    p=argparse.ArgumentParser()
    p.add_argument('repo',type=Path)
    p.add_argument('--before',action='store_true')
    args=p.parse_args()
    run(args.repo.resolve(),args.before)
