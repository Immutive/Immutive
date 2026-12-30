"""Bundle the local counter demo with the two experimental binaries, analyzer and evidence."""
from pathlib import Path
from zipfile import ZipFile,ZIP_DEFLATED
import subprocess
import sys
trial,out=map(lambda x:Path(x).resolve(),sys.argv[1:3])
if not (trial/".trial-536").is_file():raise ValueError("Use a trial copy")
out.mkdir(exist_ok=True)
root=Path(__file__).resolve().parent
html=out/"Recheck-536.html"
subprocess.run([sys.executable,"-B","view.py","Results",html],cwd=root,check=True)
with ZipFile(out/"Invariants-Recheck-536.zip","w",compression=ZIP_DEFLATED) as z:
    for name in ("Program.cs","Demo.csproj","README.md","README.ja.md"):
        z.write(root/"Demo"/name,name if name.startswith("README") else "Demo/"+name)
    z.writestr("NuGet.Config","<configuration><packageSources><clear/></packageSources></configuration>\n")
    z.write(html,html.name)
    for f in sorted((root/"Results").iterdir()):
        if f.suffix in (".csv",".txt"):z.write(f,"Results/"+f.name)
    z.write(root/"Lab/results.txt","Results/workflowlab.txt")
    z.write(root/"Analysis/Checks/results.txt","Results/analysis.txt")
    for name in ["Immutability","Purity","StructuralView"]:
        z.write(trial/"products"/name/"LICENSE",f"licenses/{name}.txt")
    for rel in ["Immutability/src/Immutive.Immutability/bin/Release/netstandard2.0/Immutive.Immutability.Analyzers.dll",
                "StructuralView/src/Immutive.Invariants/bin/Release/net10.0/Immutive.Invariants.dll",
                "StructuralView/src/Immutive.Invariants.Generator/bin/Release/netstandard2.0/Immutive.Invariants.Generator.dll"]:
        z.write(trial/"products"/rel,"trial/"+Path(rel).name)
