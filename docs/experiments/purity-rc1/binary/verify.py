"""Rebuild a consumer with the same, reference-only and changed DLL."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import shutil
import subprocess
import tempfile


def digest(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def verify(package, purity, root):
    here = Path(__file__).resolve().parent
    for name in ("Display", "Client"):
        (root / name).mkdir()
        for pattern in ("*.cs", "*.csproj"):
            for source in (here / name).glob(pattern):
                shutil.copy2(source, root / name)
    # Keep the tool's build completely separate from the consumer.
    tool = root / "CheckBody"
    tool.mkdir()
    for name in ("Program.cs", "LeafBody.cs", "CheckBody.csproj"):
        shutil.copy2(purity / "tools/CheckBody" / name, tool)
    feed = root / "feed"
    feed.mkdir()
    shutil.copy2(package, feed)
    environment = dict(os.environ, NUGET_PACKAGES=str(root / "cache"),
                       DOTNET_NOLOGO="1", DOTNET_CLI_TELEMETRY_OPTOUT="1")

    def run(*args, expected=0):
        result = subprocess.run(["dotnet", *args], cwd=root, env=environment,
                                capture_output=True, text=True)
        if result.returncode != expected:
            raise RuntimeError(f"{args}: {result.stdout}\n{result.stderr}")
        return result

    print("SDK", run("--version").stdout.strip())
    print(package.name, digest(package))

    def build(name, *args):
        run("build", name, "-c", "Release", "-m:1", "--disable-build-servers",
            "--no-incremental", "--source", feed, "-p:NuGetAudit=false", *args)

    build("CheckBody", "-p:ImplicitUsings=enable", "-p:Nullable=enable")
    build("Display")
    implementation = root / "Display/bin/Release/net10.0/Display.dll"
    reference = root / "Display/obj/Release/net10.0/ref/Display.dll"
    checker = tool / "bin/Release/net10.0/CheckBody.dll"
    original = digest(implementation)

    def client(stage, *ids):
        log = root / f"{stage}.sarif"
        build("Client", f"-p:ErrorLog={log}")
        results = json.loads(log.read_text(encoding="utf-8-sig"))["runs"][0]["results"]
        diagnostics = sorted((d["ruleId"], d["level"]) for d in results
                             if d["ruleId"].startswith(("PURE", "AD")))
        expected = sorted((i, "note" if i == "PURE005" else "warning") for i in ids)
        if diagnostics != expected:
            raise AssertionError((stage, diagnostics, expected, results))
        print(stage, " ".join(f"{i}({level})" for i, level in diagnostics))

    def reject(dll, sha, expected):
        result = run(checker, dll, "App", "Pressed", sha, "--assume", expected=1)
        if result.stdout or result.stderr.strip() != expected:
            raise AssertionError((result.stdout, result.stderr))
        print("no declaration", expected)

    client("unreviewed", "PURE003")
    reject(implementation, "0" * 64, "digest-mismatch")
    reject(reference, digest(reference), "reference")
    # Simulate the user's explicit decision to accept the source above.
    claim = run(checker, implementation, "App", "Pressed", original, "--assume").stdout
    if original.upper() not in claim or "ModuleVersionId" not in claim:
        raise AssertionError(claim)
    print(claim.strip())
    (root / "Client/Reviewed.cs").write_text(claim)
    client("reviewed", "PURE005")
    project = root / "Client/Client.csproj"
    source = project.read_text()
    project.write_text(source.replace("/bin/", "/obj/").replace("/Display.dll", "/ref/Display.dll"))
    client("reference-only", "PURE003", "PURE004")
    project.write_text(source)
    app = root / "Display/App.cs"
    app.write_text(app.read_text().replace('active ? "true" : "false"',
                                         'System.Environment.TickCount > 0 ? "true" : "false"'))
    build("Display")
    reject(implementation, original, "digest-mismatch")
    reject(implementation, digest(implementation), "operation")
    client("replaced", "PURE003", "PURE004")


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("package", type=Path)
    parser.add_argument("purity", type=Path, help="directory containing tools/CheckBody")
    args = parser.parse_args()
    with tempfile.TemporaryDirectory() as folder:
        verify(args.package.resolve(), args.purity.resolve(), Path(folder))
