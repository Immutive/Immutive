"""From the repository root, pass local package directories for 1.1.0 and 1.2.0."""
import hashlib
from pathlib import Path
import subprocess
import sys
import tempfile

root = Path(__file__).resolve().parents[3]
example = Path(__file__).with_name('Probe.cs').read_text()
models = []
for app, name in [('BusinessDataManagement', 'Allocation'), ('ConfigurationEditor', 'Budget')]:
    text = (root / 'examples' / app / 'Model.cs').read_text()
    start = text.index(f'public sealed partial record {name}\n')
    models.append(text[start:text.index('\n}', start) + 2])

with tempfile.TemporaryDirectory() as directory:
    for case in ('baseline', 'off', 'on', 'extra'):
        active = case in ('on', 'extra')
        version = '1.1.0' if case == 'baseline' else '1.2.0'
        app = Path(directory) / case
        app.mkdir()
        (app / 'Probe.csproj').write_text(f'''<Project Sdk="Microsoft.NET.Sdk">
<PropertyGroup>
  <OutputType>Exe</OutputType><TargetFramework>net10.0</TargetFramework>
  <ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable>
  <DefineConstants>{'RULES' if active else 'NONE'}</DefineConstants>
  <EmitCompilerGeneratedFiles>true</EmitCompilerGeneratedFiles>
  <RestorePackagesPath>{app}/obj/packages</RestorePackagesPath>
</PropertyGroup>
<ItemGroup><PackageReference Include="Immutive.Invariants" Version="[{version}]" /></ItemGroup>
</Project>''')
        source = example
        for model in models:
            if case == 'extra' and 'record Allocation' in model:
                model = model[:-1] + '''
    [Invariant(nameof(Quantity), Code = "CustomerLimit")]
    static bool Limit(int n) => n <= 20;
}'''
            source += '\n[GenerateInvariantFactory' + ('(GenerateRules = true)' if active else '') + ']\n' + model
        (app / 'Program.cs').write_text(source)
        feed = Path(sys.argv[1 if case == 'baseline' else 2]).resolve()
        subprocess.run(['dotnet', 'build', '-c', 'Release', '--disable-build-servers', '--source', feed, '-v:q'], cwd=app, check=True)
        dll = app / 'bin/Release/net10.0/Probe.dll'
        generated = b''.join(p.read_bytes() for p in sorted(app.rglob('*.Factory.g.cs')))
        assert generated
        if case == 'baseline':
            previous = generated
        if case == 'off':
            assert generated == previous
        print(case, 'consumer', dll.stat().st_size, 'generated', len(generated), hashlib.sha256(generated).hexdigest(), flush=True)
        subprocess.run(['dotnet', dll, case], cwd=app, check=True)
