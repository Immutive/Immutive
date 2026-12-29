"""Run the checkout's Purity analyzer on the business rules with the .NET 10 SDK.

The negative control adapts the Purity Field test from #396. Inject a hidden
clock read into each Decide body in a temporary copy and check all four sites.
"""

import os
from pathlib import Path
import re
import subprocess
import tempfile


HERE = Path(__file__).resolve().parent
SOURCE = HERE.parents[2] / "products/Purity/src/Immutive.Purity"


def main():
    if not (SOURCE / "PurityAnalyzer.cs").is_file():
        raise SystemExit("Run the Purity check inside the Immutive checkout.")
    version = subprocess.check_output(["dotnet", "--version"], text=True).strip()
    if not version.startswith("10."):
        raise SystemExit("Select the .NET 10 SDK to run this check.")
    sdks = subprocess.check_output(["dotnet", "--list-sdks"], text=True)
    root = next(Path(line.split("[", 1)[1].rstrip("]")) for line in sdks.splitlines()
                if line.startswith(version + " ["))
    roslyn = root / version / "Roslyn/bincore"
    packs = root.parent / "packs/Microsoft.NETCore.App.Ref"
    pack = max((p for p in packs.glob("10.0.*") if p.name.split(".")[-1].isdigit()),
               key=lambda p: int(p.name.split(".")[-1]))
    refs = sorted((pack / "ref/net10.0").glob("*.dll"))
    compiler = ["dotnet", roslyn / "csc.dll", "-nologo", "-target:library", "-nullable:enable",
                "-warnaserror+", "-noconfig", "-nostdlib+", *(f"-reference:{r}" for r in refs)]

    with tempfile.TemporaryDirectory() as folder:
        work = Path(folder)
        env = dict(os.environ, DOTNET_CLI_UI_LANGUAGE="en")
        subprocess.run([*compiler, "-out:Purity.dll", f"-reference:{roslyn / 'Microsoft.CodeAnalysis.dll'}",
                        f"-reference:{roslyn / 'Microsoft.CodeAnalysis.CSharp.dll'}",
                        *sorted(SOURCE.glob("*.cs"))], cwd=work, env=env, check=True)
        (work / "Check.cs").write_text("global using System;\n[assembly: Immutive.Purity.PureByDefault]\n")
        check = [*compiler, "-analyzer:Purity.dll", "Check.cs", "-checked+"]
        business = HERE / "Examples/Business.cs"
        subprocess.run([*check, "-out:Business.dll", business], cwd=work, env=env, check=True)
        print(f".NET SDK {version}, net10.0 reference pack {pack.name}, Purity from source")
        print("Examples/Business.cs passed under PureByDefault")

        probe = "\n        if (global::System.Environment.TickCount == 0) return default;"
        injected, count = re.subn(r"\bDecide\([^()]*\)\s*\{", lambda match: match[0] + probe,
                                  business.read_text(encoding="utf-8"))
        expected = {"Edit", "Device", "Import", "Report"}
        if count != len(expected):
            raise SystemExit(f"Expected four Decide methods, found {count}")
        (work / "Injected.cs").write_text(injected, encoding="utf-8")
        negative = subprocess.run([*check, "-out:Injected.dll", "Injected.cs"], cwd=work, env=env,
                                  text=True, stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
        errors = negative.stdout.strip().splitlines()
        found = re.findall(r"error PURE001: (\w+)\.Decide reads Environment\.TickCount\.", negative.stdout)
        if negative.returncode != 1 or len(errors) != count or set(found) != expected:
            raise SystemExit(f"Expected PURE001 for each injected clock read.\n{negative.stdout}")
        print(f"Detected {count}/{count} hidden clock reads (PURE001).")


if __name__ == "__main__":
    try:
        main()
    except subprocess.CalledProcessError as error:
        # The compiler has already printed diagnostics. Omit its full reference list.
        raise SystemExit(error.returncode) from None
