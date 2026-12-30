"""Run in a fresh experiment folder. Only base/ is edited, up/ stays untouched."""
import os, sys, shutil, subprocess as sp, time, hashlib, re, csv
from pathlib import Path
lab=Path(__file__).resolve().parent
src=Path('base/src/Quartz')
file=Path('Impl/Calendar/HolidayCalendar.cs')
binary=Path('base/artifacts/bin/Quartz/release_net10.0')
product='Immutive.ValueCollections'
package=Path(os.environ['NUGET_PACKAGES'])/product.lower()/'1.1.1'
def run(args,log):
    with open(log,'w') as out:
        p=sp.run(args,stdout=out,stderr=sp.STDOUT)
    if p.returncode: print(Path(log).read_text()[-1700:]);p.check_returncode()

def apply(key):
    arm=key[0]
    s=(Path('up/src/Quartz')/file).read_text()
    project=Path('up/src/Quartz/Quartz.csproj').read_text()
    if arm!='R':
        s=s[:s.index('    // A sorted set')] + s[s.index('    /// <summary>'):]
        s=s[:s.index('    /// <summary>\n    /// The days excluded')] + s[s.index('    /// <summary>\n    /// Determine whether'):]
        for old,new in [
            ('dates = new SortedSet<DateOnly>(stored.Select(DateOnly.FromDateTime));',
             'foreach (DateTime date in stored) { AddExcludedDay(DateOnly.FromDateTime(date)); }'),
            ('dates.Select(', 'DaysExcluded.Select('), ('!dates.Contains(', '!IsDayExcluded('),
            ('clone.dates = new SortedSet<DateOnly>(dates);','CopyDatesTo(clone);'),
            ('dates.Count +','DaysExcluded.Count +'),('dates.SetEquals(other.dates)','DaysExcluded.SetEquals(other.DaysExcluded)')]:
            assert s.count(old)==1, old
            s=s.replace(old,new)
    if key!='R0':
        s='// Modified locally for Immutive #521.\n'+s.replace('sealed class HolidayCalendar','sealed partial class HolidayCalendar')
    if arm=='C':
        project=project.replace('</Project>','<ItemGroup><PackageReference Include="Immutive.ValueCollections" VersionOverride="1.1.1" /></ItemGroup></Project>')
    (src/file).write_text(s)
    (src/'Quartz.csproj').write_text(project)
    parts=src/'Study'
    if parts.exists():
        for f in parts.glob('*.cs'):f.unlink()
    parts.mkdir(exist_ok=True)
    if key!='R0':
        paths=list((lab/'submissions'/key).glob('*.cs'))
        assert paths,key
        for f in paths:shutil.copy(f,parts)
def build(key,full=False):
    a=key[0];stage=int(key[1])
    apply(key)
    out=Path('out')/(key+('-analysis' if full else ''))
    out.mkdir(parents=True)
    run(['dotnet','restore',str(src),'-p:NuGetAudit=false','-m:1','--source',str(Path('feed').resolve()),'--source',os.environ['NUGET_PACKAGES']],out/'restore.log')
    start=time.perf_counter()
    gen=(out/'generated').resolve()
    run(['dotnet','build',str(src),'--no-restore','--no-dependencies','-c','Release','-f','net10.0','-m:1',
         '-p:RunAnalyzers='+str(full),'-p:TreatWarningsAsErrors=false','-p:UseSharedCompilation=false',
         '-p:EmitCompilerGeneratedFiles=true','-p:CompilerGeneratedFilesOutputPath='+str(gen)],out/'build.log')
    elapsed=round(time.perf_counter()-start,3)
    files=list(gen.rglob('*.cs'))
    warnings={s for s in (out/'build.log').read_text().splitlines() if ': warning ' in s}
    dll=binary/'Quartz.dll'
    metrics=[out.name,elapsed,dll.stat().st_size,len(files),sum(f.stat().st_size for f in files),len(warnings),hashlib.sha256(dll.read_bytes()).hexdigest()]
    print(*metrics,flush=True)
    with open('build.csv','a') as f:csv.writer(f,lineterminator='\n').writerow(metrics)
    dest=out/'run'
    shutil.copytree('selected/bin/Release/net10.0',dest)
    shutil.copy(dll,dest)
    if a=='C':
        shutil.copy(package/'lib/net10.0'/f'{product}.dll',dest)
    flags=';'.join(f'S{i}' for i in range(1,stage+1))
    check=out/'checks'
    check.mkdir()
    (check/'Run.csproj').write_text(f"""<Project Sdk="Microsoft.NET.Sdk">
<PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0</TargetFramework>
<Nullable>enable</Nullable><ImplicitUsings>enable</ImplicitUsings><DefineConstants>{flags}</DefineConstants>
<NuGetAudit>false</NuGetAudit></PropertyGroup>
<ItemGroup><Reference Include="Quartz"><HintPath>../run/Quartz.dll</HintPath></Reference>
<Reference Include="Immutive.ValueCollections" Condition="Exists('../run/Immutive.ValueCollections.dll')"><HintPath>../run/Immutive.ValueCollections.dll</HintPath></Reference>
</ItemGroup></Project>""")
    shutil.copy(lab/'Checks.cs',check)
    (check/'Program.cs').write_text('return Checks.Run();')
    run(['dotnet','build',str(check),'-p:UseSharedCompilation=false','-c','Release','-m:1'],out/'driver.log')
    with (out/'checks.txt').open('w') as record:
        p=sp.run(['dotnet',str(check/'bin/Release/net10.0/Run.dll')],stdout=record,stderr=sp.STDOUT)
    lines=(out/'checks.txt').read_text().splitlines()
    print(key,'PASS',sum(s.startswith('PASS ') for s in lines),'failed',p.returncode,[s for s in lines if not s.startswith('PASS ')][:3],flush=True)
if __name__=='__main__':
    if not Path('build.csv').exists():Path('build.csv').write_text('stage,build_s,dll_B,gen_files,gen_B,warnings,dll_sha256\n')
    for k in sys.argv[1:]:build(k,os.getenv('FULL')=='1')
