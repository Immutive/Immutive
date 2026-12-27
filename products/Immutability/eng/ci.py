"""Verify analyzer contracts on both runtimes and consume one exact package."""
import argparse
from pathlib import Path
import re
import subprocess
import sys
from tempfile import TemporaryDirectory

ROOT = Path(__file__).resolve().parents[1]
PROJECT = "src/Immutive.Immutability"
CONTRACT_GROUPS = [
    (15, 11), (5, 3), (2, 0), (3, 1), (8, 0), (2, 1), (1, 0),
    # Framework collections, nested arguments, shadow types, declarations, external references,
    # compilation isolation, depth and distinct-type limits.
    (32, 19), (9, 8), (1, 1), (12, 10), (12, 11), (1, 1), (4, 3), (14, 1),
    (2, 2), (6, 5), (1, 1),  # Expanding generics, aliased collections and a same-name substitute.
    (7, 5),  # Member paths, partial declarations and the documented repair.
]


def run(root, *cmd):
    proc = subprocess.run(cmd, cwd=root, text=True, stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
    if proc.returncode:
        print(proc.stdout, flush=True)
        proc.check_returncode()
    return proc.stdout.strip()


def git(root, *cmd):
    return run(root, "git", *cmd)


def contracts(root, framework):
    log = run(root, "dotnet", "run", "--project", "tests/Contracts", "--no-restore",
              "-c", "Release", "-f", framework)
    return verify_output(log)


def verify_output(log):
    results = re.findall(r"^PASS ([0-9.]+) types=(\d+) diagnostics=(\d+)", log, re.M)
    if [(int(n), int(c)) for _, n, c in results] != CONTRACT_GROUPS:
        raise RuntimeError(log)
    return results[0][0]


def pack(root, folder):
    stamp = git(root, "log", "-1", "--pretty=%ct")
    run(root, "dotnet", "pack", PROJECT, "-c", "Release", "--no-restore", "-o", str(folder),
        "-p:DeterministicTimestamp=" + stamp)


def check(release_packages=None):
    run(ROOT, "dotnet", "restore", "tests/Contracts")
    for framework in ("net10.0", "net11.0"):
        print("PASS contracts", contracts(ROOT, framework), flush=True)
    if release_packages is not None and sys.platform == "linux":
        return  # Both consumers already verified this exact file in the Linux release job.
    with TemporaryDirectory() as directory:
        feed = release_packages or Path(directory) / "feed"
        if release_packages is None:
            pack(ROOT, feed)
        subprocess.run([sys.executable, "eng/verify_package.py", feed, git(ROOT, "rev-parse", "HEAD"),
                        Path(directory) / "quality.json"], cwd=ROOT, check=True)

        if release_packages is not None or sys.platform != "linux":
            return
        import os, shutil
        host = Path(directory) / "vscode"
        shutil.copytree(ROOT / "experiments/hosts/vscode", host)
        (host / "build.py").write_text('''import json,sys,subprocess
from pathlib import Path
p=Path(sys.argv[2])
p.mkdir()
(p/"global.json").write_text('{"sdk":{"version":"10.0.405","rollForward":"disable"}}')
(p/"Sample.csproj").write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework><EnableNETAnalyzers>false</EnableNETAnalyzers><LangVersion>13.0</LangVersion></PropertyGroup></Project>')
(p/"Related.cs").write_text("".join(f"sealed record Reading{i}(int Id, double Value);\\n" for i in range(998)))
for t,file,output in [("Sample","Models.cs","expected.json"),("Owner","Owner.cs","parents.json")]:
    first="public static string Values => default;" if t=="Sample" else ""
    line="public static string Check => Sample.Values;"
    (p/file).write_text(f"sealed class {t} {{\\n{first}\\n{line}\\n}}\\n")
    start=line.index("Sample.Values")+1
    exp={"string":[]}
    for name in ["int","bool"]:
        exp[name]=[dict(id="CS0029",message=f"Cannot implicitly convert type '{name}' to 'string'",span=[3,start,3,start+len("Sample.Values")])]
    (p/output).write_text(json.dumps(exp))
subprocess.run(["dotnet","build","-c","Release"],cwd=p,check=True)
print("Compiler only, no package reference",flush=True)''')
        js=host/"test.js"
        js.write_text(js.read_text().replace("ImmutableArray<int>","string").replace("int[]","int").replace("IReadOnlyList<int>","bool").replace("=== vscode.DiagnosticSeverity.Warning","=== vscode.DiagnosticSeverity.Error"))
        script = host / "run.sh"
        s = script.read_text().replace("for n in 1 1000; do", """original=$package
for index in 0 1; do
  n=1000
  results="$tmp/result-$index"
  mkdir -p "$results"
  if [[ $index == 0 || $index == 3 ]]; then package=$original; else package=$2; fi
  echo "ARM $index"
""").replace('cache-$n','cache-$index').replace('project-$n','project-$index').replace('profile-$n','profile-$index')
        s = s.replace('print("Verified",', 'print("TIMES", [(x["type"], x["ms"], x.get("parentMs"), x.get("notifiedMs"), x.get("parentNotifiedMs")) for x in result["rows"]])\nprint("Verified",')
        s = s.replace("trace=()", "trace=(--log ms-dotnettools.csharp:trace)").replace("\n  python3 - \"$IMM_EDITOR_RESULT\"", """
  find "$profile/logs" -name 'C#.log' -exec awk '/didChange.*Starting request handler/ {print "EDIT", $2; a=0; b=0} /textDocument\\/diagnostic.*Models.cs.*found in workspace/ && !a {print "CHILD", $2; a=1} /textDocument\\/diagnostic.*Owner.cs.*found in workspace/ && !b {print "PARENT", $2; b=1}' {} \\;
  find "$profile/logs" -name 'C# LSP Trace Logs.log' -exec awk '/Sending notification .*textDocument\\/didChange/ {print "SEND",$2} /workspace\\/diagnostic\\/refresh/ {print "REFRESH",$2}' {} \\;
  python3 - "$IMM_EDITOR_RESULT" """.rstrip())
        script.write_text(s)
        env = dict(os.environ, IMM_EDITOR_CODE_VERSION="1.151.1", IMM_EDITOR_CSHARP_VERSION="11.10.7", IMM_EDITOR_DEPENDENTS="1")
        subprocess.run(["bash",str(script),str(next(feed.glob("*.nupkg"))), str(next(feed.glob("*.nupkg")))],cwd=ROOT,env=env,check=True)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--release-packages", type=Path)
    check(parser.parse_args().release_packages)
