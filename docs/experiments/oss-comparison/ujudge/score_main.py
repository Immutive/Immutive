"""Summarize one frozen variant's TRX files, split by origin of the test."""
import argparse
from collections import Counter
from pathlib import Path
import xml.etree.ElementTree as ET

NEW = {
    23834: {"Cannot_Apply_Connect_Timeout_As_Command_Timeout"},
    23967: {
        "TryFindContent_Resolves_Published_Document_When_Unpublished_Document_Held_The_Same_Alias",
        "Unpublished_Document_Does_Not_Resolve_Via_Its_Former_Alias",
        "RebuildAllAliasesAsync_Ignores_Alias_For_Unpublished_Document",
        "InitAsync_Rebuilds_And_Flushes_Rows_When_Persisted_Rebuild_Value_Is_Outdated",
        "CreateOrUpdateAliasesAsync_Ignores_Alias_For_Unpublished_Culture",
    },
    24441: {
        "Can_Delete_With_Queued_Requests",
        "Request_For_Deleted_Webhook_Is_Removed_Without_Sending",
    },
}
INDEPENDENT = {23834: 6, 23967: 3, 24441: 2}
RETIRED = {
    "Can_Apply_Connect_Timeout_As_Command_Timeout_When_None_Configured",
    "Can_Apply_Connect_Timeout_As_Command_Timeout",
    "Can_Apply_Connect_Timeout_That_Shortens_Command_Timeout",
    "Cannot_Apply_Connect_Timeout_To_Sqlite_Connection_String",
    "no timeout keyword", "the Timeout synonym is deliberately not honoured",
    "unparseable connect timeout", "connect timeout of no limit",
    "command timeout wins", "command timeout of no limit wins",
}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("pr", type=int, choices=NEW)
    parser.add_argument("trx", type=Path, nargs="+")
    parser.add_argument("--original", action="store_true", help="unmodified parent before staging")
    args = parser.parse_args()
    counts = Counter()
    names = set()
    independent = 0
    bad = []
    observed = set()
    for file in args.trx:
        results = ET.parse(file).findall(".//{*}UnitTestResult")
        if not results:
            parser.error("empty run: " + str(file))
        for item in results:
            name = item.attrib["testName"]
            method = name.split("(", 1)[0].split(".")[-1]
            outcome = item.attrib["outcome"]
            key = item.attrib["testId"]
            if key in observed:
                parser.error("repeated result: " + name)
            observed.add(key)
            origin = "existing"
            if method.startswith("Independent501_"):
                origin = "independent"
                independent += 1
            elif args.original and args.pr == 23834 and (method in RETIRED or method in NEW[23834]):
                origin = "retired-or-replaced"
            elif method in NEW[args.pr]:
                names.add(method)
                origin = "upstream-replacement" if args.pr == 23834 else "upstream-added"
            counts[origin, outcome] += 1
            if outcome != "Passed":
                bad.append((origin, outcome, name))
    for (group, outcome), number in sorted(counts.items()):
        print(group, outcome, number)
    for row in bad:
        print(*row)
    if not args.original:
        if independent != INDEPENDENT[args.pr] or names != NEW[args.pr]:
            parser.error(f"check discovery: independent={independent}; missing={NEW[args.pr] - names}")
    if bad:
        raise SystemExit(1)


if __name__ == "__main__":
    main()
