"""Render the IMO480 dependency edges in a Roslyn SARIF report as Markdown."""
import argparse
import json
from pathlib import Path
import re


def label(name):
    # Only generated IDs enter the graph syntax. Keep generic type arguments
    # legible without interpreting '<', quotes, entities or Markdown fences.
    def literal(char):
        if char.isalnum() or char in " ._,()":
            return char
        if "!" <= char <= "~":
            return chr(ord(char) + 0xFEE0)  # Fullwidth punctuation
        return f" U+{ord(char):04X} "

    return "".join(map(literal, name))


def graph(report):
    edges = set()
    for run in report["runs"]:
        for result in run.get("results", []):
            if result.get("ruleId") != "IMO480":
                continue
            parts = result["message"]["text"].split("|")
            if len(parts) != 3 or not re.fullmatch("[A-Za-z]+", parts[0]):
                raise ValueError("Expected an IMO480 message in the form kind|from|to")
            kind, source, target = parts
            if not source.strip() or not target.strip():
                raise ValueError("Expected two nonempty IMO480 names")
            edges.add((source, target, kind))

    if not edges:
        return "No IMO480 dependencies found."

    names = sorted({node for source, target, _ in edges for node in (source, target)})
    ids = {name: f"n{i}" for i, name in enumerate(names)}
    lines = ["```mermaid", "graph LR"]
    for name in names:
        lines.append(f'    {ids[name]}["{label(name)}"]')
    for source, target, kind in sorted(edges):
        lines.append(f"    {ids[source]} -->|{kind}| {ids[target]}")
    return "\n".join([*lines, "```"])


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("report", type=Path)
    args = parser.parse_args()
    try:
        print(graph(json.loads(args.report.read_text(encoding="utf-8-sig"))))
    except (OSError, ValueError, KeyError, TypeError) as error:
        parser.error(str(error))
