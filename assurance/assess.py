"""Check a single evidence record against separately reviewed, version-specific rules."""
import argparse
from hashlib import sha256
import json
from pathlib import Path
import re
import sys
from zipfile import BadZipFile
from xml.etree.ElementTree import ParseError

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from assurance import evidence
from assurance.v1 import report as legacy
from eng.route import require, unique

RULES = {"schema", "kind", "package", "version", "commit", "stage", "package_sha256", "source_sha256",
         "profile", "revision", "required_checks", "metrics", "history_sha256", "reproduce"}
NOTE = {"metric", "reason", "impact", "tracking", "recheck", "reference"}


def pinned(path, digest):
    require(type(digest) is str and re.fullmatch("[a-f0-9]{64}", digest), "Expected SHA-256 digest")
    require(path.is_file() and not path.is_symlink(), "Expected a regular input file")
    raw = path.read_bytes()
    require(sha256(raw).hexdigest() == digest, "Input digest mismatch")
    return json.loads(raw, object_pairs_hook=unique)


def document(data, fields):
    require(type(data) is dict and data.keys() == fields and type(data["schema"]) is int
            and data["schema"] == 1, "Unexpected document fields or schema")


def read_rules(path, digest):
    rules = pinned(path, digest)
    if type(rules) is dict and "archive" in rules:
        document(rules, RULES | {"archive"})
        require(rules["archive"] is not None, "Empty archive rules")
    else:
        document(rules, RULES)
    legacy.check_profile(rules["profile"])
    legacy.check_profile(rules["revision"])
    checks = rules["required_checks"]
    require(type(checks) is list and checks and all(type(k) is str and k.strip() for k in checks)
            and len(set(checks)) == len(checks), "Expected unique required checks")
    require(type(rules["reproduce"]) is str and rules["reproduce"].strip(), "Missing reproduction steps")
    require(type(rules["metrics"]) is dict, "Expected metric rules")
    return rules


def compare(checked, rules, history):
    """Only the two original measured formats can supply a v1 measurement."""
    if rules["kind"] == "candidate-v1":
        require(not rules["metrics"] and rules["history_sha256"] is None and history is None,
                "Inventory has no measured metrics")
        return None
    require(history is not None and rules["metrics"], "Expected measured rules and prior history")
    prior = pinned(history, rules["history_sha256"])
    policy = {k: rules[k] for k in ("package", "profile", "metrics", "reproduce")}
    # compare validates the whole history (including corrections), units, thresholds
    # and missing current metrics. Never let a report compare against its own bytes.
    result = legacy.compare(checked, policy, prior, "local")
    require(all(e["report"]["package_sha256"] != checked["package_sha256"] for e in prior["entries"]),
            "Package cannot be its own baseline")
    return result


def annotations(path, digest, rules_sha256, comparison):
    """A reviewed annotation is scoped to the exact rules, input and prior history."""
    if path is None:
        require(digest is None, "Unexpected exceptions digest")
        return []
    data = pinned(path, digest)
    document(data, {"schema", "rules_sha256", "exceptions"})
    require(data["rules_sha256"] == rules_sha256, "Exception belongs to different rules or evidence")
    notes = data["exceptions"]
    require(comparison and type(notes) is list and notes, "Expected metric annotations")
    eligible = {m["name"] for m in comparison["metrics"] if m["status"] == "review"}
    for item in notes:
        require(type(item) is dict and item.keys() == NOTE
                and all(type(v) is str and v.strip() and v.isprintable() for v in item.values()),
                "Incomplete exception record")
        require(item["metric"] in eligible, "Duplicate exception or metric not awaiting review")
        eligible.remove(item["metric"])
    return notes


def assess(rules, rules_sha256, source, package, *, history=None, exceptions=None, exceptions_sha256=None):
    """Keep observations, comparisons and exceptions separate. Never grant publication."""
    plan = read_rules(rules, rules_sha256)
    expected = (plan["package"], plan["version"], plan["commit"])
    checked = evidence.verify(plan["kind"], source, package, expected, plan["source_sha256"],
                              archive=plan.get("archive"))
    require(checked["stage"] == plan["stage"] and checked["package_sha256"] == plan["package_sha256"],
            "Unexpected stage or package digest")
    results = legacy.by_key(checked["checks"], "id")
    for key in plan["required_checks"]:
        require(key in results and results[key]["status"] == "pass", f"Missing successful required check: {key}")
    comparison = compare(checked, plan, history)
    notes = annotations(exceptions, exceptions_sha256, rules_sha256, comparison)
    return dict(schema=1, rules_sha256=rules_sha256, profile=plan["profile"], revision=plan["revision"],
                required_checks=plan["required_checks"], history_sha256=plan["history_sha256"],
                evidence=evidence.view(plan["kind"], plan["source_sha256"], checked),
                comparison=comparison, exceptions=notes, exceptions_sha256=exceptions_sha256)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    for arg in ("rules", "source", "package"):
        parser.add_argument("--" + arg, type=Path, required=True)
    parser.add_argument("--rules-sha256", required=True)
    parser.add_argument("--history", type=Path)
    parser.add_argument("--exceptions", type=Path)
    parser.add_argument("--exceptions-sha256")
    try:
        result = assess(**vars(parser.parse_args()))
        print(json.dumps(result, indent=2, allow_nan=False))
    except (OSError, ValueError, BadZipFile, ParseError, KeyError, TypeError, OverflowError) as exc:
        parser.error(str(exc))
    return 1 if result["comparison"] and result["comparison"]["status"] == "fail" else 0


if __name__ == "__main__":
    sys.exit(main())
