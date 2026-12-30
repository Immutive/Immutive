"""Read local restore metadata only. No network or package execution."""
from pathlib import Path
import csv
import json
import sys
import xml.etree.ElementTree as ET


def rows(root):
    records = {}
    counts = {}
    tests = root / "tests"
    projects = sorted(root.glob("src/*/obj/project.assets.json")) + sorted(tests.glob("*/obj/project.assets.json"))
    if not all(tests / ("Umbraco.Tests." + kind) / "obj/project.assets.json" in projects
               for kind in ("UnitTests", "Integration")):
        raise ValueError("restore both test projects first")
    for path in projects:
        project = path.parents[1].name
        data = json.loads(path.read_text(encoding="utf-8-sig"))
        packages = {k: v for k, v in data["libraries"].items() if v["type"] == "package"}
        counts[project] = len(packages)
        for key, pkg in packages.items():
            if key not in records:
                directory = next(Path(base) / pkg["path"] for base in data["packageFolders"]
                                 if (Path(base) / pkg["path"]).is_dir())
                spec = ET.parse(next(directory.glob("*.nuspec")))
                license_tag = spec.find(".//{*}license")
                link = spec.findtext(".//{*}licenseUrl")
                if license_tag is None:
                    kind, label = ("url", link) if link else ("unknown", "")
                else:
                    kind = license_tag.get("type", "")
                    label = license_tag.text
                    if kind == "file" and not (directory / label).is_file():
                        raise FileNotFoundError(directory / label)
                source = spec.find(".//{*}repository")
                commit = source.get("commit", "") if source is not None else ""
                records[key] = (kind, label, commit, pkg["sha512"], [])
            if records[key][3] != pkg["sha512"]:
                raise ValueError("inconsistent package: " + key)
            records[key][-1].append(project)
    direct = {"Umbraco.Tests.UnitTests", "Umbraco.Tests.Integration"}
    print(len(projects), "projects,", len(records), "packages,",
          sum(bool(direct.intersection(fields[-1])) for fields in records.values()),
          "in test project assets,", {n: counts[n] for n in sorted(direct)}, file=sys.stderr)
    for key, (kind, label, commit, digest, users) in sorted(records.items()):
        yield key, kind, label, commit, digest, ",".join(users)


if __name__ == "__main__":
    writer = csv.writer(sys.stdout, delimiter="\t", lineterminator="\n")
    writer.writerow(["package/version", "metadata", "license", "repository_commit", "nuget_sha512", "projects"])
    writer.writerows(rows(Path(sys.argv[1])))
