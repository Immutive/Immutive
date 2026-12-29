"""Build a real package consumer offline and replace only its referenced assembly."""
from pathlib import Path
import os
import shutil
import subprocess
import sys
import tempfile
from xml.etree import ElementTree


def verify_report(output, mode):
    # A correct value alone is insufficient if the generator silently missed the site.
    reports = {}
    for line in output.splitlines():
        if line.startswith("IMOPT "):
            _, site, *fields = line.split()
            reports[site.split("#")[0]] = dict(field.split("=", 1) for field in fields)
    supported = {"source:Codes." + name for name in ("Prefix", "Pair", "Optional", "Amount", "Hex")}
    framework = {"framework:System.DateTime.TryParseExact", "framework:System.Numerics.BigInteger.Pow",
                 "framework:System.Numerics.BigInteger.Parse", "framework:decimal.Parse"}
    unsupported = {"source:Codes." + name for name in ("Trim", "Whole", "Double", "Other", "Mutable")}
    unsupported.add("reference:Vendor.Reader.Counter")
    (unsupported if mode == "replaced" else supported).add("reference:Vendor.Reader.Line")
    for site in sorted(supported | framework | unsupported):
        row = reports.get(site, {})
        reason = ("disabled" if mode == "off" else "unsupported-body" if site in unsupported
                  else "measured" if mode == "auto" else "forced")
        if row.get("reason") != reason:
            raise SystemExit(f"Expected {reason} at {site} in {mode}\n{output}")
        if reason in ("unsupported-body", "disabled") and int(row["eligible"]):
            raise SystemExit(f"Blocked body was sampled at {site}")
        if reason == "measured" and int(row["use"]) + int(row["pass"]) < 1:
            raise SystemExit(f"No completed trial at {site}")
        if reason == "forced" and site in framework and not int(row["skip"]):
            raise SystemExit(f"No guarded fallback at {site}")
    # Either measurement verdict is valid. Never gate correctness on timing.
    print(next(line for line in output.splitlines() if line.startswith("PASS ")))


def check(feed):
    tests = Path(__file__).resolve().parent
    if not (feed / "Immutive.Optimize.0.1.0-alpha.2.nupkg").is_file():
        raise SystemExit(f"Expected the local Immutive.Optimize 0.1.0-alpha.2 package in {feed}")
    with tempfile.TemporaryDirectory(prefix="optimize-consumer-") as directory:
        root = Path(directory)
        config = root / "NuGet.Config"
        config.write_text("<configuration><packageSources><clear /></packageSources></configuration>")
        env = dict(os.environ, NUGET_PACKAGES=str(root / "packages"),
                   DOTNET_CLI_UI_LANGUAGE="en", DOTNET_CLI_TELEMETRY_OPTOUT="1")
        env.pop("IMMUTIVE_OPTIMIZE_MODE", None)
        env.pop("IMMUTIVE_OPTIMIZE_REPORT", None)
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

        # Remove selection entirely. The package must discover real sites without
        # a call list, while runtime inspection still vetoes a swapped DLL.
        group = tree.find(".//PropertyGroup")
        group.remove(group.find("ImmutiveOptimize"))
        tree.write(project, encoding="utf-8")
        shutil.copyfile(tests / "Auto.cs", root / "Client" / "Program.cs")
        build("Client", "automatic", "-warnaserror")
        auto = root / "automatic" / "Client.dll"
        image = auto.read_bytes()
        env["IMMUTIVE_OPTIMIZE_REPORT"] = "1"
        for mode in ("auto", "force", "off", "replaced"):
            if mode != "auto":
                env["IMMUTIVE_OPTIMIZE_MODE"] = "force" if mode == "replaced" else mode
            shutil.copyfile(replacement if mode == "replaced" else original, auto.with_name("Vendor.dll"))
            result = dotnet(auto, mode)
            verify_report(result, mode)
            if auto.read_bytes() != image:
                raise SystemExit("Automatic client changed during DLL swap")

        # A build-time opt out should emit no adapter even when the process asks for force.
        build("Client", "unwoven", "-p:ImmutiveOptimize=off", "-warnaserror")
        result = dotnet(root / "unwoven" / "Client.dll", "unwoven")
        if "IMOPT " in result:
            raise SystemExit("Unexpected instrumentation while disabled at build time\n" + result)
        print(result.strip())


if __name__ == "__main__":
    if len(sys.argv) != 2:
        raise SystemExit("usage: python3 tests/run.py LOCAL_FEED")
    check(Path(sys.argv[1]).resolve())
