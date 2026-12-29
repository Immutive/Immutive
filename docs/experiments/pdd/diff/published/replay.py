"""Compare the README example using the actual release and a separately built candidate."""
import hashlib
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
from zipfile import ZipFile

# The GitHub release hash pinned by eng/floor.py.
RELEASE = "af53fd73c530ba2e5295454cf2cfee72e8179c63c3399ccd9127f3edb7703a0b"
HERE = Path(__file__).resolve().parent


def require(condition, detail):
    if not condition:
        raise ValueError(detail)


def check(root, official, candidate):
    require(hashlib.sha256(official.read_bytes()).hexdigest() == RELEASE, "Incorrect release")
    print("Immutive.Invariants.1.0.0.nupkg", RELEASE)
    with ZipFile(candidate) as archive:
        example = archive.read("README.md").decode().split("```csharp\n", 1)[1].split("```", 1)[0]
        tool = Path(archive.extract("tools/CompareInvariants.cs.txt", root))
    print("CompareInvariants.cs.txt", hashlib.sha256(tool.read_bytes()).hexdigest())
    require(example.count("start <= end") == 1, "Expected Window example")
    regression = root / "WindowRegression.cs"

    def run(*args, code=0, cache=root / "tool-cache"):
        result = subprocess.run(["dotnet", *args], cwd=root, text=True, stdout=subprocess.PIPE,
                                stderr=subprocess.STDOUT, env=dict(os.environ, NUGET_PACKAGES=str(cache)))
        require(result.returncode == code, (args, result.returncode, result.stdout))
        return result.stdout.strip()

    print("SDK", run("--version"))

    def build(name, package, strict=False, test=False):
        folder = root / name
        feed = folder / "feed"
        feed.mkdir(parents=True)
        shutil.copy(package, feed)
        project = folder / "App.csproj"
        template = (HERE.parent / "cost" / "Consumer.csproj.in").read_text(encoding="utf-8")
        project.write_text(template.replace("[VERSION]", "[1.0.0]"), encoding="utf-8")
        source = example.replace("start <= end", "start < end") if strict else example
        if test:
            shutil.copy(regression, folder)
            source = source.replace("var valid =", """
        try { InvariantRegression.Run(); }
        catch (InvalidOperationException e)
        {
            Console.WriteLine(e.Message);
            Environment.ExitCode = 3;
            return;
        }
        var valid =""")
        (folder / "Program.cs").write_text(source, encoding="utf-8")
        output = folder / "out"
        run("build", project, "--source", feed, "-o", output, "-c", "Release",
            "--disable-build-servers", cache=folder / "packages")
        with ZipFile(package) as archive:
            dll = "Immutive.Invariants.dll"
            require((output / dll).read_bytes() == archive.read(f"lib/net10.0/{dll}"), name)
        failed = strict and test
        result = run(output / "App.dll", code=3 if failed else 0)
        require(result == ("Invariant changed: global::@Window(0, 0)" if failed else "20\nOrder"), result)
        print(name, "runtime matched", repr(result))
        return output / "App.dll"

    before = build("release", official)
    strict = build("release-strict", official, True)
    fixed = build("candidate", candidate)
    for target, code in [(strict, 1), (fixed, 0)]:
        extra = ["--test", regression] if code else []
        report = run("run", "--file", tool, "--", before, target, "Window", *extra, code=code)
        print(report.replace(str(root), "<temp>"))
        require(("Newly rejected: Window(Start = 0, End = 0)" if code else "0 differences;") in report, report)
    build("replay-release", official, test=True)
    build("replay-release-strict", official, True, True)
    build("replay-candidate", candidate, test=True)


if __name__ == "__main__":
    with tempfile.TemporaryDirectory() as temp:
        check(Path(temp), Path(sys.argv[1]).resolve(), Path(sys.argv[2]).resolve())
