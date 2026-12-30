"""Separate host and binding from inspection. No substituted analyzer is used for real quality results."""
from pathlib import Path
import shutil, subprocess, sys
from zipfile import ZipFile
from hashlib import sha256
here=Path(__file__).resolve().parent

def prepare(product,package,dest,companion,split,candidate):
    sys.path.insert(0,str(product/'eng'))
    import performance as perf
    import compare
    dest.mkdir(parents=True,exist_ok=False)
    perf.setup(dest)
    for n in (8,128):
        root=dest/str(n)
        root.mkdir()
        perf.prepare(root,'package',n)
    folder=dest/'orders'/'package'
    folder.mkdir(parents=True)
    for f in ['LegacyOrders.csproj','Order.cs']:
        shutil.copyfile(product.parent/'StructuralView/examples/LegacyOrders'/f,folder/f)
    (folder/'Selection.cs').write_text('[assembly: Immutive.Immutability.ModelContracts.ByDefault]\n[assembly: Immutive.Purity.PureByDefault]\n')
    compare.immutable(dest,companion)
    control=compare.legacy(dest/'orders','control')
    perf.invoke(control,*perf.BUILD)
    shutil.copytree(control/'obj/generated',folder/'obj/generated')
    target=dest/'host'
    shutil.copytree(product/'tests/Performance',target,ignore=shutil.ignore_patterns('bin','obj'))
    module=dest/perf.ANALYZER
    with ZipFile(package) as z:
        module.write_bytes(z.read('analyzers/dotnet/cs/'+module.name))
    f=target/'Program.cs'
    code=f.read_text()
    def change(a,b):
        nonlocal code
        assert code.count(a)==1,a
        code=code.replace(a,b)
    change('var folder = args.Single();','var folder = args[0]; var stage=args[1];')
    change('new PurityAnalyzer()', 'stage=="full" ? new PurityAnalyzer() : new Scaffold(stage=="bind")')
    change('var settings =', 'var startSetup=Stopwatch.GetTimestamp(); var settings =')
    change('CSharpGeneratorDriver.Create(', 'var setupMs=Stopwatch.GetElapsedTime(startSetup).TotalMilliseconds; var startGen=Stopwatch.GetTimestamp(); CSharpGeneratorDriver.Create(')
    change('if (!generatorErrors.IsEmpty', 'var genMs=Stopwatch.GetElapsedTime(startGen).TotalMilliseconds; var startCompiler=Stopwatch.GetTimestamp(); if (!generatorErrors.IsEmpty')
    change('var analyzers =', 'var compilerMs=Stopwatch.GetElapsedTime(startCompiler).TotalMilliseconds; var analyzers =')
    change('long startBytes =', 'var jit = Jit.Start(); long startBytes =')
    change('long documentBytes =','var documentJit=jit.Diff(); long documentBytes =')
    change('start = Stopwatch.GetTimestamp();\n    var build','jit=Jit.Start(); start = Stopwatch.GetTimestamp();\n    var build')
    change('long fullBytes =','var fullJit=jit.Diff(); long fullBytes =')
    change('    if (legacy)\n    {','    if (stage!="full") { if(live.Length!=0||build.Length!=0) throw new Exception("Driver error"); }\n    else if (legacy)\n    {')
    change('return new { clock,','return new { documentJit,fullJit,clock,')
    code=code[:code.index('var initial = await Analyze(original);')]+'''var initial=await Analyze(original);
var hot = new List<object>();
for(int i=0;i<7;i++){
    var check=await Analyze(changed);
    var ok=await Analyze(original);
    if(i>0) hot.Add(ok);
}
Console.WriteLine(JsonSerializer.Serialize(new { setupMs,genMs,compilerMs,initial,hot }));

'''+code[code.index('async Task<object> Analyze('):]
    f.write_text(code)
    shutil.copyfile(here/'Stages.cs.txt',target/'Stages.cs')
    subprocess.run(['dotnet','build','-c','Release','-m:1','--disable-build-servers','-p:NuGetAudit=false','-p:CandidateAnalyzer='+str(module)],check=True,cwd=target)
    assert (target/'bin/Release/net10.0'/module.name).read_bytes()==module.read_bytes()
    for name in ('rc1','split','rc2'):
        directory=dest/name
        shutil.copytree(target/'bin/Release/net10.0',directory)
        if name=='split':
            shutil.copyfile(split,directory/module.name)
        if name=='rc2':
            with ZipFile(candidate) as z:
                (directory/module.name).write_bytes(z.read('analyzers/dotnet/cs/'+module.name))
        print(name,sha256((directory/module.name).read_bytes()).hexdigest())
if __name__=='__main__':
    prepare(*[Path(a).resolve() for a in sys.argv[1:]])
