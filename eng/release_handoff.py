"""Pack, test and publish the exact packages selected by an approved product tag."""
import argparse
from hashlib import sha256
import json
import os
from pathlib import Path
import re
import stat
import subprocess
import sys
from urllib.parse import quote, unquote
from zipfile import ZipFile

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from eng import release_route as release, route
from eng.provenance import git

require = route.require
LIMIT = 128 * 1024 * 1024
REPO = "repos/Immutive/Immutive/"


class GitHub:
    @staticmethod
    def request(path, method="GET", **payload):
        cmd = ["gh", "api", REPO + path, "--method", method]
        if payload:
            cmd += ["--input", "-"]
        data = subprocess.check_output(cmd, input=json.dumps(payload).encode() if payload else None, timeout=60)
        return json.loads(data, object_pairs_hook=route.unique)

    @staticmethod
    def upload(release_id, path):
        url = f"https://uploads.github.com/{REPO}releases/{release_id}/assets?name={quote(path.name)}"
        subprocess.run(["gh", "api", url, "--silent", "--method", "POST", "--input", str(path),
                        "-H", "Content-Type: application/octet-stream"], timeout=90, check=True)

    @staticmethod
    def download(asset_id):
        return subprocess.check_output(["gh", "api", REPO + f"releases/assets/{asset_id}",
                                        "-H", "Accept: application/octet-stream"], timeout=90)


def safe_file(item):
    name = unquote(item.filename)
    require(item.filename == item.orig_filename and not (item.flag_bits & 1)
            and not any(c in name for c in ("\\", ":", "\x00"))
            and all(p not in ("", ".", "..") for p in name.split("/"))
            and stat.S_IFMT(item.external_attr >> 16) in (0, stat.S_IFREG), "Unsafe ZIP entry")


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


def prior_tags(prefix, tag, commit, fetch):
    refs = fetch("git/matching-refs/tags/" + prefix)
    require(isinstance(refs, list) and all(r["ref"].startswith("refs/tags/" + prefix) for r in refs),
            "Invalid release tag list")
    names = [r["ref"].removeprefix("refs/tags/") for r in refs]
    require(len(names) == len(set(names)) and tag in names, "Missing or ambiguous release tag")
    obj = refs[names.index(tag)]["object"]
    if obj["type"] == "tag":
        require(re.fullmatch(route.SHA, obj["sha"]), "Invalid annotated tag reference")
        note = fetch("git/tags/" + obj["sha"])
        require(note["tag"] == tag, "Wrong annotated tag")
        obj = note["object"]
    require(obj["type"] == "commit" and obj["sha"] == commit, "Remote tag differs from approved SHA")
    return [name for name in names if name != tag]


def selection(tag, tags):
    key, _, version = tag.partition("/v")
    require(key in route.PRODUCTS and release.target(key, version, "github-release", tags) == tag,
            "Expected an allowed product release tag")
    return key, version


def requested_tag(env, checkout):
    commit = env["GITHUB_SHA"]
    require(env["GITHUB_REPOSITORY"] == "Immutive/Immutive" and checkout == commit
            and re.fullmatch(route.SHA, commit), "Unexpected release checkout")
    manual = env["GITHUB_EVENT_NAME"] == "workflow_dispatch"
    if manual:
        require(env["GITHUB_REF_TYPE"] == "branch" and env["GITHUB_REF_NAME"] == "main"
                and env.get("RELEASE_COMMIT") == commit, "Select main and its full commit ID")
        tag = env.get("RELEASE_TAG", "")
    else:
        require(env["GITHUB_EVENT_NAME"] == "push" and env["GITHUB_REF_TYPE"] == "tag",
                "Expected a new product tag")
        tag = env["GITHUB_REF_NAME"]
    selection(tag, [])
    return tag, manual


def create_tag(api, tag, commit, retry_run):
    """Run only after all checks on the same artifact. Never move a ref."""
    key, _ = selection(tag, [])
    prefix = route.manifest()[key]["tagPrefix"]
    require(api.request("git/ref/heads/main")["object"]["sha"] == commit, "main advanced")
    refs = api.request("git/matching-refs/tags/" + prefix)
    names = [row["ref"].removeprefix("refs/tags/") for row in refs]
    selection(tag, [name for name in names if name != tag])
    if tag in names:
        row = refs[names.index(tag)]
        require(retry_run and row["object"]["type"] == "commit" and row["object"]["sha"] == commit,
                "Existing tag requires review")
        existing, _ = find_release(tag, api.request)
        # publish() verifies the entire body and every asset again before any write.
        require(existing and f"({route.REPOSITORY}/actions/runs/{retry_run})" in existing["body"],
                "Existing tag does not belong to this release run")
        return
    existing, _ = find_release(tag, api.request)
    require(existing is None, "Existing release requires review")
    ref = "refs/tags/" + tag
    created = api.request("git/refs", "POST", ref=ref, sha=commit)
    require(created["ref"] == ref and created["object"]["sha"] == commit, "Unexpected tag")


def notes(tag, commit, run_id, files, tags):
    key, version = selection(tag, tags)
    template = (route.ROOT / "releases" / (tag + ".md")).read_text(encoding="utf-8")
    require("## English\n" in template and "## 日本語\n" in template and version in template,
            "Expected bilingual release notes for this version")
    ci = f"{route.REPOSITORY}/actions/runs/{run_id}"
    body = template.replace("__COMMIT__", commit).replace("__CI_URL__", ci).rstrip()
    tags = [t for t in tags if "-" not in t]
    if tags:
        prefix = route.manifest()[key]["tagPrefix"]
        previous = max(tags, key=lambda t: tuple(map(int, t[len(prefix):].split("."))))
        body += f"\n\n[Compare from {previous}]({route.REPOSITORY}/compare/{previous}...{tag})"
    rows = [f"| {name} | {sha256(path.read_bytes()).hexdigest()} |" for name, path in sorted(files.items())]
    return body + "\n\n| File | SHA-256 |\n|---|---|\n" + "\n".join(rows)


def find_release(tag, request):
    matches, published = [], set()
    page = 1
    while True:
        rows = request(f"releases?per_page=100&page={page}")
        matches.extend(row for row in rows if row["tag_name"] == tag)
        published.update(row["tag_name"] for row in rows if not row["draft"] and not row["prerelease"])
        if len(rows) < 100:
            break
        page += 1
    require(len(matches) <= 1, "Ambiguous release")
    return (matches[0] if matches else None), published


def compare_assets(row, files, download):
    pending = set(files)
    seen = set()
    for asset in row["assets"]:
        name = asset["name"]
        require(name in pending and asset["id"] not in seen, "Duplicate or unexpected release asset")
        seen.add(asset["id"])
        pending.remove(name)
        data = files[name].read_bytes()
        require(asset["state"] == "uploaded" and asset["size"] == len(data)
                and asset["digest"] == "sha256:" + sha256(data).hexdigest()
                and download(asset["id"]) == data, "Asset differs from tested file: " + name)
    return pending


def publish(api, tag, commit, run_id, files):
    key, version = selection(tag, [])
    spec = route.manifest()[key]

    def check_tag():
        tags = prior_tags(spec["tagPrefix"], tag, commit, api.request)
        selection(tag, tags)
        return tags

    tags = check_tag()
    row, published = find_release(tag, api.request)
    body = notes(tag, commit, run_id, files, [t for t in tags if t in published])
    title = spec["packages"][0].removeprefix("Immutive.") + " " + version
    fields = dict(name=title, tag_name=tag,
                  prerelease="-" in version, body=body)
    if row is None:
        row = api.request("releases", "POST", **fields, target_commitish=commit, draft=True, make_latest="false")
    release_id = row["id"]
    endpoint = f"releases/{release_id}"

    def reconcile(draft):
        # GitHub ignores target_commitish for existing tags. Verify the live
        # tag object itself, including annotated tags, before and after publish.
        current = api.request(endpoint)
        require(current["id"] == release_id and current["draft"] is draft
                and (current["published_at"] is None) == draft
                and all(current[k] == v for k, v in fields.items()), "Unexpected or edited release")
        return compare_assets(current, files, api.download)

    # A retry may resume the same run, but never overwrite an existing file or release.
    if row["draft"]:
        missing = reconcile(True)
        for name in sorted(missing):
            api.upload(release_id, files[name])
        require(not reconcile(True), "Incomplete release")
        require(check_tag() == tags, "Tags changed before publication")
        api.request(endpoint, "PATCH", draft=False, make_latest="false")
    require(not reconcile(False), "Incomplete published release")
    require(check_tag() == tags, "Tags changed after publication")
    print(f"Verified {tag} at {commit}, {len(files)} published assets")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("action", choices=["pack", "verify", "publish"])
    action = parser.parse_args().action
    commit = os.environ["GITHUB_SHA"]
    tag, manual = requested_tag(os.environ, git("rev-parse", "HEAD"))
    key, version = selection(tag, [])
    spec = route.manifest()[key]
    retry = int(os.environ.get("GITHUB_RUN_ATTEMPT", "1")) > 1
    if not manual:
        require(git("rev-parse", "--verify", "refs/tags/" + tag + "^{commit}") == commit,
                "Checked out tag changed")
    elif not retry:
        require(not git("tag", "--list", tag), "Tag already exists")
    tags = [t for t in git("tag", "--list", spec["tagPrefix"] + "*").splitlines() if t != tag]
    selection(tag, tags)
    root = Path(os.environ["RUNNER_TEMP"]).resolve()
    folder, feed = root / "release", root / "feed"
    args = (key, version, "github-release", commit, tags)
    if action == "pack":
        notes(tag, commit, os.environ["GITHUB_RUN_ID"], {}, tags)
        for script in ("integrate.py", "mixed_trial.py"):
            subprocess.run([sys.executable, "-u", "eng/" + script, "--feed", feed], check=True)
        release.prepare(feed, folder, release.inventory(feed, commit)[key], *args)
        return

    allowed = {"release.json"} | {f"packages/{name}.{version}.nupkg" for name in spec["packages"]}
    allowed.update(f"quality/{name}.json" for name in spec["packages"])
    files = checked_files(folder, allowed)
    release.verify(folder, os.environ["DIGEST"], *args)
    if action == "verify":
        import product_ci
        product_ci.check(key, folder / "packages")
        if key == route.INV:
            product_ci.check(route.SV)
    else:
        api = GitHub()
        if manual:
            create_tag(api, tag, commit, os.environ["GITHUB_RUN_ID"] if retry else None)
        publish(api, tag, commit, os.environ["GITHUB_RUN_ID"], files)


if __name__ == "__main__":
    main()
