"""Build a real package consumer offline and replace only its referenced assembly."""
from pathlib import Path
import os
import shutil
import subprocess
import sys
import tempfile
from xml.etree import ElementTree


def check(feed):
    tests = Path(__file__).resolve().parent
    if not (feed / "Immutive.Optimize.0.1.0-alpha.1.nupkg").is_file():
        raise SystemExit(f"Expected the local Immutive.Optimize 0.1.0-alpha.1 package in {feed}")
    with tempfile.TemporaryDirectory(prefix="optimize-consumer-") as directory:
        root = Path(directory)
        config = root / "NuGet.Config"
        config.write_text("<configuration><packageSources><clear /></packageSources></configuration>")
        env = dict(os.environ, NUGET_PACKAGES=str(root / "packages"),
                   DOTNET_CLI_UI_LANGUAGE="en", DOTNET_CLI_TELEMETRY_OPTOUT="1")
        env.pop("DOTNET_MODIFIABLE_ASSEMBLIES", None)
        env.pop("DOTNET_STARTUP_HOOKS", None)
        env.pop("DOTNET_ADDITIONAL_DEPS", None)
        env.pop("DOTNET_SHARED_STORE", None)

        def dotnet(*args):
            completed = subprocess.run(["dotnet", *args], cwd=root, env=env,
                                       stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True)
            if completed.returncode:
                raise SystemExit(completed.stdout)
            return completed.stdout

        def build(project, dest, *flags):
            return dotnet("build", project, "-c", "Release", "-o", dest,
                          "--configfile", config, "--source", feed, "-p:NuGetAudit=false",
                          "-p:ImportDirectoryBuildProps=false", "-p:ImportDirectoryBuildTargets=false", *flags)

        for component in ("Vendor", "Client"):
            shutil.copytree(tests / component, root / component,
                            ignore=shutil.ignore_patterns("bin", "obj"))
        build("Vendor", "original")
        build("Vendor", "replacement", "-p:Replacement=true")
        log = build("Client", "app")
        if "IMOPT001" in log or "CS8785" in log:
            raise SystemExit(log)

        original = root / "original" / "Vendor.dll"
        replacement = root / "replacement" / "Vendor.dll"
        client = root / "app" / "Client.dll"
        image = client.read_bytes()
        if original.read_bytes() == replacement.read_bytes():
            raise SystemExit("The second Vendor.dll did not change")
        for dll, mode in [(original,"regular"), (original,"off"),
                          (replacement,"replaced"), (original,"restored")]:
            shutil.copyfile(dll, client.with_name("Vendor.dll"))
            print(dotnet(client, mode).strip())
            if client.read_bytes() != image:
                raise SystemExit("Client was rebuilt during replacement")

        # There is a matching method name in an expression tree, but no eligible
        # direct call. The misspelled target also must not capture Reader.Number.
        shutil.copyfile(tests / "NoSites.cs", root / "Client" / "Program.cs")
        project = root / "Client" / "Client.csproj"
        tree = ElementTree.parse(project)
        tree.find(".//ImmutiveOptimize").text = "Vendor.Reader.number,Vendor.Reader.Line"
        tree.write(project, encoding="utf-8")
        log = build("Client", "missing")
        warnings = [line for line in log.splitlines() if "warning IMOPT001" in line]
        if not all(any(name in line for line in warnings) for name in ("Vendor.Reader.number","Vendor.Reader.Line")):
            raise SystemExit("Missing IMOPT001 for an empty selection\n" + log)
        print(dotnet(root / "missing" / "Client.dll").strip())


if __name__ == "__main__":
    if len(sys.argv) != 2:
        raise SystemExit("usage: python3 tests/run.py LOCAL_FEED")
    check(Path(sys.argv[1]).resolve())
