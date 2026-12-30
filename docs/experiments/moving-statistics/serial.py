"""Supplement only. Run after replay from scratch, with analyzers enabled."""
from pathlib import Path
import csv, os, sys, subprocess as sp, time
os.environ.update(DOTNET_PROCESSOR_COUNT='2', DOTNET_CLI_USE_MSBUILD_SERVER='0')
target = Path('serial')
target.mkdir()
table = csv.writer(sys.stdout,lineterminator='\n')
table.writerow(['stage','rebuild_s','generated_sources','generated_bytes','warnings'])
for key in 'R0 A0 B0 C0 X0 X3 C3 B3 A3 R3'.split():
    folder = Path(key)/'src/Numerics'
    generated = (target/key).resolve()
    args = ['dotnet','build','Numerics.csproj','--no-restore','-c','Release','-t:Rebuild','-m:1',
            '-p:TargetFrameworks=net8.0','-p:LangVersion=12.0','-p:NuGetAudit=false',
            '-p:UseSharedCompilation=false','-p:RunAnalyzers=true',
            '-p:EmitCompilerGeneratedFiles=true','-p:CompilerGeneratedFilesOutputPath='+str(generated)]
    start=time.perf_counter()
    build=sp.run(args,cwd=folder,stdout=sp.PIPE,stderr=sp.STDOUT,text=True)
    seconds=time.perf_counter()-start
    (target/(key+'.log')).write_text(build.stdout)
    build.check_returncode()
    files=list(generated.rglob('*.cs'))
    warnings=len(set(l for l in build.stdout.splitlines() if ': warning ' in l))
    table.writerow([key,round(seconds,3),len(files),sum(f.stat().st_size for f in files),warnings])
    sys.stdout.flush()
