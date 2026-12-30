"""#483. Rebuild the cart with different package references in an isolated directory."""
from pathlib import Path
import os
import re
import subprocess
import sys
import tempfile
from xml.sax.saxutils import quoteattr


def except_packages(xml, *excluded):
    return "\n".join(line for line in xml.splitlines() if not any(
        f'Include="Immutive.{name}"' in line for name in excluded))


def check(directory, source, xml, mode, expect, env):
    directory.mkdir()
    (directory / "Cart.csproj").write_text(xml, encoding="utf-8")
    (directory / "Program.cs").write_text(source, encoding="utf-8")
    subprocess.run(["dotnet", "build", "-c", "Release", "-p:ImmutiveOptimize=" + mode],
                   cwd=directory, env=env, check=True)
    generated = "\n".join(f.read_text(encoding="utf-8-sig") for f in (directory / "obj").rglob("*.Editing.g.cs"))
    choices = (generated.count(".IndexedRows<"), generated.count(".Rows<"))
    reasons = [s for s in generated.splitlines() if s.startswith("// Optimize")]
    print(directory.name, choices, reasons, flush=True)
    if choices != (int(expect), int(not expect)):
        raise AssertionError("unexpected row binding")
    if directory.name == "mixed" and not any("Editing does not provide IndexedRows" in s for s in reasons):
        raise AssertionError("no mixed-version explanation")
    return subprocess.run(["dotnet", "bin/Release/net10.0/Cart.dll", "256", "--edit"],
                          cwd=directory, env=env, check=True, text=True, stdout=subprocess.PIPE,
                          input="2 42\n2 xxx\n3 6\n2 1\nu\nr\n\n").stdout


def main(feed, product):
    src = Path(__file__).resolve().parent / "Cart"
    source = (src / "Program.cs").read_text(encoding="utf-8")
    xml = (src / "Cart.csproj").read_text(encoding="utf-8")
    old = xml.replace("1.2.0-local.483", "1.1.0")
    mixed = old.replace("</ItemGroup>",
                        '<PackageReference Include="Immutive.StructuralView" Version="1.2.0-local.483" />\n  </ItemGroup>')
    readme = (product / "products/Optimize/README.ja.md").read_text(encoding="utf-8")
    guide = re.findall(r"```csharp\n(.*?)```", readme, re.S)[1]
    guide += "\npublic static class Entry { public static void Main() => System.Console.WriteLine(CartExample.Read()); }"
    with tempfile.TemporaryDirectory() as tmp:
        root = Path(tmp)
        env = dict(os.environ, NUGET_PACKAGES=str(root / "isolated"))
        (root / "NuGet.Config").write_text(
            '<configuration><packageSources><clear /><add key="local" value=' +
            quoteattr(str(feed.resolve())) + ' /></packageSources></configuration>', encoding="utf-8")
        expected = check(root / "v110", source, old, "explain", False, env)
        print(expected)
        if "Units 769" not in expected or expected.count("Pending input") != 3:
            raise AssertionError("unexpected baseline")
        for name, project, indexed in [("mixed", mixed, False), ("dev", xml, True),
                                       ("removed", except_packages(xml, "Optimize"), False), ("off", xml, False)]:
            mode = "off" if name == "off" else "explain"
            if check(root / name, source, project, mode, indexed, env) != expected:
                raise AssertionError(f"changed output for {name}")
        minimum = except_packages(xml, "Purity", "Invariants", "ValueCollections")
        if check(root / "guide", guide, minimum, "explain", True, env).strip() != "5":
            raise AssertionError("unexpected README output")


if __name__ == "__main__":
    main(Path(sys.argv[1]), Path(sys.argv[2]))
