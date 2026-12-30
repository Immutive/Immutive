"""Run original entries or operation drivers. Overlay only generated compile inputs."""
import argparse,shutil,sys,subprocess,os,json
from pathlib import Path
from setup import source,here
import rules
apps={'factory':('FactorySimulator','Checks','FactorySimulator.Checks'),
      'configuration':('ConfigurationEditor','','ConfigurationEditor'),
      'business':('BusinessDataManagement','','BusinessDataManagement')}
def build(d,app,mode,run):
    stage=d/({'original':'original','prior':'proof','rules':'candidate'}.get(mode,'trial'))
    folder,sub,assembly=apps[app]
    if (stage/'.trial-536').read_text()!=str(source) or (stage/'.git').exists(): raise ValueError(stage)
    cwd=stage/'examples'/folder/sub
    overlay=cwd/'obj'/'impact'
    overlay.mkdir(exist_ok=True,parents=True)
    targets=['<Project>','<ItemGroup>']
    def include(filename,data):
        (overlay/filename).write_text(data)
        targets.append(f'<Compile Include="obj/impact/{filename}" />')
    if mode in ('narrow','wide','rules'):
        # No rewriting in the stage or the checkout. Feed the compiler alternate source from obj.
        import tempfile
        original=source/'examples'/folder
        bound,mask=rules.plan(app,original,d/'proof')
        (d/(app+'.json')).write_text(json.dumps(dict(rules=bound,masks=mask),indent=2)+'\n')
        include('Rules.g.cs',rules.emit(bound,mask))
        include('Probe.cs',(here/'Probe.cs').read_text())
        with tempfile.TemporaryDirectory(dir=d) as temp:
            root=Path(temp)
            (root/'.trial-536').write_text(str(source))
            sample=root/'examples'/folder
            shutil.copytree(original,sample,ignore=shutil.ignore_patterns('obj','bin'))
            subprocess.run([sys.executable,'-B',here/app.capitalize()/'install.py',root,mode],check=True)
            for f in sorted(sample.iterdir()):
                if not f.is_file() or f.read_bytes()==(original/f.name).read_bytes(): continue
                rel=('../' if sub else '')+f.name
                if f.suffix=='.cs':
                    targets.append(f'<Compile Remove="{rel}" />')
                    include(f.name,f.read_text())
                elif f.suffix=='.razor':
                    shutil.copyfile(f,overlay/f.name)
                    targets.extend([f'<Content Remove="{rel}"/><RazorComponent Remove="{rel}"/>',
                        f'<RazorComponent Include="obj/impact/{f.name}" Link="{f.name}" TargetPath="{f.name}" />'])
                else: raise ValueError(f)
    if run not in ('checks','suite'):
        targets.append('<Compile Remove="Program.cs" />')
        include('Measure.cs',(here/'Measure.cs').read_text())
        include('Driver.cs',(here/app.capitalize()/'Driver.cs').read_text())
    targets.append('</ItemGroup>')
    if mode=='prior':
        targets.append('<PropertyGroup><DefineConstants>$(DefineConstants);TRIAL_EXACT</DefineConstants></PropertyGroup>')
    if run=='suite':
        targets.append('<PropertyGroup><DefineConstants>$(DefineConstants);IMPACT_TRACE;IMPACT_SUITE</DefineConstants></PropertyGroup>')
    if run=='trace':
        targets.append('<PropertyGroup><DefineConstants>$(DefineConstants);IMPACT_TRACE</DefineConstants></PropertyGroup>')
    targets.append('</Project>')
    (cwd/'Directory.Build.targets').write_text('\n'.join(targets))
    print('building',app,mode,run,flush=True)
    subprocess.run(['dotnet','build',assembly+'.csproj','-c','Release','-m:1','-v:q',*(['--no-restore','--no-dependencies'] if os.getenv('REUSE_REFS')=='1' else []),
      '-p:EmitCompilerGeneratedFiles=true','-p:EnableSourceControlManagerQueries=false','-p:EnableSourceLink=false'],cwd=cwd,check=True)
    out=cwd/'bin/Release/net10.0'
    dll=out/(assembly+'.dll')
    print('run',app,mode,run,dll.stat().st_size,flush=True)
    subprocess.run(['dotnet',dll,*(['--check'] if run in ('checks','suite') and app!='factory' else [])],cwd=cwd,check=True,
        env=dict(os.environ,DOTNET_TieredCompilation='0'))
    if run=='speed':
        shutil.copytree(out,d/'bin'/mode/app,dirs_exist_ok=True)
if __name__=='__main__':
    parser=argparse.ArgumentParser()
    parser.add_argument('out',type=Path)
    parser.add_argument('mode',choices=['original','prior','narrow','wide','rules'])
    parser.add_argument('runs',nargs='+',choices=['checks','suite','trace','speed'])
    parser.add_argument('--apps',nargs='+',choices=apps,default=list(apps))
    a=parser.parse_args()
    for run in a.runs:
        for app in a.apps: build(a.out.resolve(),app,a.mode,run)
