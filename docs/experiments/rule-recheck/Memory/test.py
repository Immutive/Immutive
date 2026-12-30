"""Compare opening a new validation bank with reusing it. Uses a distinct controls build."""
from pathlib import Path
import shutil
import subprocess
import sys
here=Path(__file__).resolve().parent
root,out=map(lambda arg: Path(arg).resolve(),sys.argv[1:3])
if not (root/".trial-536").exists(): raise ValueError("Use a trial stage")
out.mkdir()
shutil.copyfile(here.parent/"Controls/Controls.csproj",out/"Memory.csproj")
shutil.copyfile(here.parent/"Controls/Models.cs",out/"Models.cs")
shutil.copyfile(here/"Memory.cs",out/"Memory.cs")
path=out/"Memory.csproj"
path.write_text(path.read_text().replace('    <Compile Include="../Apps/Measure.cs" Link="Measure.cs" />',''))
(out/"Program.cs").write_text('Trial.Observer.Nested = null; Trial.Memory.Run();')
subprocess.run(["dotnet","build","-c","Release","-m:1","-v:q","-p:Root="+str(root),
                "-p:UseSharedCompilation=false"],cwd=out,check=True)
subprocess.run(["dotnet","bin/Release/net10.0/Memory.dll"],cwd=out,check=True)
