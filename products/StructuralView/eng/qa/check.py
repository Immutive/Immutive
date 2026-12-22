"""Reproducible checks on the implementation, separate from the shipped package."""
import argparse
import hashlib
import os
from pathlib import Path
import re
import shutil
import subprocess
import sys
import tempfile
from xml.etree import ElementTree as ET
from zipfile import ZipFile

from coverage_summary import summarize
from mutation import audit
from sensitivity import probe


HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[1]
ARTIFACTS = ROOT / "artifacts/qa"
TARGETS = ("net10.0", "net11.0")
SOLVER = "z3-4.12.1-x64-glibc-2.35"
SOLVER_SHA256 = "c5360fd157b0f861ec8780ba3e51e2197e9486798dc93cd878df69a4b0c2b7c5"


def run(*args, cwd=ROOT, log=None, **kwargs):
    print("$", *args, flush=True)
    if log is None:
        subprocess.run(args, cwd=cwd, check=True, **kwargs)
        return None
    with log.open("w", encoding="utf-8") as output:
        process = subprocess.run(args, cwd=cwd, stdout=output, stderr=subprocess.STDOUT, **kwargs)
    result = log.read_text(encoding="utf-8", errors="replace")
    if process.returncode:
        print(result)
        process.check_returncode()
    return result


def tool(directory, name, version):
    config = directory / "NuGet.Config"
    config.write_text('<configuration><packageSources><clear/>'
                      '<add key="nuget.org" value="https://api.nuget.org/v3/index.json"/>'
                      '</packageSources></configuration>', encoding="utf-8")
    flags = ["--allow-roll-forward"] if name == "dafny" else []
    run("dotnet", "tool", "install", name, "--version", version, "--tool-path", directory,
        "--configfile", config, *flags)
    return directory / name


def solver(directory):
    archive = directory / "z3.zip"
    run("curl", "--fail", "--silent", "--show-error", "--location", "--retry", "3",
        f"https://github.com/Z3Prover/z3/releases/download/z3-4.12.1/{SOLVER}.zip", "-o", archive)
    if hashlib.sha256(archive.read_bytes()).hexdigest() != SOLVER_SHA256:
        raise ValueError("Z3 のハッシュが一致しません。")
    binary = directory / "z3"
    with ZipFile(archive) as package:
        binary.write_bytes(package.read(f"{SOLVER}/bin/z3"))
    binary.chmod(0o700)
    return binary


def vectors(directory, out):
    dafny = tool(directory, "dafny", "4.11.0")
    z3 = solver(directory)
    run(dafny, "--version", log=out / "dafny-version.txt")
    run(z3, "--version", log=out / "z3-version.txt")
    for model, tables in (("Reordered", {"order": 65}), ("KeyedProjection", {"match": 256, "vis": 81})):
        # Keep generated C# and build output outside the test project's compile glob.
        source = directory / (model + ".dfy")
        shutil.copyfile(HERE / "formal" / source.name, source)
        if re.search(r"\b(assume|axiom|extern)\b|verify\s+false|decreases\s*\*", source.read_text(encoding="utf-8")):
            raise ValueError(f"検証を省略する指定があります {model}")
        run(dafny, "verify", "--solver-path", z3, source, cwd=directory, log=out / f"{model}-verify.txt")
        findings = run(dafny, "audit", source, cwd=directory, log=out / f"{model}-audit.txt")
        if "completed with 0 findings" not in findings:
            raise ValueError(findings)
        result = run(dafny, "run", "--target:cs", "--solver-path", z3, source,
                     cwd=directory, log=out / f"{model}-run.txt")
        for table, count in tables.items():
            rows = [line for line in result.splitlines() if line.startswith(f"SV_{table.upper()}|")]
            if len(rows) != count or len(set(rows)) != count:
                raise RuntimeError(f"{table} の期待値は {count} 件必要です。")
            print(f"{model} {table} {len(rows)}")
            (out / f"{table}.txt").write_text("\n".join(rows) + "\n", encoding="utf-8")


def check_trx(file, classes):
    results = ET.parse(file).findall(".//{*}UnitTestResult")
    if not results or any(r.get("outcome") != "Passed" for r in results):
        raise RuntimeError(f"未実行または失敗した検査があります {file}")
    for cls, expected in classes.items():
        found = sum(f".{cls}." in r.attrib["testName"] for r in results)
        if found < expected:
            raise RuntimeError(f"{cls} の実行記録が不足しています {found}/{expected} {file}")


def tests(target, out, formal):
    directory = out / target
    (directory / "session").mkdir(parents=True)
    env = dict(os.environ)
    env["VSTEST_ARTIFACTS_DIRECTORY"] = str(directory / "session")
    if formal:
        env["SV_ORACLE_DIR"] = str(out)
        args = ["--filter", "FullyQualifiedName~OracleChecks"]
        classes = {"OracleChecks": 3}
    else:
        env.pop("SV_ORACLE_DIR", None)
        args = ["--collect", "XPlat Code Coverage"]
        classes = {"OracleChecks": 3, "MutationChecks": 9, "QualityProperties": 1, "GeneratorChecks": 1}
    run("dotnet", "test", HERE / "Checks.csproj", "-c", "Release", "-f", target, "-warnaserror",
        "--logger", "trx;LogFileName=checks.trx", "--results-directory", directory, *args, env=env)
    check_trx(directory / "checks.trx", classes)
    if formal:
        run("dotnet", "run", "--project", ROOT / "tests/StructuralView.EngineRegression",
            "-c", "Release", "-f", target, env=env)
        return
    # The TRX logger also copies this attachment into its own In/ directory.
    report, = directory.glob("*/coverage.cobertura.xml")
    return summarize(report, target)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("mode", choices=["coverage", "formal", "mutation"])
    mode = parser.parse_args().mode
    home = ARTIFACTS / mode
    home.mkdir(parents=True, exist_ok=True)
    out = Path(tempfile.mkdtemp(prefix="run-", dir=home))
    print(f"検証結果 {out}", flush=True)
    with tempfile.TemporaryDirectory(dir=ARTIFACTS) as tmp:
        directory = Path(tmp)
        if mode == "mutation":
            audit(tool(directory, "dotnet-stryker", "5.2.0"), out)
        elif mode == "formal":
            vectors(directory, out)
            for target in TARGETS:
                tests(target, out, True)
        else:
            run(sys.executable, "-m", "unittest", "discover", "-s", HERE)
            summary = "\n".join(tests(target, out, False) for target in TARGETS)
            print(summary)
            (out / "summary.md").write_text(summary, encoding="utf-8")
            probe(directory, out, TARGETS)


if __name__ == "__main__":
    main()
