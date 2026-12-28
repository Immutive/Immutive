"""Rebuild in isolation. A failing negative test must report the expected diagnostic."""
import argparse
from collections import Counter
from hashlib import sha256
from itertools import zip_longest
import os
from pathlib import Path
import shutil
import subprocess
import tempfile

from cases import scenarios

ROOT = Path(__file__).resolve().parent
PACKAGE = "Immutive.Invariants.1.0.0.nupkg"
PACKAGE_HASH = "af53fd73c530ba2e5295454cf2cfee72e8179c63c3399ccd9127f3edb7703a0b"
SOUTHER_HASH = "ae99477b44a1cd2bee530af4ebf19c7cd43bd6d85cc5ea02a831771a99319d75"


def check_file(path, digest):
    if sha256(path.read_bytes()).hexdigest() != digest:
        raise ValueError(f"unexpected SHA-256 for {path}")


def run(*args, stdin="", fails=None):
    result = subprocess.run(args, input=stdin, capture_output=True, text=True)
    output = result.stdout + result.stderr
    if fails is None:
        if result.returncode == 0:
            return result.stdout
    elif result.returncode != 0 and fails in output:
        print(f"  rejected: {fails}")
        return
    raise RuntimeError(f"{args}: exit {result.returncode}, expected {fails or 'success'}\n{output}")


def compare(command):
    rows = list(scenarios())
    expected = [(row, line) for row, answers in rows for line in answers]
    inputs = "".join(row + "\n" for row, _ in rows)
    actual = run(*command, stdin=inputs).splitlines()
    for index, (pair, line) in enumerate(zip_longest(expected, actual), start=1):
        if pair is None or pair[1] != line:
            raise ValueError(f"output {index}: expected {pair}, got {line}")
    print(f"  {len(rows)} sessions, {len(actual)} observations",
          dict(Counter(line.split()[0] for line in actual)))


def change(source, old, new):
    if source.count(old) != 1:
        raise ValueError(f"need one occurrence of {old!r}")
    return source.replace(old, new)


def witness(command, requested, wrong):
    row = f"40 10 8 {requested}"
    actual = run(*command, stdin=row + "\n").strip()
    if actual != wrong:
        raise ValueError(f"expected mutant to give {wrong}, got {actual}")
    print(f"  compiled mutant: {row} -> {actual}")


def csharp(work, name):
    directory = work / name
    directory.mkdir()
    shutil.copy(ROOT / "Compare.csproj", work)
    source = (ROOT / name / "Allocation.cs").read_text()
    host = (ROOT / "Run.cs").read_text()

    def build(model=source, runner=host, fails=None):
        (directory / "Allocation.cs").write_text(model)
        (work / "Run.cs").write_text(runner)
        run("dotnet", "build", work / "Compare.csproj", "-c", "Release", "-p:Model=" + name,
            "--source", work.parent / "feed", "--no-incremental", "--nologo", fails=fails)
        return "dotnet", work / "bin/Release/net10.0/Compare.dll"

    print(name)
    compare(build())
    build(runner=host + "\n_ = new Allocation(40, 10, 0);\n", fails="CS0122")
    build(runner=change(host, '    Verdict.InsufficientStock => "InsufficientStock",', ""),
          fails="CS8509")
    if name == "plain":
        anchor = "    public static Allocation?"
        limit = change(source, anchor, "    private static bool PerOrder(int current) => current <= 20;\n\n" + anchor)
        limit = change(limit, "ValidQuantity(current) &&", "ValidQuantity(current) && PerOrder(current) &&")
        reason = "InsufficientStock"
    else:
        anchor = "    public (Verdict Verdict"
        rule = ("    [Invariant(nameof(Current))]\n"
                "    private static bool PerOrder(int current) => current <= 20;\n\n")
        limit = change(source, anchor, rule + anchor)
        reason = "InvalidQuantity"
    witness(build(limit), 21, reason + " 40 10 8")
    strict = change(source, "others + current <= stock", "others + current < stock")
    witness(build(strict), 30, "InsufficientStock 40 10 8")
    stale = change(source, "(Verdict.Accepted, next)", "(Verdict.Accepted, this)")
    witness(build(stale), 30, "Accepted 40 10 8")


def souther(work, cli):
    source = (ROOT / "souther/allocation.sou").read_text()
    runner = (ROOT / "souther/Run.java").read_text()
    model = work / "allocation.sou"
    host = work / "Run.java"
    classes = work / "classes"
    cp = os.pathsep.join(map(str, (classes, cli)))
    command = "java", "-cp", cp, "Run"

    def compile_model(content, fails=None):
        model.write_text(content)
        run(cli, "compile", "--lang", "en", "--warnings", "error", "-d", classes, model, fails=fails)

    def compile_host(content, fails=None):
        host.write_text(content)
        run("javac", "-J-Duser.language=en", "-d", classes, "-cp", cp, host, fails=fails)

    print("souther")
    compile_model(source)
    compile_host(runner)
    compare(command)
    compile_host(runner + "\nclass Probe { Allocation a = new Allocation(40, 10, 0); }\n",
                 fails="has private access in Allocation")
    compile_host(change(runner, '            case InsufficientStock s -> "InsufficientStock";', ""),
                 fails="does not cover all possible input values")
    anchor = "    invariant fits"
    compile_model(change(source, anchor, "    invariant perOrder = current <= 20\n" + anchor), "E2015")
    # In the same language, folding the rule into an existing clause loses that signal.
    compile_model(change(source, "current <= 100", "current <= 100 && current <= 20"))
    compile_host(runner)
    witness(command, 21, "InvalidQuantity 40 10 8")
    strict = change(source, "others + current <= stock", "others + current < stock")
    compile_model(strict)
    witness(command, 30, "InsufficientStock 40 10 8")
    stale = change(source, "state = next", "state = before")
    compile_model(stale)
    witness(command, 30, "Accepted 40 10 8")
    example = "\n" + (ROOT / "souther/boundary.example").read_text()
    compile_model(source + example)
    compile_model(stale + example, "E1905")


def measure():
    for file in ("plain/Allocation.cs", "invariants/Allocation.cs", "souther/allocation.sou",
                 "Run.cs", "souther/Run.java", "souther/boundary.example"):
        source = (ROOT / file).read_text()
        lines = sum(bool(line.strip()) for line in source.splitlines())
        print(f"{file}: {lines} nonblank lines, {len(''.join(source.split()))} nonspace characters")


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("package", type=Path, help=PACKAGE)
    args = parser.parse_args()
    cli = Path(shutil.which("souther") or "souther").resolve()
    check_file(cli, SOUTHER_HASH)
    check_file(args.package, PACKAGE_HASH)
    os.environ.update(DOTNET_CLI_TELEMETRY_OPTOUT="1", DOTNET_NOLOGO="1", DOTNET_CLI_UI_LANGUAGE="en")
    print("dotnet", run("dotnet", "--version").strip())
    print(run(cli, "--version").strip(), run("java", "--version").splitlines()[0])
    measure()
    with tempfile.TemporaryDirectory() as tmp:
        base = Path(tmp)
        os.environ["NUGET_PACKAGES"] = str(base / "cache")
        (base / "feed").mkdir()
        shutil.copy(args.package, base / "feed" / PACKAGE)
        for name in ("plain", "invariants", "souther"):
            work = base / name
            work.mkdir()
            if name == "souther":
                souther(work, cli)
            else:
                csharp(work, name)


if __name__ == "__main__":
    main()
