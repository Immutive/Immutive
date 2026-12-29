"""Compile the report's DX example against the main package, including its proposed code change."""
from pathlib import Path
import re,sys,subprocess,tempfile
src=Path(__file__).resolve().parents[1]/'REPORT.md'
snippet,=re.findall(r'```csharp\n(.*?)```',src.read_text(),flags=re.S)
feed=Path(sys.argv[1]).resolve()
for op,expect in [('<=',True),('<',False)]:
    with tempfile.TemporaryDirectory() as folder:
        d=Path(folder)
        (d/'Slots.csproj').write_text('''<Project Sdk="Microsoft.NET.Sdk">
<PropertyGroup><TargetFramework>net11.0</TargetFramework><OutputType>Exe</OutputType></PropertyGroup>
<ItemGroup><PackageReference Include="Immutive.Invariants" Version="[1.0.0]" /></ItemGroup></Project>''')
        (d/'Slots.cs').write_text(snippet.replace('allocated <= capacity','allocated '+op+' capacity'))
        (d/'Program.cs').write_text('''var ok = Slots.TryCreate(1, 1, out _, out var errors);
System.Console.WriteLine(ok ? "Accepted" : errors[0].Code);''')
        subprocess.run(['dotnet','build','-c','Release','-m:1','-p:RestoreSources='+str(feed),
            '-p:RestorePackagesPath='+str(d/'feed'),'-p:UseSharedCompilation=false','-p:NuGetAudit=false'],
            cwd=d, check=True, stdout=sys.stderr)
        text=subprocess.check_output(['dotnet','bin/Release/net11.0/Slots.dll'],cwd=d,text=True).strip()
        if text!=('Accepted' if expect else 'Total'): raise RuntimeError(text)
        print('Fits',op,'(1,1)',text)
