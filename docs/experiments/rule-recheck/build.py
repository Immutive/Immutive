"""Build unchanged applications and extra entry points in disposable copies only."""
import argparse
import os
from pathlib import Path
import shutil
import subprocess
import sys

HERE = Path(__file__).resolve().parent
APPS = {
    "factory": ("FactorySimulator/Checks", "FactorySimulator.Checks", []),
    "configuration": ("ConfigurationEditor", "ConfigurationEditor", ["--check"]),
    "business": ("BusinessDataManagement", "BusinessDataManagement", ["--check"]),
}

def stage(source, root):
    root.mkdir()
    for name in ["products", "examples", "design"]:
        shutil.copytree(source / name, root / name, ignore=shutil.ignore_patterns("obj","bin","artifacts"))
    (root / ".trial-536").write_text(str(source))

def build(cwd, project, mode, driver):
    cmd = ["dotnet", "build", project + ".csproj", "-c", "Release", "-m:1", "-v:q",
           "-p:EmitCompilerGeneratedFiles=true", "-p:UseSharedCompilation=false",
           "-p:EnableSourceControlManagerQueries=false", "-p:EnableSourceLink=false"]
    if driver or mode != "original":
        xml = ['<Project>']
        if driver:
            xml.append('<ItemGroup><Compile Remove="Program.cs"/></ItemGroup>')
        xml.extend(['<PropertyGroup>',f'<DefineConstants>$(DefineConstants);TRIAL_{mode.upper()}</DefineConstants>', '</PropertyGroup>','</Project>'])
        (cwd / "Directory.Build.targets").write_text('\n'.join(xml))
    subprocess.run(cmd, cwd=cwd, check=True)

def run(root, name, mode, driver):
    path, project, args = APPS[name]
    cwd = root / "examples" / path
    dll = cwd / f"bin/Release/net10.0/{project}.dll"
    if driver:
        for src in ["Measure", name.capitalize()]:
            shutil.copyfile(HERE / "Apps" / (src+".cs"), cwd / ("Trial"+src+".cs"))
    build(cwd, project, mode, driver)
    gen = cwd / "obj/Release/net10.0/generated/Immutive.Invariants.Generator"
    factory, = gen.rglob("*.Factory.g.cs")
    print("size",name,mode,"driver" if driver else "original",factory.stat().st_size,dll.stat().st_size,flush=True)
    for line in factory.read_text().splitlines():
        if "// proof" in line: print(line.strip(),flush=True)
    if mode=="trace": modes=["full","session","exact"]
    else: modes=[mode]
    for strategy in modes:
        print("run", name, strategy,flush=True)
        subprocess.run(["dotnet",dll,*([] if driver else args)], cwd=cwd,check=True,
                       env=dict(os.environ, RECHECK=strategy, DOTNET_TieredCompilation="0"))

if __name__ == "__main__":
    parser=argparse.ArgumentParser()
    parser.add_argument("source",type=Path)
    parser.add_argument("stage",type=Path)
    parser.add_argument("mode",choices=["original","trace","exact","session","adaptive"])
    parser.add_argument("--init",action="store_true")
    parser.add_argument("--driver",action="store_true")
    parser.add_argument("--apps",nargs="+",choices=APPS,default=list(APPS))
    opt=parser.parse_args()
    root=opt.stage.resolve()
    source=opt.source.resolve()
    if opt.init:
        if root==source or source in root.parents: raise ValueError("Use a scratch directory outside checkout")
        stage(source,root)
    if (root/".trial-536").read_text()!=str(source) or (root/".git").exists():
        raise ValueError("Unrecognized trial copy")
    if opt.mode!="original" and opt.init:
        for script in ["Analysis/prepare.py","Engine/install.py"]:
            subprocess.run([sys.executable,"-B",HERE / script,root],check=True)
    for name in opt.apps:
        run(root, name, opt.mode, opt.driver)
