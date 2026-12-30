"""Install judge fixtures into a disposable copy after recording each submission."""
import argparse
import hashlib
from pathlib import Path
import subprocess

BASE = "86abc3528df6d54fe7d89bc295d6e931ccb5f0d0"
REF = "a5b7e0dac1f70c0318e72bcbc6f21c9ccd17f1c1"
UNIT = "tests/Umbraco.Tests.UnitTests/"
UPSTREAM = {
    UNIT + "Umbraco.Core/Configuration/Models/Validation/ScheduledPublishingSettingsValidatorTests.cs",
    UNIT + "Umbraco.Infrastructure/BackgroundJobs/Jobs/ScheduledPublishingJobTests.cs",
    UNIT + "Umbraco.Infrastructure/Services/DistributedJobServiceTests.cs",
    "tests/Umbraco.Tests.Integration/Umbraco.Infrastructure/Services/DistributedJobServiceTests.cs",
}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("source", type=Path, help="local git object store")
    parser.add_argument("copy", type=Path, help="disposable evaluation copy")
    parser.add_argument("--independent-only", action="store_true")
    parser.add_argument("--replace-adapted-fixture", action="store_true",
                        help="replace a submission's existing job fixture in the disposable copy only")
    args = parser.parse_args()
    root = args.copy.resolve(strict=True)
    if root == args.source.resolve(strict=True):
        parser.error("use a separate copy")

    def git(*opts):
        return subprocess.check_output(["git", "-C", str(args.source), *opts])

    if git("log", "-1", "--format=%P", REF).decode().strip() != BASE:
        parser.error("wrong parent")
    for name in ("LICENSE.md", "NOTICES.txt"):
        if not (root / name).is_file() or (root / name).read_bytes() != git("show", BASE + ":" + name):
            parser.error("notice missing or changed: " + name)
    changed = set(git("diff", "--name-only", BASE, REF, "--", "tests").decode().splitlines())
    if changed != UPSTREAM:
        parser.error("unexpected test paths")
    files = {UNIT + "PilotAcceptance.cs": Path(__file__).with_name("PilotAcceptance.cs").read_bytes()}
    if not args.independent_only:
        files.update({name: git("show", REF + ":" + name) for name in sorted(UPSTREAM)})
    for name, data in files.items():
        dest = root / name
        if dest.resolve() != dest or not dest.parent.is_dir():
            parser.error("unsafe path: " + name)
        if dest.is_file():
            if dest.stat().st_nlink != 1:
                parser.error("shared file: " + name)
            prior = dest.read_bytes()
            if prior == data:
                continue
            adapted = args.replace_adapted_fixture and name.endswith("/ScheduledPublishingJobTests.cs")
            if name not in UPSTREAM or not git("ls-tree", BASE, "--", name):
                parser.error("unexpected existing fixture: " + name)
            if prior != git("show", BASE + ":" + name) and not adapted:
                parser.error("modified fixture: " + name)
    for name, data in files.items():
        dest = root / name
        if not dest.exists() or dest.read_bytes() != data:
            dest.write_bytes(data)
        if dest.read_bytes() != data:
            parser.error("write mismatch: " + name)
        print(hashlib.sha256(data).hexdigest(), name)


if __name__ == "__main__":
    main()
