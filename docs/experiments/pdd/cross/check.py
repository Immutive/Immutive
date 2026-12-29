"""Build the consumer and assert the expected analyzer diagnostics and executable controls."""
from pathlib import Path
import json, subprocess, sys
root=Path(__file__).resolve().parent
repo=Path(sys.argv[1]).resolve()
head=subprocess.check_output(["git","rev-parse","HEAD"],cwd=repo,text=True).strip()
if head!="993fc1ae7cb51ac8238a57b1bd44b2684f59b5137b7e978b95384fa297d1ce14":
    raise RuntimeError("Wrong revision")
build=subprocess.run(["dotnet","build","-c","Release","-m:1","-p:UseSharedCompilation=false",
    "-p:NuGetAudit=false","-p:Repo="+str(repo)],cwd=root,stdout=subprocess.PIPE,stderr=subprocess.STDOUT,text=True)
if build.returncode: raise RuntimeError(build.stdout)
rows=json.loads((root/"diag.sarif").read_text())["runs"][0]["results"]
diagnostics=sorted((r["ruleId"],r["message"]) for r in rows if r["ruleId"].startswith(("IMM","PURE")))
if [k for k,v in diagnostics]!=["IMM001","IMM002","PURE001","PURE002"]:
    raise RuntimeError(diagnostics)
print(head,flush=True)
for code,text in diagnostics: print(code,text,flush=True)
subprocess.run(["dotnet","bin/Release/net10.0/Cross.dll"],cwd=root,check=True)
