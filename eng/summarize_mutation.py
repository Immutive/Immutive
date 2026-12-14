"""Summarize the bounded Stryker experiment without treating its score as a quality gate."""

from collections import Counter
import json
import os
from pathlib import Path


ROOT = Path(__file__).resolve().parents[1]
OUTPUT = ROOT / "artifacts/mutation"
EXPECTED_FILES = {"ImmutableListOperations.cs", "ImmutableLookupOperations.cs", "Sorting.cs"}
STATUSES = {"Killed", "Survived", "NoCoverage", "Timeout", "CompileError", "Ignored", "RuntimeError"}


def summarize(report: dict) -> dict:
    counts: Counter[str] = Counter()
    findings = []
    mutated_files = set()
    for name, file in report.get("files", {}).items():
        mutants = file.get("mutants", [])
        if mutants:
            if Path(name).name not in EXPECTED_FILES:
                raise ValueError(f"Unexpected mutation target: {name}")
            mutated_files.add(name)
        for mutant in mutants:
            status = mutant.get("status")
            if status not in STATUSES:
                raise ValueError(f"Unfinished or unknown mutation outcome: {status}")
            counts[status] += 1
            if status in {"Survived", "NoCoverage", "Timeout", "RuntimeError"}:
                findings.append({"file": name, "id": mutant["id"], "status": status,
                                 "mutator": mutant.get("mutatorName"),
                                 "location": mutant.get("location"),
                                 "replacement": mutant.get("replacement")})
    if not counts or not counts["Killed"] + counts["Survived"] + counts["Timeout"]:
        raise ValueError("Mutation run did not execute any testable mutants.")
    return {"schema_version": 1, "scope": sorted(mutated_files),
            "counts": dict(sorted(counts.items())), "total_mutants": counts.total(),
            "score_gate": "not configured: review the measured survivors and uncovered mutants",
            "findings": findings}


def main() -> None:
    reports = list(OUTPUT.rglob("mutation-report.json"))
    if len(reports) != 1:
        raise ValueError(f"Expected one mutation report, found {len(reports)}.")
    result = summarize(json.loads(reports[0].read_text(encoding="utf-8")))
    (OUTPUT / "summary.json").write_text(json.dumps(result, indent=2) + "\n", encoding="utf-8")
    lines = ["## Focused mutation results", "", "| Outcome | Mutants |", "| --- | ---: |"]
    lines += [f"| {status} | {count} |" for status, count in result["counts"].items()]
    lines += ["", "Targets: list ranges, representative lookup, and comparer validation.", "",
              "This measures a subset of runtime code. No score threshold is enforced yet.",
              "Survivors and uncovered mutants require review; timeouts are listed separately.", ""]
    markdown = "\n".join(lines)
    (OUTPUT / "summary.md").write_text(markdown, encoding="utf-8")
    print(markdown)
    if summary_path := os.environ.get("GITHUB_STEP_SUMMARY"):
        with Path(summary_path).open("a", encoding="utf-8") as summary:
            summary.write(markdown)


if __name__ == "__main__":
    main()
