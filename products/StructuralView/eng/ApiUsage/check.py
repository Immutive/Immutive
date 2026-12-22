"""Run with python3 eng/ApiUsage/check.py. These tiny consumers are compiled but never executed."""
import csv
from pathlib import Path
import shutil
import subprocess
import tempfile

ROOT = Path(__file__).resolve().parents[2]
TOOL = ROOT / "eng/ApiUsage"


def project(root, path, code, *, product=False):
    folder = root / path
    folder.mkdir(parents=True)
    reference = "" if product else """
      <ItemGroup><ProjectReference Include="../../src/StructuralView/StructuralView.csproj" /></ItemGroup>"""
    name = "Immutive.StructuralView" if product else folder.name
    (folder / f"{folder.name}.csproj").write_text(f"""<Project Sdk="Microsoft.NET.Sdk">
      <PropertyGroup>
        <TargetFramework>net10.0</TargetFramework>
        <AssemblyName>{name}</AssemblyName>
      </PropertyGroup>{reference}
    </Project>""", encoding="utf-8")
    (folder / "Code.cs").write_text("using Immutive.StructuralView;\n" + code, encoding="utf-8")
    return folder


def check(root):
    shutil.copy(ROOT / "global.json", root)
    (root / "StructuralView.slnx").write_text("<Solution />", encoding="utf-8")
    project(root, "src/StructuralView", """
        namespace Immutive.StructuralView;
        public sealed class MarkerAttribute : System.Attribute { }
        internal class Hidden { public class Nested { public void Ignore() {} } }
        public sealed class Box<T> {
            public Box(T value) => Value = value;
            public T Value { get; set; }
            public T this[int index] => Value;
            public void Pick(T value) {}
            public void Pick(int index) {}
            public void Pick(string text, int index) {}
            public R Get<R>(R fallback) => fallback;
            public static implicit operator int(Box<T> box) => 0;
            public void Generated() {}
            public void Token() {}
            public void Never() {}
            private void PrivateMethod() {}
        }""", product=True)
    sample = project(root, "examples/Sample", """
        [Marker]
        class Sample {
            static void Example() {
                var box = new Box<string>("x");
                box.Pick(box.Value);
                System.GC.KeepAlive(new Box<string>[1, 1]);
                var item = box[0];
                int converted = box;
                System.Action<string, int> pointer = box.Pick;
                System.Linq.Expressions.Expression<System.Action> expression = () => box.Token();
                System.GC.KeepAlive(pointer);
                System.GC.KeepAlive(expression);
                System.Console.WriteLine(nameof(box.Never));
            }
        }""")
    (sample / "Auto.g.cs").write_text("""
        using Immutive.StructuralView;
        class Auto { static void Call(Box<string> box) => box.Generated(); }
    """, encoding="utf-8")
    project(root, "site/Scenarios", "class Use { static int Call(Box<string> box) => box.Get(12); }")
    project(root, "site/Playground.Tests", 'class Write { static void Call(Box<string> box) => box.Value = "y"; }')
    project(root, "tests/Unit", "class Read { static void Call(Box<string> box) => box.Pick(0); }")
    subprocess.run(["dotnet", TOOL / "bin/Release/net11.0/ApiUsage.dll"], cwd=root, check=True)
    with (root / "artifacts/api-usage/members.tsv").open(encoding="utf-8") as file:
        rows = list(csv.DictReader(file, delimiter="\t"))
    assert len(rows) == 13, rows
    for signature, expected, column in (
        ("Box`1::.ctor", "sample", "example"), ("::get_Value", "sample", "example"),
        ("::set_Value", "test-only", "test"), ("::get_Item", "sample", "example"),
        ("::Pick(!0)", "sample", "example"), ("::Pick(Int32)", "test-only", "test"),
        ("::Get``1", "sample", "site"), ("::op_Implicit", "sample", "example"),
        ("::Pick(String, Int32)", "other-only", "pointer"), ("::Token", "other-only", "token"),
        ("::Generated", "other-only", "generated"), ("MarkerAttribute::.ctor", "other-only", "attribute"),
        ("::Never", "none", ""),
    ):
        row, = [r for r in rows if signature in r["member"]]
        assert row["status"] == expected, row
        if expected == "other-only":
            assert row["other_evidence"] == column, row
        elif column:
            assert row[column].rsplit(":", 1)[0].endswith("/Code.cs"), row


if __name__ == "__main__":
    subprocess.run(["dotnet", "build", TOOL, "-c", "Release", "-warnaserror"], cwd=ROOT, check=True)
    with tempfile.TemporaryDirectory() as temporary:
        check(Path(temporary))
