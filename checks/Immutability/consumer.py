"""Check opt-in and the difference between mutable and unknown in a real compiler host."""
from pathlib import Path
import re
import shutil
import subprocess
from tempfile import TemporaryDirectory

root = Path(__file__).resolve().parents[2] / "products" / "Immutability"
analyzer = root / "eng/poc-imm/Analyzer/bin/Release/netstandard2.0/Immutive.Immutability.Analyzers.dll"
with TemporaryDirectory() as tmp:
    work = Path(tmp)
    shutil.copy(root / "global.json", work)
    shutil.copy(analyzer, work)
    (work / "Check.csproj").write_text(f"""<Project Sdk="Microsoft.NET.Sdk">
        <PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup>
        <ItemGroup><Analyzer Include="{analyzer.name}" /></ItemGroup>
        </Project>""")
    (work / "Model.cs").write_text("""
using System;
using System.Collections.Generic;
sealed class ImmutableAttribute : Attribute {}
sealed record Ignored(int[] Data);
[Immutable] sealed record Good(int Count);
[Immutable] sealed record Unverified(IReadOnlyList<int> Data);
[Immutable] sealed record Writable(int[] Bytes);
[Immutable] sealed record Both(IReadOnlyList<int> Unknown, Writable Nested);
""")
    p = subprocess.run(["dotnet", "build", "-c", "Release", "--nologo"],
                       cwd=work, text=True, stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
    print(p.stdout)
    p.check_returncode()
    actual = set(re.findall(r"warning (IMM\d+): (\w+)", p.stdout))
    expected = {("IMM001", "Writable"), ("IMM001", "Both"), ("IMM002", "Unverified")}
    if actual != expected or "AD0001" in p.stdout:
        raise ValueError(actual)
    print("PASS real compiler, 5 models, 3 expected diagnoses")
