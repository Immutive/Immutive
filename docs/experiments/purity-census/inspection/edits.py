"""Repeat the product's Roslyn edit probe in fresh processes, varying launch order."""
import argparse
from hashlib import sha256
import json
import os
from pathlib import Path
import platform
from statistics import median
import sys
from tempfile import TemporaryDirectory

sys.path.insert(0, str(Path.cwd()))
from eng import performance as perf


def measure(root, baseline, candidate):
    perf.setup(root)
    runners, inputs = {}, {}
    for arm, file, version in (("baseline", baseline, "1.0.0-beta.3"), ("package", candidate, "1.0.0-beta.4")):
        runners[arm], inputs[arm] = perf.install(root, file, arm, version)
    result = dict(sdk=perf.SDK, system=platform.platform(), inputs=inputs,
                  processors=os.environ["DOTNET_PROCESSOR_COUNT"], groups=[])
    for size in [8, 128]:
        work = root / str(size)
        work.mkdir()
        # The edit probe creates its own in-memory compilation from these same files.
        source = perf.prepare(work, "package", size)
        samples = []
        for i in range(6):
            order = ["baseline", "package"] if i % 2 == 0 else ["package", "baseline"]
            pair = dict(order=order)
            for arm in order:
                run = json.loads(perf.run(root, runners[arm], source))
                edits = run["edits"]
                if (not run["precancelled"] or run["concurrent_snapshots"] != 4
                        or [x["clock"] for x in edits] != [True, False] * 3
                        or any(x["diagnostics"] != (size + 1 if x["clock"] else 0) for x in edits)):
                    raise ValueError("Edited diagnostics changed")
                pair[arm] = run
            samples.append(pair)
            print(size, i + 1, order, flush=True)
        summary = {}
        for metric in ("document_ms", "subsequent_build_ms", "document_allocated_bytes", "subsequent_build_allocated_bytes"):
            def values(arm):
                return [median(e[metric] for e in row[arm]["edits"]) for row in samples]
            old, new = values("baseline"), values("package")
            summary[metric] = dict(baseline=median(old), package=median(new),
                                   paired_percent=100 * (median(b/a for a, b in zip(old, new)) - 1),
                                   pairs_lower=sum(b < a for a, b in zip(old, new)))
        result["groups"].append(dict(size=size, summary=summary, samples=samples))
        print(json.dumps(summary), flush=True)
    for arm, file in (("baseline", baseline), ("package", candidate)):
        if inputs[arm]["package_sha256"] != sha256(file.read_bytes()).hexdigest():
            raise ValueError("Package changed during measurement")
    return result


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for name in ["baseline", "candidate", "output"]:
        parser.add_argument(name, type=Path)
    args = parser.parse_args()
    os.environ.update(DOTNET_PROCESSOR_COUNT="4", DOTNET_CLI_UI_LANGUAGE="en-US",
                      DOTNET_NOLOGO="1", DOTNET_CLI_TELEMETRY_OPTOUT="1", DOTNET_CLI_USE_MSBUILD_SERVER="0")
    with TemporaryDirectory() as path:
        output = measure(Path(path), args.baseline, args.candidate)
    with args.output.open("x", encoding="utf-8") as stream:
        json.dump(output, stream, indent=2)
        stream.write("\n")
