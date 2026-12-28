"""Recount Linux source coverage from the pinned vc-parity measurement, offline."""
from datetime import datetime
import json
from pathlib import Path
import re
import subprocess
import sys
from tempfile import TemporaryDirectory
from xml.etree import ElementTree as ET

if __package__:
    from . import route
else:
    import route
    sys.path.insert(0, str(Path(__file__).resolve().parents[1]))

from products.ValueCollections.eng import coverage_summary as collector

require = route.require
PROJECT = "tests/Immutive.ValueCollections.Tests/Immutive.ValueCollections.Tests.csproj"
SCRIPT = "eng/coverage_summary.py"
REPORT = "coverage.cobertura.xml"


def snapshot(commit, root):
    """Read data blobs only. Never check out or execute the supplied revision."""
    def git(*args):
        result = subprocess.run(["git", "--no-lazy-fetch", "--no-replace-objects", *args],
                                cwd=route.ROOT, capture_output=True)
        require(not result.returncode, "Cannot read pinned coverage inputs from local Git objects")
        return result.stdout

    require(re.fullmatch(route.SHA, commit)
            and git("rev-parse", "--verify", commit + "^{commit}").decode().strip() == commit,
            "Expected the full measurement commit")
    tree = commit + ":" + route.ROOTS[route.VC]
    require(git("cat-file", "blob", tree + "/" + SCRIPT) == Path(collector.__file__).read_bytes(),
            "Pinned coverage reader differs from the trusted local reader")
    rows = git("ls-tree", "-rz", tree, "--", "src", "eng/coverage.runsettings", PROJECT, "global.json")
    for row in rows.decode().split("\0")[:-1]:
        metadata, name = row.split("\t", 1)
        if name.startswith("src/") and not name.endswith(".cs"):
            continue
        require(metadata.startswith("100644 blob ") and all(re.fullmatch(r"[\w-][\w.-]*", part)
                for part in name.split("/")), "Unexpected coverage input path or file mode")
        path = root / name
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_bytes(git("cat-file", "blob", metadata.split()[-1]))


def report(archive, directory, trx, root):
    """The TRX attachment and any byte-identical copies belong to one test directory."""
    deployment, = trx.findall("{*}TestSettings/{*}Deployment")
    entry, = trx.findall("{*}ResultSummary/{*}CollectorDataEntries/{*}Collector")
    link, = entry.findall("{*}UriAttachments/{*}UriAttachment/{*}A")
    attachment = directory + deployment.attrib["runDeploymentRoot"] + "/In/" + link.attrib["href"]
    names = sorted(name for name in archive.namelist() if name.endswith(REPORT))
    require(entry.get("uri") == "datacollector://microsoft/CoverletCodeCoverage/1.0"
            and attachment in names and len(names) == len(set(names))
            and all(name.startswith(directory) and name.endswith("/" + REPORT)
                    and all(re.fullmatch(r"[\w-][\w.-]*", part) for part in name.split("/")) for name in names),
            "Coverage files do not match the TRX attachment")
    paths = []
    for index, name in enumerate(names):
        path = root / f"{index}.xml"
        path.write_bytes(archive.read(name))
        paths.append(path)
    path, digest = collector.select_report(paths)
    times, = trx.findall("{*}Times")
    # VSTest can write seven fractional digits. Python 3.10 accepts up to six.
    start, finish = (datetime.fromisoformat(re.sub(r"(\.\d{6})\d", r"\1", times.attrib[k]))
                     for k in ("start", "finish"))
    with path.open("rb") as stream:
        timestamp = int(next(ET.iterparse(stream, events=("start",)))[1].attrib["timestamp"])
    require(start.tzinfo and finish.tzinfo and start <= finish
            and int(start.timestamp()) <= timestamp <= int(finish.timestamp()), "Coverage time outside TRX run")
    return path, digest, ["artifacts/" + name for name in names]


def same(actual, expected):
    # Python equality alone accepts JSON true as 1, and 0.0 as 0.
    return json.dumps(actual, sort_keys=True) == json.dumps(expected, sort_keys=True)


def verify(archive, trx, modern, summary):
    with TemporaryDirectory() as temp:
        root = Path(temp)
        directory = modern["test_results"].removeprefix("artifacts/").removesuffix("tests.trx")
        path, digest, names = report(archive, directory, trx, root)
        snapshot(modern["commit"], root)
        sdk = json.loads((root / "global.json").read_bytes(), object_pairs_hook=route.unique)["sdk"]
        require(re.fullmatch(r"\d+\.\d+\.\d+", sdk["version"]) and modern["dotnet_sdk"] == sdk["version"],
                "Unexpected .NET SDK for the measurement commit")
        measurement = dict(collector.configuration(root), dotnet_sdk=modern["dotnet_sdk"])
        require(measurement["target_framework"] == "net10.0", "Unexpected Linux test framework")
        expected = collector.read_report(path, root, measurement)

    # The parity workflow records measurements without supplying a coverage baseline.
    gate = dict(status="not configured (measurement only)", baseline=None, regressions=[])
    expected.update(commit=modern["commit"], working_tree_dirty=False, regression_gate=gate,
                    reports=names, report_sha256=digest,
                    test_run=dict(status="passed", exit_code=0, counters=modern["tests"]))
    require(same(summary, expected), "Coverage summary differs from the pinned inputs and XML")
    components = {k: {kind: value[kind] for kind in ("handwritten", "generated")}
                  for k, value in expected["components"].items()}
    require(all(metric["total"] for item in components.values() for metric in item["handwritten"].values()),
            "Missing handwritten coverage denominator")
    require(same(modern["coverage"], dict(status="measured", summary="artifacts/coverage-summary.json",
            details="artifacts/coverage-summary.md", components=components, regression_gate=gate)),
            "Verification differs from recounted coverage")
    return dict(report_sha256=digest, measurement=measurement, components=components)
