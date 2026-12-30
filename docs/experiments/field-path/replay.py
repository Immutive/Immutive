"""Replay all ConfigurationEditor cases in one process to compare initial and repeated batches."""
import csv
from itertools import permutations
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import zipfile

scaling = sys.argv[4:5] == ['--scale']
source, base, candidate = (Path(p).resolve() for p in sys.argv[1:4])
batches, operations = (8, 4) if scaling else (4, 9)
if not scaling and sys.argv[4:] not in ([], ['--collect']):
    raise ValueError('Expected [--collect]')
if len(os.sched_getaffinity(0)) not in (1, 2):
    raise ValueError("Pin one or two CPUs")
with tempfile.TemporaryDirectory() as folder:
    root = Path(folder)
    runner = root/'Runner'
    runner.mkdir()
    (runner/'Runner.csproj').write_text("""<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
  </PropertyGroup>
</Project>""")
    (runner/'Program.cs').write_text("""
using System.Reflection;
var assembly = Assembly.LoadFrom("ConfigurationEditor.dll");
if (args.Length > 0 && args[0] == "--scale")
{
    var flags = BindingFlags.NonPublic | BindingFlags.Static;
    assembly.GetType("Trial.Measure")!.GetField("timing", flags)!.SetValue(null, true);
    var run = assembly.GetType("Trial.Cases")!.GetMethod("Scale", flags)!;
    for (int index = 0; index < 8; index++)
    {
        int a = System.GC.CollectionCount(0), b = System.GC.CollectionCount(1), c = System.GC.CollectionCount(2);
        run.Invoke(null, null);
        System.Console.WriteLine($"gc {System.GC.CollectionCount(0)-a} {System.GC.CollectionCount(1)-b} {System.GC.CollectionCount(2)-c} {System.GC.GetGCMemoryInfo().HeapSizeBytes}");
        System.Console.WriteLine("Application operations passed");
    }
    return;
}
var main = assembly.EntryPoint!;
for (int batch = 0; batch < 4; batch++)
{
    if (batch > 0 && args.Length > 0)
    {
        System.GC.Collect();
        System.GC.WaitForPendingFinalizers();
        System.GC.Collect();
    }
    int a = System.GC.CollectionCount(0), b = System.GC.CollectionCount(1), c = System.GC.CollectionCount(2);
    main.Invoke(null, new object[] { new string[] { "--measure" } });
    System.Console.WriteLine($"gc {System.GC.CollectionCount(0)-a} {System.GC.CollectionCount(1)-b} {System.GC.CollectionCount(2)-c} {System.GC.GetGCMemoryInfo().HeapSizeBytes}");
}
""")
    subprocess.run(['dotnet','build','-m:1','-c','Release','--disable-build-servers','-p:NuGetAudit=false'],
                   cwd=runner, stdout=sys.stderr, check=True)
    variants = {'base':base,'candidate':candidate}
    if scaling:
        variants['checkpoint'] = Path(sys.argv[5]).resolve()
    for name, package in variants.items():
        app = root/name
        shutil.copytree(source, app)
        target = 'Immutive.StructuralView.Editing.dll'
        if package.suffix == '.dll':
            shutil.copyfile(package, app/target)
        else:
            with zipfile.ZipFile(package) as archive:
                (app/target).write_bytes(archive.read('lib/net10.0/'+target))
        shutil.copyfile(runner/'bin/Release/net10.0/Runner.dll', app/'Runner.dll')
    expected = {}
    writer = csv.writer(sys.stdout,lineterminator='\n')
    writer.writerow('round,mode,batch,operation,result,n,median_us,min_us,max_us,allocated_bytes'.split(','))
    for trial in range(6):
        order = ['base','candidate'] if trial%2==0 else ['candidate','base']
        if scaling:
            order = list(permutations(variants))[trial]
        for name in order:
            result = subprocess.run(['dotnet','exec','--runtimeconfig','ConfigurationEditor.runtimeconfig.json',
                '--depsfile','ConfigurationEditor.deps.json','Runner.dll', *sys.argv[4:5]], cwd=root/name, stdout=subprocess.PIPE,
                text=True, check=True, env=dict(os.environ, DOTNET_TieredCompilation='1'))
            batch = 0
            seen = set()
            for line in result.stdout.splitlines():
                if line == 'Application operations passed':
                    if len(seen) != operations:
                        raise ValueError(line)
                    batch += 1
                    seen.clear()
                if line.startswith('gc '):
                    print(trial, name, batch if scaling else batch-1, line, file=sys.stderr)
                if line.startswith('timing '):
                    _, op, value, n, t, low, high, alloc = line.split()
                    if op in seen or expected.setdefault(op,(n,value)) != (n,value):
                        raise ValueError(line)
                    seen.add(op)
                    writer.writerow([trial,name,batch,op,value,n,t,low,high,alloc])
            if batch != batches or len(expected) != operations:
                raise ValueError(result.stdout)
            sys.stdout.flush()
        print('completed', trial+1, file=sys.stderr)
