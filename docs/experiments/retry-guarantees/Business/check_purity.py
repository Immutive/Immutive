"""Optional offline check of Goals.cs against the Purity sources in this checkout.

Use the .NET 10 SDK compiler directly. This checks the analyzer and generated
attributes against the spike, without packaging or loading the NuGet product.
"""

from pathlib import Path
import os
import subprocess
import tempfile


HERE = Path(__file__).resolve().parent
SOURCE = HERE.parents[3] / "products/Purity/src/Immutive.Purity"


def main():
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
        (work / "Check.cs").write_text("[assembly: Immutive.Purity.PureByDefault]\n")
        check = [*compiler, "-analyzer:Purity.dll", "Check.cs"]
        subprocess.run([*check, "-out:Goals.dll", HERE / "Goals.cs"], cwd=work, env=env, check=True)
        print(f".NET SDK {version}, net10.0 reference pack {pack.name}, Purity from source")
        print("Goals.cs passed under PureByDefault")

        (work / "Clock.cs").write_text("""public readonly struct Clock
{
    public Clock() => Stamp = System.Environment.TickCount;
    public int Stamp { get; }
    public int Now => System.Environment.TickCount;
}
""")
        negative = subprocess.run([*check, "-out:Clock.dll", "Clock.cs"], cwd=work, env=env,
                                  text=True, stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
        diagnostics = sorted(negative.stdout.strip().splitlines())
        print(*diagnostics, sep="\n")
        expected = ["Clock.Clock", "Clock.Now"]
        if negative.returncode != 1 or len(diagnostics) != 2 or any(
                f"error PURE001: {name} reads Environment.TickCount." not in line
                for name, line in zip(expected, diagnostics)):
            raise SystemExit("Expected a clock dependency in both constructor and getter.")


if __name__ == "__main__":
    main()
