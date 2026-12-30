"""Check both producer and consumer directions. Use only explicitly supplied analyzer packages."""
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile
from zipfile import ZipFile

from probe import ALPHA, ATTRIBUTES, OLD, SDK, identify, require

ROOT = Path(os.environ["DOTNET_ROOT"])
FAKE = "namespace Immutive.Immutability {\n" + ATTRIBUTES + "}\n"
# A DLL cannot distinguish hand-written declarations matching the preview's metadata.
CLONE = """namespace Immutive.Immutability {
    [System.AttributeUsage(System.AttributeTargets.Class | System.AttributeTargets.Struct, Inherited = false)]
    internal sealed class MutableAttribute : System.Attribute {}
    [System.AttributeUsage(System.AttributeTargets.Assembly, Inherited = false)]
    internal sealed class ImmutableByDefaultAttribute : System.Attribute {}
}
"""
CUSTOM = """namespace Immutive.Immutability.ModelContracts {
    internal sealed class MutableAttribute : System.Attribute {}
}
"""
PLAIN = """using Immutive.Immutability;
[assembly: ImmutableByDefault]
[assembly: AssumeImmutable(typeof(Vendor.Editor))]
[Immutable] sealed record Saved(Vendor.Editor Item);
sealed record Unselected(int[] Changes);
namespace Vendor {
    [Mutable] public sealed record Editor(int Id);
}
""" + FAKE
PRODUCER = """using Immutive.Immutability;
namespace Vendor {
    [Mutable] public sealed record Editor(int Id);
}
"""
CURRENT = PRODUCER.replace("[Mutable]", "[Immutive.Immutability.ModelContracts.Mutable]")
CLIENT = """using Immutive.Immutability;
[assembly: AssumeImmutable(typeof(Vendor.Editor))]
[Immutable] sealed record Saved(Vendor.Editor Item);
"""
DIAGNOSTIC = [("warning", "IMM001", "Saved contains mutable state at Saved.Item (declared mutable Editor)")]
DLL = "Immutive.Immutability.Analyzers.dll"


def main(old, alpha, candidate):
    versions = [identify(p) for p in (old, alpha, candidate)]
    require(versions[:2] == [OLD, ALPHA] and versions[2] not in versions[:2], "Package order")
    with tempfile.TemporaryDirectory() as tmp:
        root = Path(tmp)
        paths = []
        for package, version in zip((old, alpha, candidate), versions):
            folder = root / version
            folder.mkdir()
            dll = folder / DLL
            with ZipFile(package) as archive:
                dll.write_bytes(archive.read(f"analyzers/dotnet/cs/{DLL}"))
            paths.append(dll)
        for (sdk, tfm), ref in zip(SDK, ["10.0.16", "11.0.1"], strict=True):
            refs = ROOT / "packs/Microsoft.NETCore.App.Ref" / ref / "ref" / tfm
            compiler = ROOT / "sdk" / sdk / "Roslyn/bincore/csc.dll"

            def compile_source(label, source, analyzer, expected, producer=None):
                (root / "Models.cs").write_text(source)
                command = ["dotnet", str(compiler), "-nologo", "-noconfig", "-nostdlib", "-langversion:14",
                           "-target:library", f"-out:{label}.dll", f"-analyzer:{paths[analyzer]}",
                           f"-errorlog:{label}.sarif,version=2.1", f"-reference:{refs / 'System.Runtime.dll'}",
                           f"-reference:{refs / 'System.Collections.dll'}", "Models.cs"]
                if producer:
                    command.append(f"-reference:{producer}.dll")
                p = subprocess.run(command, cwd=root, capture_output=True, text=True, timeout=180,
                                   env=dict(os.environ, DOTNET_CLI_UI_LANGUAGE="en-US"))
                require(p.returncode == 0, p.stdout + p.stderr)
                report, = json.loads((root / (label + ".sarif")).read_text(encoding="utf-8-sig"))["runs"]
                actual = sorted((r["level"], r["ruleId"], r["message"]["text"]) for r in report["results"]
                                if r.get("level") in ("warning", "error"))
                print(sdk, label, actual, flush=True)
                require(actual == expected, (sdk, label, actual, expected))

            compile_source("OldApp", PLAIN, 0, [])
            compile_source("UpdatedApp", PLAIN, 2, [])
            compile_source("OldVendor", PRODUCER + FAKE, 0, [])
            compile_source("CloneVendor", PRODUCER + CLONE, 0, [])
            compile_source("CustomVendor", CURRENT + CUSTOM, 0, [])
            compile_source("AlphaVendor", PRODUCER, 1, [])
            compile_source("AlphaCustomVendor", PRODUCER + CUSTOM, 1, [])
            compile_source("NewVendor", CURRENT, 2, [])
            compile_source("OldToNew", CLIENT, 2, [], "OldVendor")
            compile_source("CloneToNew", CLIENT, 2, DIAGNOSTIC, "CloneVendor")
            compile_source("CustomToNew", CLIENT, 2, [], "CustomVendor")
            compile_source("AlphaToNew", CLIENT, 2, DIAGNOSTIC, "AlphaVendor")
            compile_source("AlphaCustomToNew", CLIENT, 2, DIAGNOSTIC, "AlphaCustomVendor")
            compile_source("NewToNew", CLIENT, 2, DIAGNOSTIC, "NewVendor")
            # Old consumers cannot recognize future attributes. Explicit trust remains a real assumption.
            compile_source("NewToAlpha", CLIENT, 1, [], "NewVendor")
            compile_source("NewToOld", CLIENT, 0, [], "NewVendor")


if __name__ == "__main__":
    main(*(Path(arg).resolve() for arg in sys.argv[1:]))
