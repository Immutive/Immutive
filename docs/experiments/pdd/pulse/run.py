"""Linux x64. From an isolated working folder, run python3 /path/to/run.py /path/to/Immutive."""
import hashlib, json, os, subprocess, sys, tempfile, time
from pathlib import Path

base = Path.cwd()
kit = base / 'kit/packages/core/bin/pdd-kit.mjs'
pal = base / 'tools/pal-csharp/b569258c78f65366a5591f75f82b558d6f3f52db'
fs = base / 'tools/fstar/c095e34473bef93c632c80b6db7111b3075626c8'
solver = fs / 'lib/fstar/z3-5.3.0/bin/z3'
model = Path(sys.argv[1]) / 'examples/ConfigurationEditor/Model.cs'
if hashlib.sha256(model.read_bytes()).hexdigest() != 'b39718b87fe5f5a3cd05874c0131782eab4f06e40058cd5283a3eb156439beb2':
    sys.exit("Use Immutive commit 993fc1ae7cb51ac8238a57b1bd44b2684f59b5137b7e978b95384fa297d1ce14 with LF endings")
original = model.read_text().splitlines()[28]
if original.strip() != "private static bool Ordered(int minimum, int capacity) => minimum <= capacity;":
    sys.exit("Unexpected source")
mutant = original.replace('<=', '<')
good = 'Result == !(minimum > capacity)'
wrong = 'Result == !(minimum >= capacity)'
cases = [
    ('original', good, original, True, True, True),
    ('strict', good, mutant, False, False, False),
    ('both_wrong', wrong, mutant, True, True, False),
    ('release_drift', good, '#if PAL\n'+original+'\n#else\n'+mutant+'\n#endif', True, False, False)
]

# Independent Release oracle. Equality (1, 1) belongs to the allowed interval.
root = Path(tempfile.mkdtemp(prefix="run-", dir=base))
home, tmp = root / 'home', root / 'tmp'
home.mkdir()
tmp.mkdir()
os.environ.update(HOME=str(home), DOTNET_CLI_HOME=str(home), TMPDIR=str(tmp),
    DOTNET_NOLOGO="1", DOTNET_CLI_TELEMETRY_OPTOUT="1", DOTNET_SKIP_FIRST_TIME_EXPERIENCE="1",
    PDD_KIT_TOOLS_HOME=str(base/'tools'), PDD_KIT_PALCS_HOME=str(pal), ATOMIC_OFFLINE='1',
    NuGetAudit='false')
(root/'global.json').write_text('{"sdk":{"version":"10.0.405","rollForward":"disable"}}')
(root/'NuGet.Config').write_text('<configuration><packageSources><clear /></packageSources></configuration>')
driver = root/'driver'
driver.mkdir()
(driver/'Oracle.csproj').write_text("""<Project Sdk="Microsoft.NET.Sdk">
<PropertyGroup><TargetFramework>net10.0</TargetFramework><OutputType>Exe</OutputType></PropertyGroup>
</Project>""")
(driver/'Program.cs').write_text("""using System;
using System.Linq;
using System.Reflection;
var asm = Assembly.LoadFrom(args[0]);
var ordered = asm.GetType("Budget").GetMethod("Ordered", BindingFlags.NonPublic | BindingFlags.Static);
Console.WriteLine("Pal.Annotations reference = " + asm.GetReferencedAssemblies().Any(a => a.Name == "Pal.Annotations"));
foreach (var (lo, hi) in new[] {(1, 1), (1, 64), (64, 1)}) {
    Console.WriteLine($"({lo},{hi}) = " + ordered.Invoke(null, new object[] {lo, hi}));
}
""")
def run(cwd, *cmd, expected=(0,)):
    start = time.perf_counter()
    p = subprocess.run(cmd, cwd=cwd, text=True, stdout=subprocess.PIPE, stderr=subprocess.STDOUT, timeout=90)
    elapsed = round(time.perf_counter()-start,3)
    if p.returncode not in expected:
        raise RuntimeError((cmd,p.returncode,p.stdout))
    return p.returncode, p.stdout, elapsed

sdk = run(root,'dotnet','--version')[1].strip()
if sdk != '10.0.405': sys.exit('Need .NET SDK 10.0.405')
cli = ['node',kit,'tool','pulse-csharp']
(root/'knowledge.txt').write_text(run(root,*cli,'knowledge')[1])
run(driver,'dotnet','build','-c','Release')
print(root,flush=True)
results = dict(sdk=sdk, node=run(root,'node','--version')[1].strip(),
    fstar=run(root,fs/'bin/fstar.exe','--version')[1].strip(), z3=run(root,solver,'--version')[1].strip(), cases=[])
for name, spec, body, proof_ok, trust_ok, same in cases:
    wd = root/name
    out = wd/'out'
    out.mkdir(parents=True)
    src = wd/'Ordered.cs'
    src.write_text('using PalLang;\npublic static class Budget\n{\n    [Ensures("'+spec+'")]\n'+body+'\n}\n')
    proj = wd/'Sample.csproj'
    proj.write_text("""<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup>
  <ItemGroup><Reference Include="Pal.Annotations"><HintPath>$(PDD_KIT_PALCS_HOME)/palcs/Pal.Annotations.dll</HintPath></Reference></ItemGroup>
</Project>""")
    _, ir, translate = run(wd,'dotnet',pal/'palcs/palcs.dll','-o',out,'--print-ir',src)
    (out/'palcs.ir').write_text(ir)
    if json.loads((out/'diagnostics.json').read_text()): raise RuntimeError('Unexpected translator diagnostic')
    fst = out/'Func_Budget_Ordered.fst'
    if not fst.exists(): raise RuntimeError('No target module')
    statuses = {}
    fstar_secs = 0
    for module in sorted(out.glob('*.fsti')) + sorted(out.glob('*.fst')):
        code, message, elapsed = run(wd,fs/'bin/fstar.exe','--smt',solver,'--cache_checked_modules',
            '--cache_dir',wd/'cache','--already_cached','Prims,FStar,Pulse,Pulse.Main,Pulse.Nolib,Pulse.Class,Pulse.Lib,PulseCore',
            '--include',pal/'pulse','--include',pal/'pulse/_cache','--include',out,'--report_assumes','warn',
            '--message_format','json',module,expected=(0,1))
        Path(str(module)+'.messages').write_text(message)
        statuses[module.name] = code
        fstar_secs += elapsed
    messages = Path(str(fst)+'.messages').read_text()
    verified = all(v == 0 for v in statuses.values()) and 'Verified module: Func_Budget_Ordered' in messages
    if verified != proof_ok: raise RuntimeError((name,statuses,messages))
    code, trust_msg, trust_secs = run(wd,*cli,'trust','--out',out,'--palcs',pal,'--root',wd,'--project',proj,src,expected=(0,1))
    if ((code == 0 and 'trust account: justified' in trust_msg) != trust_ok or
        (not trust_ok and code != 1) or (name == 'release_drift' and 'DRIFT' not in trust_msg)):
        raise RuntimeError((name,code,trust_msg))
    _, il, il_secs = run(wd,*cli,'il',src)
    if 'leaves no PalLang callee' not in il: raise RuntimeError(il)
    _, _, build = run(wd,'dotnet','build','-c','Release')
    _, oracle, replay = run(wd,'dotnet',driver/'bin/Release/net10.0/Oracle.dll',wd/'bin/Release/net10.0/Sample.dll')
    if oracle.splitlines()[1:] != [f'(1,1) = {same}', '(1,64) = True', '(64,1) = False']: raise RuntimeError(oracle)
    record = dict(case=name,source=src.read_text(),pulse=fst.read_text().split('fn func_')[-1],fstar_exit=statuses,
        messages=messages,trust_exit=code,trust=trust_msg,il=il,release_oracle=oracle,
        seconds=dict(translate=translate,fstar=round(fstar_secs,3),trust=trust_secs,il=il_secs,build=build,replay=replay))
    results['cases'].append(record)
    (root/'results.json').write_text(json.dumps(results,ensure_ascii=False,indent=2).replace(str(root),'<RUN>').replace(str(base),'<BASE>')+'\n')
    print(name, statuses, code, oracle.splitlines()[1], record['seconds'], flush=True)
