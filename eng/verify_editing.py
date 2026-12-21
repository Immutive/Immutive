"""Build a model and a separate app from the local packages, without repository project references."""
from pathlib import Path
from tempfile import TemporaryDirectory
import os
import shutil
import subprocess
import sys
from zipfile import ZipFile

from package_set import pack_set, ui_config, verify_hashes
from verify_matrix import TARGETS, launch

ROOT = Path(__file__).resolve().parents[1]


def report_binding_size(root):
    """Compare only Shipment update bindings. Shared model, UI and test steps are excluded."""
    def code(path):
        return [line.strip() for line in path.read_text(encoding="utf-8-sig").splitlines()
                if line.strip() and not line.strip().startswith("//")]

    calls = code(root / "Ui/Program.cs")
    source = code(root / "Domain/Shipment.cs")
    signature = next(i for i, line in enumerate(source) if line.startswith("public sealed record Shipment("))
    attributes = [line for line in source[:signature] if "GenerateStructureEdits" in line]
    manual_call = [line for line in calls if line.startswith("var manual = ManualShipment.Begin(")]
    generated_call = [line for line in calls if line.startswith("var generated = Shipment.StructureSchema.BeginEdit(")]
    if not attributes or not manual_call or not generated_call:
        raise ValueError("Recheck the scope of the Shipment binding comparison")
    manual = len(code(root / "Ui/ManualShipment.cs") + manual_call)
    generated = len(attributes + generated_call)
    print(f"Shipment update bindings only: {manual} handwritten vs {generated} with generation "
          f"({1 - generated / manual:.1%} fewer nonblank lines, excluding comments)")


def single_reference(root, env, version, config):
    # Validation and Editing are covered by the executable contracts. Compile the remaining
    # entry points independently: another project must not supply the generator transitively.
    for suffix in ("", ".Blazor", ".WinForms", ".Wpf"):
        folder = root / ("Probe" + suffix)
        folder.mkdir()
        platform = "-windows" if suffix in (".Wpf", ".WinForms") else ""
        targets = ";".join(target + platform for target in TARGETS)
        name = "Immutive.StructuralView" + suffix
        (folder / "Probe.csproj").write_text(f"""<Project Sdk="Microsoft.NET.Sdk">
<PropertyGroup><TargetFrameworks>{targets}</TargetFrameworks><EnableWindowsTargeting>true</EnableWindowsTargeting>
<Nullable>enable</Nullable><ImplicitUsings>enable</ImplicitUsings><TreatWarningsAsErrors>true</TreatWarningsAsErrors>
</PropertyGroup><ItemGroup><PackageReference Include="{name}" Version="[{version}]" /></ItemGroup></Project>""",
                                             encoding="utf-8")
        edit = ", GenerateStructureEdits" if suffix else ""
        expression = "Order.StructureSchema"
        if suffix:
            generic = "<,>" if suffix == ".Blazor" else ""
            expression = f"(Order.StructureSchema.BeginEdit(new Order(1)), typeof({name}.StructureEditor{generic}))"
        (folder / "Order.cs").write_text(f"""using Immutive.StructuralView;
[GenerateStructureSchema("orders"){edit}]
public sealed record Order(int Quantity)
{{
    public static object Probe() => {expression};
}}
""", encoding="utf-8")
        subprocess.run(["dotnet", "restore", "--configfile", config], cwd=folder, env=env, check=True)
        subprocess.run(["dotnet", "build", "--no-restore", "--disable-build-servers", "-c", "Release", "-m:1"],
                       cwd=folder, env=env, check=True)


def verify(packages, version, *args, invariants_version=None):
    with TemporaryDirectory() as tmp:
        root = Path(tmp)
        feed = root / "feed"
        shutil.copytree(packages, feed)
        blazor, = feed.glob("Immutive.StructuralView.Blazor.*.nupkg")
        with ZipFile(blazor) as archive:
            for asset in ("editor.css", "report.js", "grid.js"):
                source = ROOT / "src/StructuralView.Blazor/wwwroot" / asset
                if archive.read("staticwebassets/" + asset) != source.read_bytes():
                    raise RuntimeError(f"Unexpected Blazor asset: {asset}")
        env = dict(os.environ, NUGET_PACKAGES=str(root / "packages"))
        if (ROOT / "global.json").exists():
            shutil.copy(ROOT / "global.json", root)
        from verify_invariants import verify as verify_invariants
        verify_invariants(root, feed, version, env, invariants_version=invariants_version)
        for project, file, references in (
            ("ValidationContracts", "tests/ValidationContracts/Program.cs",
             f'<PackageReference Include="Immutive.StructuralView.Validation" Version="[{version}]" />'),
            ("Legacy", "examples/LegacyOrders/Order.cs", ""),
            ("Domain", "examples/EditingDomain/Shipment.cs",
             f'<PackageReference Include="Immutive.StructuralView.Editing" Version="[{version}]" />'),
            ("Consumer", "tests/EditingContracts/Program.cs", '<ProjectReference Include="../Domain/Domain.csproj" /><ProjectReference Include="../Legacy/Legacy.csproj" />')
        ):
            directory = root / project
            directory.mkdir()
            if project in ("ValidationContracts", "Consumer"):
                for source in (ROOT / file).parent.glob("*.cs"):
                    shutil.copy(source, directory)
            else:
                shutil.copy(ROOT / file, directory)
            if project == "ValidationContracts":
                shutil.copy(ROOT / "tests/UseCase.cs", directory)
                for resource in (ROOT / "tests/ValidationContracts").glob("*.resx"):
                    shutil.copy(resource, directory)
            elif project == "Domain":
                for resource in (ROOT / "examples/EditingDomain").glob("ShipmentText*.resx"):
                    shutil.copy(resource, directory)
                shutil.copy(ROOT / "examples/EditingDomain/ProductEditor.cs", directory)
                shutil.copy(ROOT / "examples/EditingDomain/CatalogEditor.cs", directory)
            elif project == "Consumer":
                shutil.copy(ROOT / "examples/ReflectionEditing/OrderEditor.cs", directory)
                shutil.copy(ROOT / "examples/EditingStorage/ShipmentFile.cs", directory)
            output = "Exe" if project in ("ValidationContracts", "Consumer") else "Library"
            (directory / (project + ".csproj")).write_text(f"""<Project Sdk="Microsoft.NET.Sdk">
<PropertyGroup><RootNamespace Condition="'{project}' == 'Domain'">EditingDomain</RootNamespace><TargetFrameworks>{";".join(TARGETS)}</TargetFrameworks><OutputType>{output}</OutputType>
<Nullable>enable</Nullable><ImplicitUsings>enable</ImplicitUsings><TreatWarningsAsErrors>true</TreatWarningsAsErrors>
</PropertyGroup><ItemGroup>{references}</ItemGroup></Project>""", encoding="utf-8")
        for app in ("ValidationContracts", "Consumer"):
            subprocess.run(["dotnet", "restore", app, "--source", feed], cwd=root, env=env, check=True)
            subprocess.run(["dotnet", "build", app, "--no-restore", "-c", "Release", "-m:1"],
                           cwd=root, env=env, check=True)
            for target in TARGETS:
                dll = root / app / "bin/Release" / target / f"{app}.dll"
                timings = ["--measure-grid", "--measure-conversions"] if app == "Consumer" and "--measure" in args else []
                subprocess.run([*launch(dll, target), *timings], cwd=root, env=env, check=True)
        from verify_editing_guide import check_guide
        check_guide(ROOT, root, feed, env)

        # Razor client consumes the packed library. Keep all Immutive packages on the local feed.
        ui = root / "Ui"
        ui.mkdir()
        shutil.copy(ROOT / "eng/ManualShipment.cs", ui)
        shutil.copy(ROOT / "eng/EditingRender.cs", ui / "Program.cs")
        shutil.copy(ROOT / "site/Playground/GeneratedEditorDemo.razor", ui)
        (ui / "Ui.csproj").write_text(f"""<Project Sdk="Microsoft.NET.Sdk.Razor">
<PropertyGroup><TargetFrameworks>{";".join(TARGETS)}</TargetFrameworks><Nullable>enable</Nullable>
<ImplicitUsings>enable</ImplicitUsings><TreatWarningsAsErrors>true</TreatWarningsAsErrors></PropertyGroup>
<PropertyGroup><OutputType>Exe</OutputType></PropertyGroup>
<ItemGroup><FrameworkReference Include="Microsoft.AspNetCore.App" /><ProjectReference Include="../Domain/Domain.csproj" />
<PackageReference Include="Immutive.StructuralView.Blazor" Version="[{version}]" />
</ItemGroup></Project>""", encoding="utf-8")
        config = ui_config(root)
        single_reference(root, env, version, config)
        subprocess.run(["dotnet", "restore", "Ui", "--configfile", config], cwd=root, env=env, check=True)
        subprocess.run(["dotnet", "build", "Ui", "--no-restore", "-c", "Release", "-m:1"],
                       cwd=root, env=env, check=True)
        for target in TARGETS:
            dll = ui / "bin/Release" / target / "Ui.dll"
            subprocess.run([*launch(dll, target, shared_framework="Microsoft.AspNetCore.App"), *args],
                           cwd=root, env=env, check=True)
        report_binding_size(root)


if __name__ == "__main__":
    with TemporaryDirectory() as folder:
        feed = Path(folder)
        version, hashes = pack_set(ROOT, feed)
        verify(feed, version, *sys.argv[1:])
        verify_hashes(feed, hashes)
