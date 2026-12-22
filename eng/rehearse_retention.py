"""Run the organization's existing retention planner on synthetic data only."""
import argparse
from hashlib import sha256
import importlib.util
import json
from pathlib import Path
from tempfile import TemporaryDirectory

from route import manifest, require

PLANNER = "10a5bab2cea7174df3003968d5af381e6d47cf41c482a99db92a3db5f96d0426"


def rehearse(source):
    data = (source / "tools/rc_retention.py").read_bytes().replace(b"\r\n", b"\n")
    require(sha256(data).hexdigest() == PLANNER, "Review changed planner before testing")
    with TemporaryDirectory() as directory:
        file = Path(directory) / "simulation.py"
        file.write_bytes(data)
        spec = importlib.util.spec_from_file_location("simulation", file)
        policy = importlib.util.module_from_spec(spec)
        spec.loader.exec_module(policy)
    expected = {name: tuple(item["packages"]) for name, item in manifest().items()}
    require(policy.GROUPS == {k: v for k, v in expected.items() if k != "immutability"},
            "Review scope for new product or new group")
    # This private module has no registry client. Exercise one extra group only
    # in memory, leaving the organization's definition and permissions untouched.
    policy.GROUPS = expected
    summary = {}
    for name, packages in expected.items():
        for count in (9, 10, 11, 12):
            rows = {package: [dict(id=i * 100 + n, name=f"1.0.0-rc.{n}",
                                   created_at=f"2026-01-{n:02d}T00:00:0{i}Z")
                              for n in range(count, 0, -1)] for i, package in enumerate(packages)}
            result = policy.plan(name, rows)
            require(result == [(package, packages.index(package) * 100 + n, f"1.0.0-rc.{n}")
                               for n in range(1, count - 9) for package in reversed(packages)],
                    "Unexpected scope, count or order")
        summary[name] = dict(ids=len(packages), simulatedRemovals=len(result), generationsKept=10)
    return dict(groups=summary, cases=16, liveChanges=0, publication=False)


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("path", type=Path, help="Local checkout of the organization .github repository")
    print(json.dumps(rehearse(parser.parse_args().path)))
