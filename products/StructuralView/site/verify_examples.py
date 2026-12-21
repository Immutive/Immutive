"""Verify real consumer code before generating either language of the site."""
from collections import defaultdict
from difflib import unified_diff
from hashlib import sha256
import json
import os
import re
from pathlib import Path
import subprocess
import sys

SITE = Path(__file__).resolve().parent
ROOT = SITE.parent
REPORT = ROOT / "artifacts/playground-api"
CULTURES = ("en-US", "ja-JP")
PROJECTS = (("Scenarios", "site/Scenarios", "site/RunExamples"),
            ("Workflows", "examples/Workflows", "examples/Workflows"))


def read(path):
    def unique(pairs):
        row = dict(pairs)
        if len(row) != len(pairs):
            raise ValueError(f"Duplicate JSON key in {path}")
        return row

    return json.loads(path.read_text(encoding="utf-8-sig"), object_pairs_hook=unique)


def write(path, data):
    path.write_text(json.dumps(data, indent=2, ensure_ascii=False, sort_keys=True) + "\n", encoding="utf-8")


def run(*command):
    subprocess.run(command, cwd=ROOT, check=True)


def build():
    REPORT.mkdir(parents=True, exist_ok=True)
    # Use the same version as eng/qa/console_coverage.py. Instrument only the example consumers.
    # 通常の検査と同じ版で、掲載する利用側コードだけを計測する。
    tools = ROOT / "artifacts/playground-tools"
    tool = tools / ("coverlet.exe" if os.name == "nt" else "coverlet")
    if not tool.exists():
        run("dotnet", "tool", "install", "coverlet.console", "--version", "6.0.4", "--tool-path", tools)
    for name, source, project in PROJECTS:
        folder = ROOT / project
        for target in ("net10.0", "net11.0"):
            run("dotnet", "build", project, "-f", target, "-c", "Release", "-warnaserror")
            binary = folder / "bin/Release" / target / f"{folder.name}.dll"
            dest = REPORT / f"{name.lower()}-{target}.json"
            dest.unlink(missing_ok=True)
            if target == "net10.0":
                coverage = REPORT / f"{name}.coverage.json"
                coverage.unlink(missing_ok=True)
                run(tool, binary, "--target", "dotnet", "--targetargs", f'"{binary}" --check "{dest}"',
                    "--include-test-assembly", "--include", f"[{name}]*", "--exclude-assemblies-without-sources", "None",
                    "--format", "json", "--output", coverage)
            else:
                run("dotnet", binary, "--check", dest)
            # Exercise the optional culture used by the command shown beside each example.
            key = "35" if name == "Scenarios" else "pricing"
            for language, values in read(dest).items():
                output = subprocess.check_output(["dotnet", binary, key, "7", language], cwd=ROOT, encoding="utf-8")
                if output != values[key][6] + "\n":
                    raise ValueError(f"Check the Playground command for {language} {name} {key}.")
        # Reuse MSBuild's exact project inputs, including the target framework reference pack.
        with (REPORT / f"{name}.json").open("wb") as inputs:
            subprocess.run(["dotnet", "msbuild", source + "/" + name + ".csproj", "-nologo", "-t:Compile",
                            "-p:TargetFramework=net10.0", "-p:Configuration=Release", "-p:BuildProjectReferences=false",
                            "-getItem:ReferencePath,Compile", "-getProperty:DefineConstants,LangVersion"],
                           cwd=ROOT, check=True, stdout=inputs)
    run("dotnet", "run", "--project", "eng/PlaygroundApi", "-c", "Release")


def results(report=REPORT):
    result = {language: {} for language in CULTURES}
    for name, _, _ in PROJECTS:
        first, second = (read(report / f"{name.lower()}-net{n}.0.json") for n in (10, 11))
        for group in (first, second):
            if (set(group) != set(CULTURES) or not group["en-US"]
                    or group["en-US"].keys() != group["ja-JP"].keys()):
                raise ValueError(f"Check both languages of {name}.")
        for language, records in first.items():
            if records.keys() != second[language].keys():
                raise ValueError(f"Different .NET 10 and .NET 11 examples in {name} ({language})")
            for key, outputs in records.items():
                if (key in result[language] or not isinstance(outputs, list) or len(outputs) != 99
                        or not all(isinstance(out, str) and out.strip() for out in outputs)):
                    raise ValueError(f"Expected 99 results for {language} {key}.")
                if outputs != second[language][key]:
                    raise ValueError(f"Different .NET 10 and .NET 11 results for {language} {key}.")
                result[language][key] = outputs
    return result


def checkpoints(matrix):
    def snapshot(values):
        # Keep readable examples as well as a regression check on every allowed input.
        # 代表例は全文で読み比べ、範囲内の全入力を同じ順序で照合する。
        encoded = json.dumps(values, ensure_ascii=False, separators=(",", ":")).encode("utf-8")
        return {"7": values[6], "33": values[32], "sha256": sha256(encoded).hexdigest()}

    return {language: {key: snapshot(values) for key, values in cases.items()}
            for language, cases in matrix.items()}


def verify_results(matrix, expected):
    actual = checkpoints(matrix)
    if actual != expected:
        def lines(data):
            return json.dumps(data, ensure_ascii=False, sort_keys=True, indent=2).splitlines()
        diff = unified_diff(lines(expected), lines(actual), "site/expected.json", "actual", lineterm="")
        raise ValueError("Check the examples before accepting a changed result.\n" + "\n".join(diff)[:3000])


def coverage(report=REPORT):
    files = defaultdict(dict)
    for name, _, _ in PROJECTS:
        assembly = read(report / f"{name}.coverage.json")[name + ".dll"]
        for path, types in assembly.items():
            path = path.replace("\\", "/")
            relative = path.removeprefix("/_/").removeprefix(ROOT.as_posix() + "/")
            for methods in types.values():
                for method in methods.values():
                    for line, hits in method["Lines"].items():
                        at = int(line)
                        files[relative][at] = files[relative].get(at, 0) + hits
    return files


def published(examples, workflows, revision, outputs):
    """A consumer only counts when both its full source and its result are in the Playground."""
    pages = {f"site/Scenarios/Case{n:02}.cs": f"{n:02}" for n in range(1, len(examples) + 1)}
    # catalog.workflows already matched each key to its C# registration and guide link.
    # C# の登録とガイドで照合したファイル名を使い、キーからファイル名を推測しない。
    for item in workflows:
        path = item["Source"].partition(f"/blob/{revision}/")[2]
        if not re.fullmatch(r"examples/Workflows/\w+\.cs", path) or path.endswith("/Program.cs"):
            raise ValueError("Missing published workflow source.")
        pages[path] = item["Key"]
    sources = [item["Source"].partition(f"/blob/{revision}/")[2] for item in examples + workflows]
    if sources != list(pages) or set(pages.values()) != set(outputs):
        raise ValueError("Match every executed example to its published source and result.")
    return pages


def verify_api(members, hits, pages):
    """Resolve overloads in C# and check the executable source ranges reported by Coverlet."""
    if not members or not pages:
        raise ValueError("Missing public API or examples.")
    for file in pages:
        if not any(hits.get(file, {}).values()):
            raise ValueError(f"No execution evidence for {file}.")
    index = {}
    errors = []
    for member, record in members.items():
        found = {}
        for use in record["Uses"]:
            file, kind = use["File"], use["Kind"]
            if file not in pages:
                continue
            if kind in {"call", "constant", "callback"}:
                measured = hits[file]
                if kind != "callback" and use["Line"] in measured:
                    if measured[use["Line"]] <= 0:
                        continue
                elif not any(measured.get(line, 0) > 0 for line in range(use["Start"], use["End"] + 1)):
                    continue
            elif kind not in {"type", "attribute"}:
                raise ValueError(f"Unknown evidence for {member}: {kind}")
            found.setdefault(pages[file], (file, use["Line"]))
        if not found:
            errors.append(member)
        index[member] = (record["Signature"], found)
    if errors:
        raise ValueError("Add an example to the Playground for each missing public API:\n" + "\n".join(errors))
    return index


if __name__ == "__main__":
    if sys.argv[1:] != ["--record"]:
        raise SystemExit("Use python site/verify_examples.py --record to prepare a review copy.")
    # Deliberately do not change the approved file or the working tree.
    # CI の期待結果を上書きせず、レビュー用の候補を別に出力する。
    build()
    write(REPORT / "expected.json", checkpoints(results()))
