"""Shared C# 7.3-compatible analyzer probes for actual package consumers."""

from __future__ import annotations

from pathlib import Path
import re


VALID_CASES = """using System;
using System.Collections;
using System.Collections.Generic;
using Immutive.ValueCollections;

internal readonly struct ExternalNumberCollection : IValueCollection<int>
{
    public ExternalNumberCollection(int item) { Item = item; }
    public int Item { get; }
    public int Count { get { return 1; } }
    public IEnumerator<int> GetEnumerator()
        => ((IEnumerable<int>)new[] { Item }).GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

internal static class AnalyzerValidCases
{
    internal static bool ExplicitEquality(IValueList<int> left, IValueList<int> right)
        => object.Equals(left, right) || object.ReferenceEquals(left, right);
    internal static bool NullComparison(IValueList<int> value) => value == null;
    internal static bool ConcreteOperator(ValueArray<int> left, ValueArray<int> right) => left == right;
    internal static bool OrdinaryBoxing(int left, int right) => (object)left == (object)right;
}
"""

MISUSES = {
    "InterfaceComparison.cs": """using Immutive.ValueCollections;
internal static class InterfaceComparison
{
    internal static bool Compare(IValueList<int> left, IValueList<int> right) => left == right;
}
""",
    "BoxedComparison.cs": """internal static class BoxedComparison
{
    internal static bool Compare(ExternalNumberCollection left, ExternalNumberCollection right)
        => (object)left == (object)right;
}
""",
}


def write_valid_cases(work: Path) -> None:
    (work / "AnalyzerValidCases.cs").write_text(VALID_CASES, encoding="utf-8")


def write_misuses(work: Path) -> set[str]:
    for name, source in MISUSES.items():
        (work / name).write_text(source, encoding="utf-8")
    return set(MISUSES)


def verify_rejected_misuses(output: str, returncode: int, expected_files: set[str]) -> None:
    """Require a VC001 in every probe file, with no unrelated compiler/analyzer error."""
    errors = set(re.findall(r"\berror ([A-Z]+\d+)\b", output))
    locations = {
        location.strip().replace("\\", "/").rsplit("/", 1)[-1]
        for location in re.findall(r"(?m)^(.+?)\(\d+,\d+\):\s*error VC001\b", output)
    }
    if returncode == 0 or errors != {"VC001"} or locations != expected_files:
        raise ValueError(
            "Packed analyzer must reject every misuse with VC001 only; "
            f"exit={returncode}, errors={sorted(errors)}, "
            f"files={sorted(locations)}, expected={sorted(expected_files)}."
        )
