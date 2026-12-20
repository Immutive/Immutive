"""Local experiment only. All integration changes go into a temporary copy."""
import os
import sys
from pathlib import Path
from shutil import copytree, copy2, ignore_patterns
from subprocess import run, PIPE, STDOUT
from tempfile import TemporaryDirectory

here = Path(__file__).resolve().parent
root = here.parents[1]


def replace(path, old, new):
    text = path.read_text(encoding="utf8")
    if text.count(old) != 1:
        raise ValueError(f"Check integration against current main: {path} {old}")
    path.write_text(text.replace(old, new), encoding="utf8")


def integrate(src):
    validation = src / "StructuralView.Validation"
    replace(validation / "StructuralView.Validation.csproj", "<ItemGroup>", """<ItemGroup>
    <PackageReference Include="Immutive.Invariants" Version="0.0.1-spike252" />""")
    replace(validation / "Validation.cs",
            "if (method.GetCustomAttribute<StructureRuleAttribute>() is { } attribute)",
            """if (method.GetCustomAttribute<Immutive.Invariants.InvariantAttribute>() is { } invariant)
                found.Add(new(method, new StructureRuleAttribute(invariant.Members) { Code = invariant.Code },
                    method.GetParameters(), new(() => null)));
            else if (method.GetCustomAttribute<StructureRuleAttribute>() is { } attribute)""")
    generator = src / "StructuralView.Generator/StructureSchemaGenerator.Editing.cs"
    replace(generator, "var candidates = choices.Where(Suitable).ToArray();",
            """var candidates = choices.Where(Suitable).ToArray();
            var guarded = !factory && type.GetAttributes().Any(a =>
                a.AttributeClass?.ToDisplayString() == "Immutive.Invariants.GenerateInvariantFactoryAttribute");""")
    replace(generator, "candidates.Length != 1", "(!guarded && candidates.Length != 1)")
    replace(generator, "var method = candidates[0];", "var method = candidates.FirstOrDefault();")
    replace(generator, "var parameters = method.Parameters", "var parameters = guarded ? node.Members.ToArray() : method!.Parameters")
    replace(generator, "var call = factory ? owner + \".@\" + method.Name",
            'var call = guarded ? owner + ".Create(" : factory ? owner + ".@" + method!.Name')
    replace(generator, "parameters.Select(p => args[p])",
            'parameters.Select(p => guarded ? "@" + p.Symbol.Name + ": " + args[p] : args[p])')
    replace(src / "StructuralView.Editing/EditSession.cs", "catch (Exception ex) when (expected?.Invoke(ex) == true)",
            "catch (Exception ex) when (ex is Immutive.Invariants.InvariantException || expected?.Invoke(ex) == true)")


def build(project, action="build", failure=None):
    command = ["dotnet", action, project, "-c", "Release", "--disable-build-servers", "-m:1",
               "-p:NuGetAudit=false", f"-p:RestoreAdditionalProjectSources={feed}"]
    if project == "trial/Domain":
        command += ["--source", str(feed)]
    if action == "pack":
        command += ["-o", str(feed), "-p:Version=0.0.1-spike252"]
    result = run(command, cwd=work, stdout=PIPE, stderr=STDOUT, text=True)
    if failure:
        if result.returncode and "error " + failure + ":" in result.stdout:
            print("Rejected", failure, flush=True)
            return
        raise RuntimeError(result.stdout)
    if result.returncode:
        raise RuntimeError(result.stdout)
    print(project, action, "OK", flush=True)


with TemporaryDirectory() as folder:
    work = Path(folder)
    feed = work / "feed"
    feed.mkdir()
    # Isolate the unpublished package even when a previous experiment used the same version.
    os.environ["NUGET_PACKAGES"] = str(work / "packages")
    ignore = ignore_patterns("obj", "bin", "__pycache__")
    copytree(here, work / "trial", ignore=ignore)
    if "--standalone" not in sys.argv:
        for file in ("Directory.Build.props", "global.json", "LICENSE"):
            copy2(root / file, work)
        for relative in ("src", "tests/ValidationContracts"):
            copytree(root / relative, work / relative, ignore=ignore)
        for file in ("Directory.Build.targets", "UseCase.cs"):
            copy2(root / "tests" / file, work / "tests")
        integrate(work / "src")
    build("trial/Runtime", "pack")
    build("trial/Domain")
    output = work / "trial/Domain/bin/Release/net11.0"
    if list(output.glob("*StructuralView*.dll")):
        raise RuntimeError("Unexpected dependency")
    run(["dotnet", output / "Domain.dll"], check=True)
    if "--standalone" not in sys.argv:
        build("trial/Integration")
        run(["dotnet", work / "trial/Integration/bin/Release/net11.0/Integration.dll"], check=True)
        build("tests/ValidationContracts")
        run(["dotnet", work / "tests/ValidationContracts/bin/Release/net11.0/ValidationContracts.dll"], check=True)
    model = work / "trial/DeliveryWindow.cs"
    original = model.read_text(encoding="utf8")
    for before, after, error in [
        ("int Start { get; }", "int Start { get; init; }", "INV001"),
        ("int Start { get; }", "int Start { get; set; }", "INV001"),
        ("public int Start", "public DeliveryWindow() {} public int Start", "INV001"),
        ("public int Start", "public int[] Items { get; } public int Start", "INV001"),
        ("public int Start", "[System.ComponentModel.DataAnnotations.Required] public int Start", "INV002"),
        ("nameof(End)", '"Absent"', "INV002"),
        ("public int Start", "public static DeliveryWindow Bypass() => new(30, 20); public int Start", "INV003"),
        ("public int Start", "public static DeliveryWindow Bypass() => new DeliveryWindow(30, 20); public int Start", "INV003"),
    ]:
        model.write_text(original.replace(before, after), encoding="utf8")
        build("trial/Domain", failure=error)
    model.write_text(original, encoding="utf8")
    caller = work / "trial/Domain/Program.cs"
    source = caller.read_text(encoding="utf8")
    for attempt, error in [
        ("_ = new DeliveryWindow(30, 20);", "CS0122"),
        ("_ = DeliveryWindow.Create(10, 20) with { Start = 30 };", "CS0200"),
    ]:
        caller.write_text(source.replace("int[] bounds", attempt + "\nint[] bounds"), encoding="utf8")
        build("trial/Domain", failure=error)
