"""Check sites, families, cause and severity on both packages. Diagnostic order is concurrent."""
from collections import Counter
from pathlib import Path
import json
import re

here = Path(__file__).resolve().parent
families = {"Device", "Edit", "Import", "Report"}
observations = {}
for version in ('beta5', 'beta6'):
    lines = (here / (version + ".txt")).read_text().splitlines()
    if version == 'beta5':
        inputs = lines[0:1] + lines[2:4]
    if lines[0:1] + lines[2:4] != inputs or not lines[1].startswith(f"Immutive.Purity.1.0.0-beta.{version[-1]}.nupkg "):
        raise ValueError('Changed SDK or other inputs')
    data = {label: sorted(json.loads(text)) for label, text in (line.split(' ', 1) for line in lines[4:])}
    observations[version] = data
    current = version == "beta6"
    checks = {
        "original": 3, "original-clock": 1, "tuple": 0, "dll": 3, "source": 0 if current else 3,
        "source-clock": 1, "source-constructor": 1, "source-array": 3, "source-reference": 3,
        "source-default": 0 if current else 3, "source-throws": 2 if current else 3
    }
    if len(lines) != 4 + len(checks) or set(data) != checks.keys():
        raise ValueError('Missing or duplicate probes')
    for label, rule in checks.items():
        targets = ({"Extra"} if label in {"source-reference", "source-default"} else families) if rule else set()
        matches = Counter()
        for line in data[label]:
            match = re.fullmatch(r"(Rule|Decision)\.cs\(\d+,\d+\): error PURE00(\d): (?:Cannot verify )?(\w+)\.Decide .*", line)
            if not match or int(match[2]) != rule:
                raise ValueError(line)
            matches[match[3]] += 1
            expected = "Rule"
            if label == "source-constructor" or rule == 2:
                expected = "Decision"
            if match[1] != expected:
                raise ValueError(line)
            if rule == 1 and "Environment.TickCount" not in line:
                raise ValueError(line)
            if current and label in ("original", "dll") and "external storage of 'Decision'" not in line:
                raise ValueError(line)
            if current and label == "source-reference" and "'TEffect'" not in line:
                raise ValueError(line)
            if rule == 2 and "ArgumentException.ThrowIfNullOrWhiteSpace" not in line:
                raise ValueError(line)
        if matches != Counter(targets):
            raise ValueError((label, matches))
    print("PASS", version, len(data), "groups")
for label in ("original-clock", "source-clock", "source-constructor", "source-array"):
    if observations['beta5'][label] != observations['beta6'][label]:
        raise ValueError(f"{label} changed")
print("PASS unchanged clock and array diagnostics")
