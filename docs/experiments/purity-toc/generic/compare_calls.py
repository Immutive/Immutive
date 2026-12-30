"""Run the same consumer against both local packages. Keep all control failures."""
from pathlib import Path
import subprocess
import json
import sys
from tempfile import TemporaryDirectory
from shutil import copyfile

cases=[
    ('stored','Pick(true, saved, v => v, _ => Environment.TickCount)','PURE001','clean'),
    ('live','Pick(false, saved, v => v, _ => Environment.TickCount)','PURE001','PURE001'),
    ('runtime','Pick(saved > 0, saved, v => v, _ => Environment.TickCount)','PURE001','PURE001'),
    ('eager','Pick(true, Environment.TickCount, v => v, _ => 0)','PURE001','PURE001'),
    ('risk','Pick(true, saved, v => 100 / v, _ => 0)','PURE002','PURE002'),
    ('pair','Pick(true, saved, v => v, _ => Environment.TickCount) + Pick(false, saved, v => v, _ => Environment.TickCount)','PURE001','PURE001'),
    ('relay','Forward(true, saved, v => v, _ => Environment.TickCount)','PURE001','clean'),
    ('relay_runtime','Forward(saved > 0, saved, v => v, _ => Environment.TickCount)','PURE001','PURE001'),
    ('guard','IfNeeded(false, saved, _ => Environment.TickCount)','PURE001','clean'),
    ('shortcircuit','Check(false, saved, _ => Environment.TickCount == 0) ? 1 : 0','PURE001','clean'),
    ('both_pure','Pick(saved > 0, saved, v => v, _ => 0)','clean','clean'),
    ('live_named','Pick(live: _ => Environment.TickCount, input: saved, recorded: false, stored: v => v)','PURE001','PURE001')]
source="""using Immutive.Purity;
using System;
public static class Calls
{
    static T Pick<T>(bool recorded, T input, Func<T,T> stored, Func<T,T> live) =>
        recorded ? stored(input) : live(input);
    static T Forward<T>(bool stored, T input, Func<T,T> a, Func<T,T> b) => Pick(stored, input, a, b);
    static T IfNeeded<T>(bool enabled, T input, Func<T,T> run)
    {
        if (!enabled) return input;
        return run(input);
    }
    static bool Check<T>(bool enabled, T input, Func<T,bool> run) => enabled && run(input);
"""
first=source.count('\n')+1
for name,expr,*_ in cases:
    source+=f'    [Pure] public static int {name}(int saved) => {expr};\n'
source+='}\n'

def test(number,package):
    version='1.0.0-rc.'+str(number)
    assert package.name=='Immutive.Purity.'+version+'.nupkg'
    with TemporaryDirectory() as scratch:
        p=Path(scratch)
        (p/'feed').mkdir()
        copyfile(package,p/'feed'/package.name)
        (p/'global.json').write_text('{"sdk":{"version":"10.0.405","rollForward":"disable"}}')
        (p/'Consumer.cs').write_text(source)
        (p/'Consumer.csproj').write_text(f"""<Project Sdk="Microsoft.NET.Sdk">
    <PropertyGroup>
        <TargetFramework>net10.0</TargetFramework>
        <NuGetAudit>false</NuGetAudit>
        <RestorePackagesPath>$(MSBuildThisFileDirectory)packages</RestorePackagesPath>
        <RestoreSources>$(MSBuildThisFileDirectory)feed</RestoreSources>
        <ErrorLog>obj/result.sarif,version=2.1</ErrorLog>
        <EnableNETAnalyzers>false</EnableNETAnalyzers>
    </PropertyGroup>
    <ItemGroup><PackageReference Include="Immutive.Purity" Version="{version}" PrivateAssets="all" /></ItemGroup>
</Project>""")
        result=subprocess.run(['dotnet','build','-c','Release','--disable-build-servers','-m:1'],cwd=p,capture_output=True,text=True)
        if not (p/'obj/result.sarif').exists():raise ValueError(result.stdout)
        report=json.loads((p/'obj/result.sarif').read_bytes())
        by_line={}
        for row in report['runs'][0]['results']:
            if not row['ruleId'].startswith('PURE'):
                if row['level'] in ('warning','error'):raise ValueError(row)
                continue
            line=row['locations'][0]['physicalLocation']['region']['startLine']
            assert first<=line<first+len(cases) and line not in by_line
            by_line[line]=row['ruleId']
        observed=[by_line.get(first+i,'clean') for i in range(len(cases))]
        print(version,observed,flush=True)
        assert observed==[c[1+number] for c in cases]
        return observed

if __name__=='__main__':
    before,after=[test(i,Path(sys.argv[i]).resolve()) for i in (1,2)]
    for (name,_,*rest),b,a in zip(cases,before,after):print(name,b,a)
