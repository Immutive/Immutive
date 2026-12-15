"""Summarize scoped Stryker outcomes and retain excluded generated mutants separately."""

import argparse
from collections import Counter
import hashlib
import json
import os
from pathlib import Path


ROOT = Path(__file__).resolve().parents[1]
OUTPUT = ROOT / "artifacts/mutation"
EXPECTED_FILES = frozenset({"ImmutableListOperations.cs", "ImmutableLookupOperations.cs", "Sorting.cs",
                            "ValueEquality.cs", "OrderedMap.cs", "HashCache.cs",
                            "Builders.cs", "SpecializedBuilders.cs", "ValueSet.cs"})
STATUSES = {"Killed", "Survived", "NoCoverage", "Timeout", "CompileError", "Ignored", "RuntimeError"}
OUT_OF_SCOPE_STATUSES = {"Ignored", "CompileError"}


def outcome_counts(counts: Counter[str]) -> dict[str, int]:
    return {status: counts[status] for status in sorted(STATUSES)}


def source_fragment(source: str, location: dict | None) -> str | None:
    if not source or not location:
        return None
    start, end = location["start"], location["end"]
    lines = source.splitlines(keepends=True)
    first, last = start["line"] - 1, end["line"] - 1
    if first < 0 or last < first or last >= len(lines):
        raise ValueError("Mutant source location lies outside the embedded source.")
    if first == last:
        return lines[first][start["column"] - 1:end["column"] - 1]
    return lines[first][start["column"] - 1:] + "".join(lines[first + 1:last]) + lines[last][:end["column"] - 1]


def summarize(report: dict, *, expected_files: frozenset[str] = EXPECTED_FILES) -> dict:
    counts: Counter[str] = Counter()
    outside_counts: Counter[str] = Counter()
    findings = []
    scoped_files = {}
    outside_files = {}
    seen_targets = set()
    for name, file in report.get("files", {}).items():
        mutants = file.get("mutants", [])
        target = Path(name.replace("\\", "/")).name
        in_scope = target in expected_files
        if in_scope:
            seen_targets.add(target)
        per_file: Counter[str] = Counter()
        for mutant in mutants:
            status = mutant.get("status")
            if status not in STATUSES:
                raise ValueError(f"Unfinished or unknown mutation outcome: {status}")
            if not in_scope and status not in OUT_OF_SCOPE_STATUSES:
                raise ValueError(f"Active mutant outside the configured targets: {name}, mutant {mutant.get('id')}, {status}")
            per_file[status] += 1
            if not in_scope:
                outside_counts[status] += 1
                continue
            counts[status] += 1
            if status in {"Survived", "NoCoverage", "Timeout", "RuntimeError"}:
                findings.append({"file": name, "id": mutant["id"], "status": status,
                                 "mutator": mutant.get("mutatorName"),
                                 "location": mutant.get("location"),
                                 "original": source_fragment(file.get("source", ""), mutant.get("location")),
                                 "replacement": mutant.get("replacement"),
                                 "covered_by": mutant.get("coveredBy", [])})
        if mutants or in_scope:
            destination = scoped_files if in_scope else outside_files
            destination[name] = {"counts": outcome_counts(per_file), "total_mutants": per_file.total()}
    if missing := expected_files - seen_targets:
        raise ValueError(f"Mutation report is missing configured targets: {', '.join(sorted(missing))}.")
    if not counts or not counts["Killed"] + counts["Survived"] + counts["Timeout"]:
        raise ValueError("Mutation run did not execute any testable mutants.")
    combined = counts + outside_counts
    return {"schema_version": 2, "scope": sorted(scoped_files),
            "counts": outcome_counts(counts), "total_mutants": counts.total(),
            "files": dict(sorted(scoped_files.items())),
            "out_of_scope": {"allowed_statuses": sorted(OUT_OF_SCOPE_STATUSES),
                             "counts": outcome_counts(outside_counts), "total_mutants": outside_counts.total(),
                             "files": dict(sorted(outside_files.items())),
                             "note": "Generated records retained by Stryker outside the mutate filter; not tested target mutations."},
            "all_generated": {"counts": outcome_counts(combined), "total_mutants": combined.total()},
            "score_gate": "not configured: review the measured survivors and uncovered mutants",
            "findings": findings}


def main(argv: list[str] | None = None) -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--output", type=Path, default=OUTPUT, help="Directory containing the report; summaries are written here.")
    output = parser.parse_args(argv).output.resolve()
    reports = list(output.rglob("mutation-report.json"))
    if len(reports) != 1:
        raise ValueError(f"Expected one mutation report, found {len(reports)}.")
    result = summarize(json.loads(reports[0].read_text(encoding="utf-8")))
    result["report"] = str(reports[0].relative_to(output))
    result["report_sha256"] = hashlib.sha256(reports[0].read_bytes()).hexdigest()
    (output / "summary.json").write_text(json.dumps(result, indent=2) + "\n", encoding="utf-8")
    lines = ["## Focused mutation results", "", "| Outcome | In scope | Out of scope | All generated |", "| --- | ---: | ---: | ---: |"]
    lines += [f"| {status} | {count} | {result['out_of_scope']['counts'][status]} | {result['all_generated']['counts'][status]} |"
              for status, count in result["counts"].items()]
    lines += [f"| Total | {result['total_mutants']} | {result['out_of_scope']['total_mutants']} | {result['all_generated']['total_mutants']} |"]
    lines += ["", "Targets: list ranges, representative lookup, comparer validation, value equality, ordered storage, hash caching, builders, and persistent sets.", "",
              "This measures a subset of runtime code. No score threshold is enforced yet.",
              "Survivors and uncovered mutants require review; timeouts and errors are listed separately.",
              "Out-of-scope Ignored and CompileError records are retained as generated metadata, not as tested or detected target mutations.",
              "Active out-of-scope mutants and unfinished or unknown outcomes fail validation.", "",
              "### Target files", "", "| Source | Generated in scope | Killed | Survived |", "| --- | ---: | ---: | ---: |"]
    lines += [f"| `{Path(name.replace(chr(92), '/')).name}` | {file['total_mutants']} | {file['counts']['Killed']} | {file['counts']['Survived']} |"
              for name, file in result["files"].items()]
    lines += ["", "### Findings requiring review", ""]
    if not result["findings"]:
        lines.append("None reported in the configured targets.")
    for finding in result["findings"]:
        location = finding["location"] or {}
        line = location.get("start", {}).get("line", "?")
        lines += [f"- `{Path(finding['file'].replace(chr(92), '/')).name}:{line}` — {finding['status']}, mutant {finding['id']}, {finding['mutator']}."]
    lines += ["", "The JSON summary retains per-file excluded counts, original source, replacements, and coverage test IDs.", ""]
    markdown = "\n".join(lines)
    (output / "summary.md").write_text(markdown, encoding="utf-8")
    print(markdown)
    if summary_path := os.environ.get("GITHUB_STEP_SUMMARY"):
        with Path(summary_path).open("a", encoding="utf-8") as summary:
            summary.write(markdown)


if __name__ == "__main__":
    main()
