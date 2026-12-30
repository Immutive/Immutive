"""Keep the consumer fixed while varying only a separately compiled business rule."""
from pathlib import Path
from tempfile import TemporaryDirectory
from time import perf_counter
import json, os, shutil, subprocess, zipfile

def require(condition, target):
    if not condition:
        raise RuntimeError(f"Check failed: {target}")


here = Path(__file__).resolve().parent
checker = '314d5be5dc9819540fcd2849766feab0342c1071a6e4d72c3018cd8e323993eb'
tools = '42ef34e5a4caf1c2b4b74e6e91c70bea17aec1d7e58f0ac8fde9ca67d34353ea'
with TemporaryDirectory() as tmp:
    root = Path(tmp)
    def extract(sha, *paths):
        file = root / 'source.zip'
        subprocess.run(['git','archive',sha,'-o',file,'--',*paths],cwd=here.parents[3],check=True)
        with zipfile.ZipFile(file) as archive:
            archive.extractall(root)
    extract(checker,'products/Purity/tools/CheckBody','products/Purity/Directory.Build.props','products/Purity/global.json')
    extract(tools,'products/StructuralView/src','products/StructuralView/Directory.Build.props','products/StructuralView/LICENSE','products/StructuralView/tests/InvariantsContracts/DiagnosticChecks.cs')
    def run(*args,expected=0):
        p = subprocess.run(['dotnet',*args],cwd=root,text=True,capture_output=True,
                           env=dict(os.environ,NuGetAudit='false',DOTNET_NOLOGO='1'))
        if p.returncode!=expected: raise RuntimeError(p.stdout+p.stderr)
        return p.stdout.strip()
    shutil.copy(root/'products/Purity/global.json',root)
    print('SDK',run('--version'),flush=True)
    sv=root/'products/StructuralView'
    clock=perf_counter()
    run('build','products/Purity/tools/CheckBody','-m:1','-c','Release','-o','check')
    run('pack',sv/'src/Immutive.Invariants','-m:1','-c','Release','-o',root/'feed','-p:PackageVersion=1.0.0')
    with zipfile.ZipFile(root/'feed/Immutive.Invariants.1.0.0.nupkg') as z:
        tool=z.extract('tools/CompareInvariants.cs.txt',root)
    for directory,refs in [('Policy',''),('App','<ItemGroup><ProjectReference Include="../Policy/Policy.csproj"/><PackageReference Include="Immutive.Invariants" Version="[1.0.0]"/></ItemGroup>')]:
        (root/directory).mkdir()
        (root/directory/(directory+'.csproj')).write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><Nullable>enable</Nullable><CopyLocalLockFileAssemblies>true</CopyLocalLockFileAssemblies><ImplicitUsings>enable</ImplicitUsings></PropertyGroup>'+refs+'</Project>')
    source=(sv/'tests/InvariantsContracts/DiagnosticChecks.cs').read_text()
    require(source.count('left <= right;')==1, "rule source")
    (root/'App/Model.cs').write_text(source.replace('left <= right;', 'left <= Policy.Bound(right);'))
    rule=root/'Policy/Rule.cs'
    def edit(code):
        rule.write_text('public static class Policy { public static int Bound(int x) => '+code+'; }')
    edit('x')
    run('restore','App','--source',root/'feed','--packages',root/'cache')
    run('build','App','--no-restore','-m:1','-c','Release','-o','first')
    print('build seconds',round(perf_counter()-clock,3),flush=True)
    def inspect(where,digest=None,expected=0):
        result=json.loads(run('check/CheckBody.dll',where+'/Policy.dll','Policy','Bound',*([digest] if digest else []),expected=expected))
        print(where,result['result'],flush=True)
        return result
    original=inspect('first')
    require(original['result']=='within-subset', "original")
    require(inspect('first',original['sha256'])['result']=='within-subset', "baseline")
    for where,expr in [('new','x - 1'),('unknown','System.DateTime.UtcNow.Year')]:
        edit(expr)
        shutil.copytree(root/'first',root/where)
        run('build','Policy','--no-restore','-m:1','-c','Release','-o',where)
        require((root/where/'App.dll').read_bytes()==(root/'first/App.dll').read_bytes(), "application bytes")
        require(inspect(where,original['sha256'],1)['result']=='digest-mismatch', "expired digest")
        require(inspect(where,expected=int(where=='unknown'))['result']==('body' if where=='unknown' else 'within-subset'), "replacement")
    output=run('run','--file',tool,'--','first/App.dll','new/App.dll','Limits',expected=1)
    require('identical bytes' in output and 'Newly rejected: Limits(Left = 1, Right = 1)' in output, "observed rejection")
    print(output)
