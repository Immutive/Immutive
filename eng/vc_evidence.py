"""Match one ValueCollections nupkg and two original Actions archives against a pinned run."""
import argparse
from io import BytesIO
import json
from pathlib import Path
import re
from tempfile import TemporaryDirectory
from xml.etree import ElementTree as ET
from zipfile import BadZipFile, ZipFile

if __package__:
    from . import route, vc_hashes
else:
    import route, vc_hashes

require = route.require
LINUX, WINDOWS = "valuecollections-linux-evidence", "windows-compatibility"
PREFIX = {".github/workflows/vc-parity.yml": "", ".github/workflows/release-route.yml": "vc-consumers / "}


def source_record(source, expected, run, commit):
    raw = source.read_bytes()
    require(vc_hashes.digest(raw) == expected, "Source differs from the independently pinned digest")
    record = json.loads(raw, object_pairs_hook=route.unique)
    require(set(record) == {"repo", "id", "sha", "workflow", "event", "attempt", "conclusion", "jobs", "artifacts"},
            "Expected one pinned run record")
    require(record["repo"] == "Immutive/Immutive" and record["workflow"] in PREFIX
            and record["event"] == "workflow_dispatch" and record["conclusion"] == "success"
            and type(record["id"]) is int and record["id"] == run > 0 and record["sha"] == commit
            and re.fullmatch(route.SHA, commit) and commit.strip("0"), "Unexpected workflow or target")
    # The artifact listing identifies a run, not the attempt that produced each archive.
    require(type(record["attempt"]) is int and record["attempt"] == 1, "Unsupported run attempt")
    jobs, artifacts = record["jobs"], record["artifacts"]
    for rows in (jobs, artifacts):
        require(isinstance(rows, list) and all(type(row["id"]) is int and row["id"] > 0 for row in rows)
                and len(rows) == len({row["id"] for row in rows}) == len({row["name"] for row in rows}),
                "Missing or duplicate job or artifact identity")
    prefix = PREFIX[record["workflow"]]
    require({job["name"] for job in jobs} == {prefix + name for name in ("verify", "framework / windows", "compare")}
            and all(set(job) == {"id", "name", "attempt", "conclusion"}
                    and type(job["attempt"]) is int and job["attempt"] == 1 and job["conclusion"] == "success"
                    for job in jobs), "Expected three successful jobs from the first attempt")
    by_name = {row["name"]: row for row in artifacts}
    require({LINUX, WINDOWS} <= by_name.keys() <= {LINUX, WINDOWS, "verified-linux-input"}
            and all(set(row) - {"expiry"} == {"id", "name", "digest"} for row in artifacts),
            "Expected original Linux and Windows artifacts")
    return record, by_name


def archive(path, artifact):
    raw = path.read_bytes()
    require("sha256:" + vc_hashes.digest(raw) == artifact["digest"], "Archive differs from pinned artifact")
    return ZipFile(BytesIO(raw))


def read(archive, name):
    require(archive.namelist().count(name) == 1, f"Expected one {name}")
    return json.loads(archive.read(name), object_pairs_hook=route.unique)


def count(archive, location, reported, pattern):
    files = [name for name in archive.namelist() if name.lower().endswith(".trx")]
    require(len(files) == 1 and re.fullmatch(pattern, files[0])
            and location.replace("\\", "/") == "artifacts/" + files[0], "Expected one matching TRX")
    root = ET.fromstring(archive.read(files[0]))
    summaries = root.findall("{*}ResultSummary")
    counters = root.findall("{*}ResultSummary/{*}Counters")
    results = root.findall("{*}Results")
    tests = root.findall(".//{*}UnitTestResult")
    require(root.tag.rsplit("}", 1)[-1] == "TestRun" and len(results) == 1 and list(results[0]) == tests,
            "Unexpected TRX structure")
    require(len(summaries) == 1 and summaries[0].get("outcome") == "Completed"
            and len(counters) == 1 and counters[0].attrib == reported, "TRX summary differs from verification")
    require(tests and len({test.get("executionId") for test in tests}) == len(tests)
            and all(test.get("executionId") and test.get("outcome") == "Passed" for test in tests),
            "Missing, duplicate, failed or skipped test")
    totals = ("total", "executed", "passed")
    require(all(reported.get(k) == str(len(tests)) for k in totals)
            and all(v == "0" for k, v in reported.items() if k not in totals), "Incomplete TRX execution")
    return len(tests), root


def verify(source, source_sha256, run, commit, version, package, linux, windows, coverage=False):
    record, artifacts = source_record(source, source_sha256, run, commit)
    require(route.candidate_version(route.VC, version) and package.name == f"{vc_hashes.PACKAGE}.{version}.nupkg",
            "Unexpected package name or version")
    with archive(linux, artifacts[LINUX]) as left, archive(windows, artifacts[WINDOWS]) as right:
        lh, wh = read(left, "vc-hashes-linux.json"), read(right, "vc-hashes-windows.json")
        require(not vc_hashes.compare(lh, wh)["different"], "Different Linux and Windows inputs")
        raw = package.read_bytes()
        digest = vc_hashes.digest(raw)
        require(lh["hashes"]["package"] == digest, "Package differs from recorded input")
        with TemporaryDirectory() as temp:
            (Path(temp) / package.name).write_bytes(raw)
            require(vc_hashes.collect(Path(temp), "linux", commit) == lh, "Package contents differ from record")
        modern, probe, parity = (read(left, name + ".json") for name in ("verification", "quality-probe", "parity"))
        legacy = read(right, "legacy-verification.json")
        target = dict(package=vc_hashes.PACKAGE, version=version, commit=commit, package_sha256=digest)
        require(all(row.get(k) == v for row in (modern, probe, legacy) for k, v in target.items())
                and probe["samples"] and probe["metrics"], "Unexpected verification or measurement target")
        require(modern["mode"] == "full" and modern["working_tree_dirty"] is False
                and legacy["mode"] == "shared-input" and legacy["publication"] is False
                and legacy["tests"]["target"] == "net48"
                and modern["status"] == legacy["status"] == legacy["net10_consumer"] ==
                legacy["win_x64_trim_and_aot"] == "passed", "Unexpected verification mode or result")
        require(parity["commit"] == commit and parity["sha256"] == digest and parity["candidate"] == version
                and parity["publication"] is False and parity["linux_x64_trim_aot"] == "passed",
                "Unexpected Linux parity record")
        linux_count, trx = count(left, modern["test_results"], modern["tests"], r"test-results/run-[\w-]+/tests\.trx")
        windows_count, _ = count(right, legacy["tests"]["results"], legacy["tests"]["counters"],
                                 r"legacy-test-results/run-[\w-]+/framework-tests\.trx")
        result = dict(target, run=run, attempt=record["attempt"], workflow=record["workflow"],
                      source_sha256=source_sha256, job_tests=dict(linux=linux_count, windows=windows_count),
                      publication=False)
        if coverage:
            if __package__:
                from . import vc_coverage
            else:
                import vc_coverage
            result["linux_source_coverage"] = vc_coverage.verify(left, trx, modern, read(left, "coverage-summary.json"))
    return result


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    for name in ("source", "package", "linux", "windows"):
        parser.add_argument("--" + name, type=Path, required=True)
    for name in ("source-sha256", "commit", "version"):
        parser.add_argument("--" + name, required=True)
    parser.add_argument("--run", type=int, required=True)
    parser.add_argument("--coverage", action="store_true",
                        help="Also recount Linux source coverage. Requires the pinned Git objects locally.")
    args = parser.parse_args()
    try:
        print(json.dumps(verify(**vars(args))))
    except ValueError as error:
        parser.error(f"Cannot match evidence ({error})")
    except (OSError, KeyError, TypeError, AttributeError, ET.ParseError, BadZipFile) as error:
        parser.error(f"Missing or unreadable record ({type(error).__name__})")


if __name__ == "__main__":
    main()
