"""Run the local retention planner on synthetic data only."""
import argparse
from hashlib import sha256
import json
from pathlib import Path

if __package__:
    from .route import manifest, require
    from . import rc_retention as policy
else:
    from route import manifest, require
    import rc_retention as policy

PLANNER = "10a5bab2cea7174df3003968d5af381e6d47cf41c482a99db92a3db5f96d0426"


def rehearse(source=None):
    # Optional historical checkout is only read to verify the previously reported input.
    # Do not import or execute code from another repository.
    if source is not None:
        data = (source / "tools/rc_retention.py").read_bytes().replace(b"\r\n", b"\n")
        require(sha256(data).hexdigest() == PLANNER, "Historical planner differs")
    products = manifest()
    expected = {name: tuple(products[name]["packages"])
                for name in ("structuralview", "invariants", "valuecollections", "immutability")}
    require(policy.GROUPS == expected, "Review scope for new product or new group")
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
    parser.add_argument("path", type=Path, nargs="?", help="Optional historical organization checkout (hash check only)")
    print(json.dumps(rehearse(parser.parse_args().path)))
