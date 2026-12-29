"""Compare five modes at one input budget on the same production assemblies."""
import argparse
import hashlib
import os
from pathlib import Path
import re
import subprocess

from collect import MODELS, previous

LIMIT = 4096


def versions(root):
    return {
        "previous": previous.compile_tool(root, "previous", root / "clean" / previous.TOOL),
        "candidate": previous.compile_tool(root, "candidate", root / "capture" / previous.TOOL)
    }


def modes(root, app, tools):
    yield "previous", tools["previous"], []
    current = tools["candidate"]
    yield "normal", current, []
    yield "explore", current, ["--explore"]
    for source in ("check", "verify"):
        directory = root / "traces" / app / source
        yield source, current, ["--inputs", directory]
        yield source + "+explore", current, ["--inputs", directory, "--explore"]


def compare(root, clean, app, model, label, tool, args, output):
    before = clean / app / "before" / (app + ".dll")
    after = clean / app / label / (app + ".dll")
    cmd = ["dotnet", tool, before, after, app + "." + model, "--limit", str(LIMIT), "--test", output, *args]
    p = subprocess.run(cmd, cwd=root, text=True, capture_output=True, timeout=120)
    match = re.search(r"Sampled (\d+) inputs; (\d+) differences; (\d+) representative", p.stdout)
    if p.stderr or not match:
        raise RuntimeError(p.stderr or p.stdout)
    count, differences, examples = map(int, match.groups())
    truncated = "Sample limit reached" in p.stdout
    status = 1 if differences else 2 if truncated else 0
    if (p.returncode != status or output.exists() != bool(differences) or not 0 < count <= LIMIT
            or bool(examples) != bool(differences) or label in ("before", "fixed") and differences):
        raise RuntimeError(p.stdout)
    witnesses = [line for line in p.stdout.splitlines()
                 if line.startswith(("Newly ", "Different violations", "  source:", "  before:", "  after:"))]
    return count, differences, examples, status, truncated, witnesses


def evaluate(root, tools):
    clean = root / "clean"
    to_recheck = {}
    for app, model in MODELS.items():
        labels = ["before", *(v[0] for v in previous.variants(app))]
        if app == previous.CONFIG:
            labels.append("fitted")
        for label in labels:
            print(f"\n{app}.{model} {label}", flush=True)
            baseline = None
            for name, tool, args in modes(root, app, tools):
                directory = clean / app / ("regression-" + name) / label
                directory.mkdir(parents=True)
                output = directory / "InvariantRegression.cs"
                sampled, differences, examples, status, capped, witnesses = compare(
                    root, clean, app, model, label, tool, args, output)
                code = output.read_bytes() if output.exists() else b""
                summary = (sampled, differences, examples, status, capped, code)
                if name == "previous":
                    baseline = summary
                elif name == "normal" and summary != baseline:
                    raise RuntimeError("Unrequested default behavior changed")
                test_id = "-"
                if code:
                    key = (app, label, code)
                    if key not in to_recheck:
                        to_recheck[key] = (f"T{len(to_recheck) + 1:02}", directory, witnesses)
                    test_id = to_recheck[key][0]
                origins = ",".join(line.split(": ", 1)[1] for line in witnesses if line.startswith("  source:"))
                print(f"  {name:15} sampled={sampled:4} diff={differences:3} examples={examples} "
                      f"exit={status} capped={int(capped)} test={test_id:3} {origins}".rstrip(), flush=True)
    print("\nGenerated regressions grouped by identical file within the same variant")
    for (app, label, code), (test_id, directory, witnesses) in to_recheck.items():
        print(test_id, app, label, "SHA256", hashlib.sha256(code).hexdigest(), flush=True)
        print(*witnesses, sep="\n")
        previous.recheck(clean, app, label, directory)
    print("Passed", len(to_recheck), "before/change/fixed regression checks")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("work", type=Path)
    root = parser.parse_args().work.resolve()
    os.environ.pop("IMMUTIVE_INPUTS", None)
    evaluate(root, versions(root))


if __name__ == "__main__":
    main()
