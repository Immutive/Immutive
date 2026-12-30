"""Exercise the packaged generators and analyzer, with no project references or shared NuGet cache."""
from pathlib import Path
import re
import shutil
import subprocess
from zipfile import ZipFile

from verify_matrix import TARGETS, launch

ROOT = Path(__file__).resolve().parents[1]


def verify(root, feed, version, env, *, standalone_only=False, invariants_version=None):
    for name, package in (("InvariantsContracts", "Immutive.Invariants"),
                          ("InvariantsEditingContracts", "Immutive.StructuralView.Editing")):
        if standalone_only and package != "Immutive.Invariants":
            continue
        requested = invariants_version if invariants_version and package == "Immutive.Invariants" else version
        app = root / name
        app.mkdir()
        for file in (ROOT / "tests" / name).iterdir():
            if file.suffix in (".cs", ".resx"):
                shutil.copy(file, app)
        (app / f"{name}.csproj").write_text(f"""<Project Sdk="Microsoft.NET.Sdk">
<PropertyGroup>
  <TargetFrameworks>{";".join(TARGETS)}</TargetFrameworks>
  <RootNamespace>{name}</RootNamespace><OutputType>Exe</OutputType>
  <Nullable>enable</Nullable><ImplicitUsings>enable</ImplicitUsings>
  <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
  <EmitCompilerGeneratedFiles>true</EmitCompilerGeneratedFiles>
</PropertyGroup>
<ItemGroup><PackageReference Include="{package}" Version="[{requested}]" /></ItemGroup>
</Project>""", encoding="utf-8")
        subprocess.run(["dotnet", "restore", "--source", feed], cwd=app, env=env, check=True)
        build = ["dotnet", "build", "--no-restore", "--disable-build-servers", "-c", "Release", "-m:1"]
        subprocess.run(build, cwd=app, env=env, check=True)
        for target in TARGETS:
            output = app / "bin/Release" / target
            subprocess.run(launch(output / f"{name}.dll", target), cwd=app, env=env, check=True)
            if package == "Immutive.Invariants":
                if list(output.glob("Immutive.StructuralView*.dll")):
                    raise ValueError("Unexpected StructuralView dependency in standalone application")
                factory, = (app / "obj/Release" / target).rglob("DeliveryWindow.*.Factory.g.cs")
                code = factory.read_text(encoding="utf-8-sig")
                creation = "new global::DeliveryWindow("
                if code.count(creation) != 1 or code.index("return false;") > code.index(creation):
                    raise ValueError("Construct exactly once, after rejecting invalid input")
        if package == "Immutive.Invariants":
            check_mapped_restore(root, feed, requested, env)
            add_attribute_collision(app, feed, env)
        check_diagnostics(app, build, env, standalone=package == "Immutive.Invariants")


def check_mapped_restore(root, feed, version, env):
    """Keep an existing dependency on its own feed across cold restores."""
    app = root / "Meter"
    existing = app / "existing"
    existing.mkdir(parents=True)
    (app / "packages").mkdir()
    shutil.copy(feed / f"Immutive.Invariants.{version}.nupkg", app / "packages")
    with ZipFile(existing / "Units.1.0.0.nupkg", "w") as package:
        package.writestr("Units.nuspec", """<package><metadata><id>Units</id><version>1.0.0</version>
<authors>Test</authors><description>Test units</description></metadata></package>""")
        package.writestr("build/Units.props", """<Project><PropertyGroup>
<DefineConstants>$(DefineConstants);UNITS</DefineConstants></PropertyGroup></Project>""")
    (app / "Directory.Packages.props").write_text(f"""<Project>
<PropertyGroup><ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally></PropertyGroup>
<ItemGroup><PackageVersion Include="Units" Version="1.0.0" />
<PackageVersion Include="Immutive.Invariants" Version="{version}" /></ItemGroup></Project>""", encoding="utf-8")
    (app / "Meter.csproj").write_text(f"""<Project Sdk="Microsoft.NET.Sdk">
<PropertyGroup><TargetFramework>{TARGETS[0]}</TargetFramework><OutputType>Exe</OutputType></PropertyGroup>
<ItemGroup><PackageReference Include="Units" />
<PackageReference Include="Immutive.Invariants" /></ItemGroup></Project>""", encoding="utf-8")
    (app / "Program.cs").write_text("""using Immutive.Invariants;
#if !UNITS
#error Missing the existing package
#endif
return Reading.Create(100).Percent == 100 && !Reading.TryCreate(101, out _, out _) ? 0 : 1;
[GenerateInvariantFactory] public sealed partial class Reading {
    [System.ComponentModel.DataAnnotations.Range(0, 100)] public int Percent { get; }
}
""", encoding="utf-8")
    source = '<add key="invariants" value="./packages" />'
    mapping = '<packageSource key="invariants"><package pattern="Immutive.Invariants" /></packageSource>'
    for file in ("README.md", "README.ja.md"):
        guide = (ROOT / "src/Immutive.Invariants" / file).read_text(encoding="utf-8")
        if source not in guide or mapping not in guide:
            raise ValueError(f"Check the mapped source in {file}")
    config = app / "NuGet.Config"
    for attempt in ("unmapped", "first", "repeat"):
        config.write_text(f"""<configuration>
<packageSources><clear/><add key="existing" value="existing" />{source}</packageSources>
<packageSourceMapping><packageSource key="existing"><package pattern="Units" /></packageSource>
{'' if attempt == 'unmapped' else mapping}</packageSourceMapping></configuration>""", encoding="utf-8")
        cold = dict(env, NUGET_PACKAGES=str(root / attempt))
        result = subprocess.run(["dotnet", "restore", "--force", "--configfile", config], cwd=app, env=cold,
                                stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True)
        if attempt == "unmapped":
            if not result.returncode or not re.search(r"NU1100:.*Immutive\.Invariants", result.stdout):
                raise RuntimeError(result.stdout)
        elif result.returncode:
            raise RuntimeError(result.stdout)
        else:
            subprocess.run(["dotnet", "run", "--no-restore"], cwd=app, env=cold, check=True)


def add_attribute_collision(app, feed, env):
    # Inaccessible homonyms in a reference must not disable INV003 (NewInside etc.)
    # or INV002 (Orphan). Compile once for the oldest TFM, after the clean install.
    shadow = app.parent / "AttributeCollision"
    shadow.mkdir()
    (shadow / "Collision.csproj").write_text(f"""<Project Sdk="Microsoft.NET.Sdk">
<PropertyGroup><TargetFramework>{TARGETS[0]}</TargetFramework></PropertyGroup>
</Project>""", encoding="utf-8")
    (shadow / "Attributes.cs").write_text("""namespace Immutive.Invariants;
internal sealed class InvariantAttribute : System.Attribute {}
internal sealed class GenerateInvariantFactoryAttribute : System.Attribute {}
""", encoding="utf-8")
    subprocess.run(["dotnet", "build", "--disable-build-servers", "-m:1", "-c", "Release",
                    "--source", feed], cwd=shadow, env=env, check=True)
    (app / "Directory.Build.targets").write_text(f"""<Project>
<ItemGroup>
  <Reference Include="Collision" HintPath="../AttributeCollision/bin/Release/{TARGETS[0]}/Collision.dll" />
</ItemGroup>
</Project>""", encoding="utf-8")


def check_diagnostics(app, build, env, *, standalone):
    # One file per scenario so an unrelated error cannot satisfy a negative check.
    def model(body="", prop="public int Value { get; }", kind="class"):
        return f"""[GenerateInvariantFactory] public sealed partial {kind} Sample {{
            [Range(0, 9)] {prop}
            {body}
        }}"""

    cases = {
        "NewInside": ("INV003", model("public static Sample Bypass() => new Sample(-1);")),
        "ImplicitNew": ("INV003", model("public static Sample Bypass() => new(-1);")),
        "Bypass.Designer": ("INV003", model("public static Sample Bypass() => new(-1);")),
        # The declaration alone looks like an auto-property. A getter in the other part
        # could return -2 after Create(2) checked the range 0..9.
        "PartialGetter": ("INV001", model(prop="public partial int Value { get; }",
                                           body="public partial int Value { get => -field; }")),
        "DynamicNew": ("INV003", model("public static Sample Bypass(dynamic x) => new Sample(x);")),
    }
    if standalone:
        # Promote only for the package probes. Keep satisfiable controls in
        # a separate file so a false positive cannot replace a missed error.
        (app / ".editorconfig").write_text(
            "root = true\n[*.cs]\ndotnet_diagnostic.INV004.severity = error\n", encoding="utf-8")
        controls = model(
            "[Range(10, 20)] public int Requested { get; }"
            "[Range(9, 9)] public int Bound { get; }"
            "[Invariant(nameof(Value))] static bool Boundary(int n) => n >= 9;"
            "const int Imported = 9;"
            "[Invariant(nameof(Value))] static bool WithName(int n) => n > Imported;"
            "[Invariant(nameof(Value))] static bool Arithmetic(int n) => n + 1 > 9;"
            "[Invariant(nameof(Value), nameof(Requested))] static bool Reverse(int x, int y) => x <= y;"
            "[Invariant(nameof(Bound))] static bool Same(int n) => n == 9;"
            "[Invariant(nameof(Bound))] static bool Exact(int n) => 9 == n;")
        (app / "Allowed.cs").write_text(
            "using Immutive.Invariants; using System.ComponentModel.DataAnnotations;\n"
            f"namespace Allowed;\n{controls}\n", encoding="utf-8")
        cases.update({
            "Slots": ("INV004", model(
                "[Invariant(nameof(Value))] static bool Above(int n) => ((n > 9));")),
            "Shipment": ("INV004", model(
                "[Range(10, 20)] public int Requested { get; }"
                "[Invariant(nameof(Requested), nameof(Value))] static bool Fits(int x, int y) => x <= y;")),
            "SinglePoint": ("INV004", model(
                "[Range(9, 9)] public int Bound { get; }"
                "[Invariant(nameof(Bound))] static bool Different(int n) => n != 9;")),
            "CheckOrder": ("INV004", model(
                "[Invariant(nameof(Value))] static bool TooSmall(int n) => 0 > n;")),
            "MissingResource": ("INV002", model().replace("Factory]", "Factory(ResourceType = null)]")),
            "OpenResource": ("INV002", model().replace("Factory]", "Factory(ResourceType = typeof(List<>))]")),
            "NewOutside": ("CS0122", model() + " class Use { Sample Make() => new Sample(-1); }"),
            "With": ("CS0200", model(kind="record") + " class Use { Sample Copy(Sample s) => s with { Value = -1 }; }"),
            "PublicValidate": ("CS0117", model() + " class Use { void Test() => Sample.Validate(0); }"),
            "Init": ("INV001", model(prop="public int Value { get; init; }")),
            "PrivateSet": ("INV001", model(prop="public int Value { get; private set; }")),
            "Constructor": ("INV001", model("private Sample() {}")),
            "Primary": ("INV001", "[GenerateInvariantFactory] public sealed partial record Sample(int Value);"),
            "Field": ("INV001", model("public int State;")),
            "Array": ("INV001", model(prop="public int[] Value { get; }")),
            # A read-only view can alias a list. Immutable storage alone cannot certify its elements.
            "MutableList": ("INV001", model("public List<global::DeliveryWindow>? Windows { get; }")),
            "ReadOnlyView": ("INV001", model("public IReadOnlyList<global::DeliveryWindow>? Windows { get; }")),
            "MutableElement": ("INV001", model("public System.Collections.Immutable.ImmutableArray<Line> Lines { get; }") +
                               " public sealed class Line { public int Quantity { get; set; } }"),
            # Even a collection of validated children is outside the current factory contract.
            "ValidatedElements": ("INV001", model(
                "public System.Collections.Immutable.ImmutableArray<global::DeliveryWindow> Windows { get; }")),
            "UnvalidatedChild": ("INV001", model("public Child? Detail { get; }") +
                                 " public sealed class Child { public int Count { get; set; } }"),
            "SelfCopy": ("INV001", model("public Sample? Parent { get; }", kind="record")),
            "ChildFlow": ("INV001", model("[System.Diagnostics.CodeAnalysis.NotNull] "
                                "public global::DeliveryWindow? Extra { get; }")),
            "NullableChildRule": ("INV002", model("public global::DeliveryWindow? Extra { get; }"
                                "[Invariant(nameof(Extra))] static bool Valid(global::DeliveryWindow d) => true;")),
            "Lookalike": ("INV001", model("public Guid Id { get; }") +
                          " public struct Guid { public object? State; }"),
            "NullableStruct": ("INV001", model("public Custom? Extra { get; }") +
                              " public struct Custom { public object? State; }"),
            "NullableRule": ("INV002", model("public DateOnly? Day { get; }"
                            "[Invariant(nameof(Day))] static bool Valid(DateOnly day) => true;")),
            "EnumRule": ("INV002", model("public Kind? Option { get; }"
                        "[Invariant(nameof(Option))] static bool Valid(int? option) => true;") +
                        " public enum Kind { One }"),
            "NullableRange": ("INV002", model(prop="public decimal? Value { get; }")),
            "Overlap": ("INV001", "[System.Runtime.InteropServices.StructLayout("
                        "System.Runtime.InteropServices.LayoutKind.Explicit)]"
                        "[GenerateInvariantFactory] public sealed partial class Sample {"
                        "[field:System.Runtime.InteropServices.FieldOffset(0)] [Range(0,9)] public int A { get; }"
                        "[field:System.Runtime.InteropServices.FieldOffset(0)] public int B { get; } }"),
            "Overload": ("INV002", model("[Invariant(nameof(Value))] static bool Valid(int x) => x > 0;"
                         "[System.Runtime.CompilerServices.OverloadResolutionPriority(1)]"
                         "static bool Valid(object x) => true;")),
            "PropertyFlow": ("INV001", model(prop="[System.Diagnostics.CodeAnalysis.NotNull] public string? Name { get; }")),
            "GetterFlow": ("INV001", model(prop="public string Name { [return:System.Diagnostics.CodeAnalysis.MaybeNull] get; }")),
            "Conflict": ("INV001", model("public static void TryCreate() {}")),
            "Missing": ("INV002", model('[Invariant("Other")] static bool Check(int x) => true;')),
            "Instance": ("INV002", model("[Invariant(nameof(Value))] bool Check(int x) => true;")),
            "Duplicate": ("INV002", model('[Invariant("Value", "Value")] static bool Rule(int a, int b) => true;')),
            "Unsupported": ("INV002", model(prop="[Required] public int Value { get; }")),
            "Exclusive": ("INV002", "[GenerateInvariantFactory] public sealed partial class Sample {"
                          "[Range(0, 9, MinimumIsExclusive = true)] public int Value { get; } }"),
            "Orphan": ("INV002", 'class Sample { [Invariant("X")] static bool Check(int x) => true; }'),
        })
    else:
        # The Core analyzer must also reach a client referencing only Editing.
        # TreatWarningsAsErrors turns its warning into an error in this client.
        cases["PartialSchema"] = ("SVGEN006",
            'using Immutive.StructuralView; '
            'class Sample { void Check(StructureSchema<Sample> schema, StructureField<Sample, int> field) '
            '{ schema.Select(field).Select(field); } }')
        cases["ConflictingResources"] = ("INV002",
            "[Immutive.StructuralView.StructureDisplayResource(typeof(Other))] " +
            model().replace("Factory]", "Factory(ResourceType = typeof(Text))]") +
            " class Text {} class Other {}")
        cases["MixedRules"] = ("SVGEN005",
            '[Immutive.StructuralView.GenerateStructureSchema("mixed")] '
            '[GenerateInvariantFactory] public sealed partial class Sample {'
            'public int X { get; } public int Y { get; }'
            '[Invariant(nameof(X)), Immutive.StructuralView.StructureRule(nameof(Y))]'
            'static bool Valid(int x) => x > 0; }')
    for name, (_, source) in cases.items():
        (app / f"{name}.cs").write_text(
            "using Immutive.Invariants; using System.ComponentModel.DataAnnotations;\n"
            f"namespace Rejected.{name};\n{source}\n", encoding="utf-8")
    expected = {(app / f"{name}.cs", code) for name, (code, _) in cases.items()}
    for target in TARGETS:
        # ErrorsOnly avoids MSBuild repeating every error in the summary.
        result = subprocess.run([*build, "-f", target, "--tl:off", "-clp:ErrorsOnly;DisableConsoleColor"],
                                cwd=app, env=dict(env, DOTNET_CLI_UI_LANGUAGE="en-US"),
                                stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True)
        verify_errors(app, target, result, expected)
        print(f"{app.name} {target}: rejected {len(cases)} invalid examples", flush=True)


def verify_errors(app, target, result, expected):
    # Rejecting these two models also leaves their non-nullable properties uninitialized.
    # この 2 例では生成を拒否すると非 null のプロパティが未初期化になる。
    optional = {(file, "CS8618") for file, code in expected
                if code == "INV001" and file.name in ("Array.cs", "GetterFlow.cs")}
    missing = expected.copy()
    unexpected = []
    for line in result.stdout.splitlines():
        match = re.match(r"(.+\.cs)\(\d+,\d+\): error (\w+):", line.strip())
        if match:
            diagnostic = (app / match[1], match[2])
            if diagnostic in missing:
                missing.remove(diagnostic)
            elif diagnostic in optional:
                optional.remove(diagnostic)
            else:
                unexpected.append(line)
        elif re.search(r"\berror\b|\b(?:AD0001|CS8784|CS8785)\b", line):
            # Compiler, analyzer and build failures can lack a source location.
            unexpected.append(line)
    if result.returncode != 1 or missing or unexpected:
        raise RuntimeError(f"{target}: missing diagnostics {missing}, unexpected {unexpected}\n{result.stdout}")
