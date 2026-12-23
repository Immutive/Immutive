"""Read-only reconciliation of a release candidate and an existing GitHub draft."""
import argparse
from hashlib import sha256
from io import BytesIO
import json
from pathlib import Path
import re
import stat
import subprocess
import sys
from tempfile import TemporaryDirectory
from zipfile import ZipFile
from urllib.parse import unquote

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from eng import release_route, route

require = route.require
LIMIT = 128 * 1024 * 1024


def get(path):
    result = subprocess.check_output(["gh", "api", "--hostname", "github.com", "--method", "GET",
                                      "repos/Immutive/Immutive/" + path], timeout=45)
    return json.loads(result, object_pairs_hook=route.unique)


def original(args, fetch):
    run = fetch(f"actions/runs/{args.run}")
    require(run["id"] == args.run and run["run_attempt"] == args.attempt
            and run["head_repository"]["full_name"] == "Immutive/Immutive"
            and run["head_branch"] == "main" and run["head_sha"] == args.commit
            and run["path"] == ".github/workflows/release-route.yml"
            and run["event"] == "workflow_dispatch" and run["status"] == "completed"
            and run["conclusion"] == "success", "Wrong or unsuccessful preparation run")
    artifact = fetch(f"actions/artifacts/{args.artifact}")
    source = artifact["workflow_run"]
    require(artifact["id"] == args.artifact and artifact["expired"] is False
            and artifact["name"] == f"review-{args.product}-{args.commit}-{args.attempt}"
            and source["id"] == args.run and source["head_sha"] == args.commit
            and source["head_branch"] == "main", "Unexpected or expired artifact")
    require(args.archive.is_file() and not args.archive.is_symlink(), "Expected a regular ZIP")
    with args.archive.open("rb") as f:
        data = f.read(LIMIT + 1)
    require(len(data) <= LIMIT and artifact["digest"] == "sha256:" + sha256(data).hexdigest(),
            "Archive size or digest mismatch")
    return data


def safe_file(item):
    name = unquote(item.filename)
    require(item.filename == item.orig_filename and not (item.flag_bits & 1)
            and not any(c in name for c in ("\\", ":", "\x00"))
            and all(p not in ("", ".", "..") for p in name.split("/"))
            and stat.S_IFMT(item.external_attr >> 16) in (0, stat.S_IFREG), "Unsafe ZIP entry")


def unpack(data, folder, allowed):
    with ZipFile(BytesIO(data)) as archive:
        items = archive.infolist()
        require(len(items) == len(allowed) and {i.orig_filename for i in items} == allowed
                and sum(i.file_size for i in items) <= LIMIT, "Missing, duplicate or unexpected ZIP path")
        for item in items:
            safe_file(item)
            path = folder / item.filename
            path.parent.mkdir(exist_ok=True)
            with path.open("xb") as output:
                output.write(archive.read(item))


def checked_files(folder, allowed):
    files = {Path(name).name: folder / name for name in allowed}
    require(not folder.is_symlink() and all(not p.parent.is_symlink() and not p.is_symlink() and p.is_file()
                                             for p in files.values())
            and sum(p.stat().st_size for p in files.values()) <= LIMIT, "Invalid release files")
    for package in (p for p in files.values() if p.suffix == ".nupkg"):
        with ZipFile(package) as nested:
            require(sum(i.file_size for i in nested.infolist()) <= LIMIT, "Package exceeds review limit")
            for item in nested.infolist():
                safe_file(item)
    return files


def prior_tags(prefix, tag, commit, fetch, *, preview):
    refs = fetch("git/matching-refs/tags/" + prefix)
    require(isinstance(refs, list) and all(r["ref"].startswith("refs/tags/" + prefix) for r in refs),
            "Invalid release tag list")
    # Only the first preview can have a draft before any public tag exists.
    if preview and not refs:
        return [], False
    names = [r["ref"].removeprefix("refs/tags/") for r in refs]
    require(len(names) == len(set(names)) and tag in names, "Missing or ambiguous release tag")
    obj = refs[names.index(tag)]["object"]
    if obj["type"] == "tag":
        require(re.fullmatch(route.SHA, obj["sha"]), "Invalid annotated tag reference")
        note = fetch("git/tags/" + obj["sha"])
        require(note["tag"] == tag, "Wrong annotated tag")
        obj = note["object"]
    require(obj["type"] == "commit" and obj["sha"] == commit, "Remote tag differs from approved SHA")
    return [name for name in names if name != tag], True


def check(args, fetch=get):
    require(re.fullmatch(route.SHA, args.commit) and re.fullmatch("[a-f0-9]{64}", args.digest)
            and args.draft > 0, "Expected full source and approval digests and a draft ID")
    spec = route.manifest()[args.product]
    tag = release_route.target(args.product, args.version, "github-release", [])
    preview = args.product == route.IMM and args.version == route.IMM_PREVIEW
    ids = (args.run, args.attempt, args.artifact)
    if args.review is not None:
        require(preview and args.archive is None and all(i is None for i in ids),
                "Local review is only for the Immutability preview without an Actions artifact")
        release_route.checked_main(args.product, args.commit, fetch=lambda repo, path: fetch(path))
    else:
        require(args.archive is not None and all(i is not None and i > 0 for i in ids),
                "Expected an archive, run, attempt and artifact ID")
    tags, tag_verified = prior_tags(spec["tagPrefix"], tag, args.commit, fetch, preview=preview)
    allowed = {"release.json"} | {f"packages/{name}.{args.version}.nupkg" for name in spec["packages"]}
    allowed.update(f"quality/{name}.json" for name in spec["packages"])
    with TemporaryDirectory() as temp:
        folder = args.review or Path(temp)
        if args.archive is not None:
            unpack(original(args, fetch), folder, allowed)
        files = checked_files(folder, allowed)
        release_route.verify(folder, args.digest, args.product, args.version, "github-release",
                             args.commit, tags)
        draft = fetch(f"releases/{args.draft}")
        require(draft["id"] == args.draft and draft["tag_name"] == tag
                and draft["target_commitish"] == args.commit and draft["draft"] is True
                and draft["prerelease"] is preview, "Unexpected GitHub draft")
        missing = set(files)
        seen = set()
        for asset in draft["assets"]:
            name = asset["name"]
            require(name in missing and asset["id"] not in seen, "Unexpected or duplicate attachment")
            seen.add(asset["id"])
            missing.remove(name)
            path = files[name]
            require(asset["state"] == "uploaded" and asset["size"] == path.stat().st_size
                    and asset["digest"] == "sha256:" + sha256(path.read_bytes()).hexdigest(),
                    "Mismatched attachment " + name)
        return dict(product=args.product, tag=tag, tag_verified=tag_verified, commit=args.commit, draft=args.draft,
                    run=args.run, attempt=args.attempt, artifact=args.artifact, digest=args.digest,
                    expected=len(files), matched=len(seen), missing=sorted(missing),
                    complete=not missing, publication=False)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    source = parser.add_mutually_exclusive_group(required=True)
    source.add_argument("--archive", type=Path, help="Original Actions ZIP, with --run, --attempt and --artifact")
    source.add_argument("--review", type=Path, help="Local verified Immutability preview directory")
    parser.add_argument("--product", choices=route.PRODUCTS, required=True)
    for arg in ("version", "commit", "digest"):
        parser.add_argument("--" + arg, required=True)
    parser.add_argument("--draft", type=int, required=True)
    for arg in ("run", "attempt", "artifact"):
        parser.add_argument("--" + arg, type=int)
    args = parser.parse_args()
    head = subprocess.check_output(["git", "rev-parse", "HEAD"], cwd=route.ROOT, text=True).strip()
    require(args.commit == head, "Use the reviewed source commit")
    print(json.dumps(check(args), indent=2))
