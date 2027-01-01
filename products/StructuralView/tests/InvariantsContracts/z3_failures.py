"""Exercise the actual solver process boundary without depending on Z3 errors."""
import os
from pathlib import Path
import subprocess


def check_failures(tool: Path, dll: Path, work: Path):
    work = work.resolve()
    work.mkdir()
    (work / "z3.csproj").write_text("""<Project Sdk="Microsoft.NET.Sdk">
<PropertyGroup>
  <TargetFramework>net10.0</TargetFramework><OutputType>Exe</OutputType>
  <UseAppHost>true</UseAppHost><ImplicitUsings>enable</ImplicitUsings>
</PropertyGroup>
</Project>""", encoding="utf-8")
    # The valid model satisfies Relaxed. Even a correct answer must be
    # discarded if the process fails or produces unexpected output later.
    (work / "Program.cs").write_text(r"""
var mode = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "mode"));
while (Console.ReadLine() is string line)
{
    if (line.Contains("(get-info :name)")) Console.WriteLine("(:name \"Z3\")");
    if (line.Contains("(get-info :version)")) Console.WriteLine("(:version \"4.15.4\")");
    if (line.Contains("(check-sat)"))
    {
        if (mode == "silent") Thread.Sleep(30000);
        if (mode == "flood") Console.Error.Write(new string('x', 1024 * 1024));
        if (mode == "oversized") Console.Write(new string(' ', 1024 * 1024));
        Console.WriteLine(mode is "unknown" or "unsat" ? mode : "sat");
    }
    if (line.Contains("(get-value"))
    {
        var b = mode == "wrong" ? "00000000" : "1dcd6500";
        Console.WriteLine($"((x0 #x1dcd6500) (x1 #x{b}))");
    }
    if (line.Contains("(exit)")) break;
}
if (mode == "extra") Console.WriteLine("unsat");
if (mode == "stderr") Console.Error.WriteLine("failed");
return mode == "error" ? 3 : 0;
""", encoding="utf-8")
    folder = work / "solver stub"
    subprocess.run(["dotnet", "build", "-c", "Release", "-o", folder, "-p:NuGetAudit=false"],
                   cwd=work, check=True)
    exe = folder / ("z3.exe" if os.name == "nt" else "z3")
    for mode in ("valid", "unknown", "unsat", "wrong", "extra", "stderr", "error", "oversized", "flood", "silent"):
        (folder / "mode").write_text(mode, encoding="ascii")
        # If the stub says unsat even with no rules, no valid core exists.
        model = "Split" if mode == "unsat" else "Relaxed"
        command = ["dotnet", tool, "--solve", dll, model, "A=0..1000000000", "B=0..1000000000",
                   "--minimum", "--z3", exe, "--timeout-ms", "1000" if mode == "silent" else "5000"]
        result = subprocess.run(command, stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True, timeout=15)
        if mode == "valid":
            passed = result.returncode == 0 and "Witness: A=500000000, B=500000000" in result.stdout
        else:
            passed = result.returncode == 2 and not any(
                marker in result.stdout for marker in ("Conflict:", "Witness:", "Without ", "Minimum cardinality"))
        if mode == "flood":
            passed = passed and "stderr" in result.stdout
        if not passed:
            raise ValueError(f"Solver stub {mode}, exit {result.returncode}: {result.stdout[:1000]}")
