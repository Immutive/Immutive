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
        # StructuralView still exercises the original contracts against its 1.0.0 dependency floor.
        floor = package == "Immutive.Invariants" and requested == "1.0.0"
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
  {"<DefineConstants>$(DefineConstants);INVARIANTS_1_0</DefineConstants>" if floor else ""}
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
            if standalone_only and not floor:
                # The opt-in file is intentionally absent from the library and from normal builds.
                with ZipFile(feed / f"{package}.{requested}.nupkg") as archive:
                    tool = archive.extract("tools/CompareInvariants.cs.txt", root)
                for target in TARGETS:
                    dll = app / "bin/Release" / target / f"{name}.dll"
                    check_analysis(root, env, tool, dll)
            add_attribute_collision(app, feed, env)
        check_diagnostics(app, build, env, standalone=package == "Immutive.Invariants", floor=floor)


def check_analysis(root, env, tool, dll):
    result = subprocess.run(["dotnet", "run", "--file", tool, "--", "--analyze", dll, "Limits",
                             "Left=1", "--change", "Left=3"], cwd=root, env=env, text=True,
                            stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
    expected = ("Complete: 4 inputs", "Accepted Right: 1..4", "Accepted Right: 3..4", "Newly rejected: 2 ")
    if result.returncode != 1 or not all(item in result.stdout for item in expected):
        raise ValueError(f"Unexpected analysis of {dll}: {result.stdout}")
    for left, status, expected_text in [
        (2, 0, "Witness: Left=2, Right=2"),
        (4, 1, "Conflict: Order"),
    ]:
        result = subprocess.run(["dotnet", "run", "--file", tool, "--", "--solve", dll, "Limits",
                                 f"Left={left}", "Right=1..2", "--minimum"], cwd=root, env=env, text=True,
                                stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
        if result.returncode != status or expected_text not in result.stdout.splitlines():
            raise ValueError(f"Unexpected search result for {dll}: {result.stdout}")
    print(f"Verified scoped analysis and search in the package against {dll.parent.name}", flush=True)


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


def check_diagnostics(app, build, env, *, standalone, floor=False):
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
    if standalone and not floor:
        # INV004 and INV005 were introduced after the 1.0.0 release.
        # Promote only for the package probes. Keep satisfiable controls in
        # a separate file so a false positive cannot replace a missed error.
        (app / ".editorconfig").write_text(
            "root = true\n[*.cs]\ndotnet_diagnostic.INV004.severity = error\n"
            "dotnet_diagnostic.INV005.severity = error\n", encoding="utf-8")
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
        # Separate methods may share a code. Check decisions at the integer limits
        # and the per-model analysis cap, including cases that must stay silent.
        order = (
            '[Invariant(nameof(Value), Code = "Limit")] static bool Lot(int x) => x >= 8;'
            '[Invariant(nameof(Value), Code = "Limit")] static bool Quota(int y) => 7 >= y;')
        queue = (
            '[Range(0,9)] public int Capacity { get; }'
            '[Invariant(nameof(Capacity),nameof(Value))] static bool Fits(int x,int y) => y <= x;'
            '[Invariant(nameof(Value))] static bool Min(int x) => x >= 8;'
            '[Invariant(nameof(Capacity))] static bool Cap(int x) => x <= 7;')
        cycle = (
            'public int A { get; } public int B { get; } public int C { get; }'
            '[Invariant(nameof(A),nameof(B))] static bool First(int a,int b) => a <= b;'
            '[Invariant(nameof(C),nameof(B))] static bool Second(int c,int b) => c >= b;'
            '[Invariant(nameof(C),nameof(A))] static bool Last(int c,int a) => c < a;')
        chain = (
            '[Range(0,1)] public int Left { get; } [Range(0,1)] public int Right { get; }'
            '[Invariant(nameof(Left),nameof(Value))] static bool Start(int a,int b) => a < b;'
            '[Invariant(nameof(Value),nameof(Right))] static bool End(int a,int b) => a < b;')
        extremes = (
            'public int X { get; } public int Y { get; }'
            '[Invariant(nameof(X))] static bool Top(int x) => x >= int.MaxValue;'
            '[Invariant(nameof(X),nameof(Y))] static bool Next(int x,int y) => x < y;')

        def at_limit(n):
            return "".join(f'[Invariant(nameof(Value))] static bool R{i}(int x) => x >= 8;'
                           for i in range(n - 1)) + '[Invariant(nameof(Value))] static bool Cap(int x) => x <= 7;'

        allowed = [
            order.replace("7 >=", "8 >="),
            queue.replace("x <= 7", "x <= 8"),
            cycle.replace("c < a", "c <= a"),
            chain.replace("Range(0,1)", "Range(0,2)"),
            extremes.replace("x < y", "x <= y"),
            at_limit(129),
            order.replace("x >= 8", "x + 0 >= 8"),
            order.replace("int x", "int? x").replace("int y", "int? y"),
            order.replace("x >= 8", "x == 8").replace("7 >= y", "y != 8"),
        ]
        for i, body in enumerate(allowed):
            sample = model(body, prop="public int? Value { get; }" if "int? x" in body else "public int Value { get; }")
            controls += "\n" + sample.replace("class Sample ", f"class Control{i} ")
        cases.update({
            "OrderConflict": ("INV005", model(order)),
            "CapacityConflict": ("INV005", model(queue)),
            "EqualConflict": ("INV005", model(queue.replace("y <= x", "y == x"))),
            "StrictChain": ("INV005", model(chain)),
            "StrictCycle": ("INV005", model(cycle)),
            "LastInt": ("INV005", model(extremes)),
            "FirstInt": ("INV005", model(extremes.replace(">= int.MaxValue", "<= int.MinValue").replace("x < y", "x > y"))),
            "ComparisonLimit": ("INV005", model(at_limit(128))),
        })
        (app / "Allowed.cs").write_text(
            "using Immutive.Invariants; using System.ComponentModel.DataAnnotations;\n"
            f"namespace Allowed;\n{controls}\n", encoding="utf-8")
        cases.update({
            "PartialName": ("INV001", model("public int Partial { get; }").replace(
                "Factory]", "Factory(GeneratePartial = true)]")),
            "PartialEvaluate": ("INV001", model("public int Evaluate { get; }").replace(
                "Factory]", "Factory(GeneratePartial = true)]")),
            "RuleNames": ("INV001", model("public int Input { get; }").replace(
                "Factory]", "Factory(GenerateRules = true)]")),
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
        })
    if standalone:
        cases.update({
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
