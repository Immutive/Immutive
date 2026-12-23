"""One-time, non-replacing import of the nine frozen GitHub releases. No package build."""
from hashlib import sha256
import json
import os
from pathlib import Path
import sys
from tempfile import TemporaryDirectory

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from eng import cutover, provenance
from eng.release_handoff import GitHub, compare_assets, require


def originals():
    rows = cutover.read("import_releases.json")
    tags = provenance.manifest()["imports"]
    assets = cutover.assets()
    expected = cutover.read("cutover.json")["assets"]
    pairs = {(repo, tag) for repo in expected for tag in expected[repo]}
    require(len(rows) == len(pairs) == 9 and len(assets) == 19 and
            {(r["repo"], r["tag"]) for r in rows} == pairs, "Unknown release inventory")
    for row in rows:
        repo, old = row["repo"], row["tag"]
        record = tags[repo]["tags"][old]
        source, target = record["target"], record["archive"]
        note = (f"\n\n---\n\nOriginal source / 当時のソース: [{source}](https://github.com/Immutive/Immutive/tree/{source})"
                f"  \nOriginally published / 初回公開: {row['published']}  \n"
                "Original attachments. Only retired CI workflows are omitted from the source archive.  \n"
                "添付の配布物は当時の原本です。ソースアーカイブでは旧 CI の定義だけを除外しています。")
        require(row["prerelease"] is ("-" in old), "Invalid channel")
        fields = dict(tag_name=repo.lower() + "/" + old, name=row["name"], body=row["body"] + note,
                      prerelease=row["prerelease"], target_commitish=target)
        files = {n: assets[f"{repo}/{old}/{n}"] for n in expected[repo][old]}
        require(all(Path(n).name == n and n not in ("", ".", "..") for n in files), "Unsafe filename")
        yield fields, files


def check_source(api, fields):
    repo, tag = fields["tag_name"].split("/")
    origins = provenance.manifest()["imports"]
    source = next(v for k, v in origins.items() if k.lower() == repo)["tags"][tag]["target"]
    provenance.git("merge-base", "--is-ancestor", source, "HEAD")
    archive = fields["target_commitish"]
    commit = api.request("git/commits/" + archive)
    require([p["sha"] for p in commit["parents"]] == [source], "Expected the original as the only parent")
    tree = api.request("git/trees/" + commit["tree"]["sha"] + "?recursive=1")
    require(tree["truncated"] is False, "Incomplete source archive")
    actual = {f["path"]: (f["mode"], f["type"], f["sha"]) for f in tree["tree"] if f["type"] != "tree"}
    original = {}
    for item in provenance.git("ls-tree", "-rz", source).split("\0")[:-1]:
        attributes, path = item.split("\t", 1)
        if not path.startswith(".github/workflows/"):
            original[path] = tuple(attributes.split())
    require(actual == original and original, "Archive differs outside retired workflows")
    print("SOURCE", fields["tag_name"], source, archive, len(original))


def run(api, plan, write):
    rows = api.request("releases?per_page=100")
    tags = api.request("git/matching-refs/tags/")
    require(len(rows) < 100, "Review pagination before writing")
    existing = {r["ref"]: r["object"] for r in tags}
    staged = []
    for fields, assets in plan:
        tag, target = fields["tag_name"], fields["target_commitish"]
        check_source(api, fields)
        ref = existing.get("refs/tags/" + tag)
        matches = [r for r in rows if r["tag_name"] == tag]
        require(len(matches) <= 1 and (ref is None or (matches and ref["type"] == "commit"
                and ref["sha"] == target)), "Conflicting tag " + tag)
        if matches:
            existing_row = matches[0]
            require(all(existing_row[k] == v for k, v in fields.items()), "Conflicting release " + tag)
            with TemporaryDirectory() as folder:
                paths = {n: Path(folder) / n for n in assets}
                for name, path in paths.items():
                    path.write_bytes(assets[name])
                missing = compare_assets(existing_row, paths, api.download)
                require(existing_row["draft"] or (not missing and ref), "Incomplete published release " + tag)
        staged.append((fields, assets, matches[0] if matches else None))
    if not write:
        print("Verified all source assets, metadata and destination names")
        return
    for fields, assets, row in staged:
        tag, target = fields["tag_name"], fields["target_commitish"]
        if row is None:
            row = api.request("releases", "POST", **fields, draft=True, make_latest="false")
        endpoint = "releases/" + str(row["id"])
        with TemporaryDirectory() as folder:
            paths = {n: Path(folder) / n for n in assets}
            for name, path in paths.items():
                path.write_bytes(assets[name])

            def verify(draft):
                current = api.request(endpoint)
                require(current["draft"] is draft and all(current[k] == v for k, v in fields.items()),
                        "Release metadata differs for " + tag)
                return compare_assets(current, paths, api.download)

            if row["draft"]:
                for name in sorted(verify(True)):
                    api.upload(row["id"], paths[name])
                require(not verify(True), "Incomplete draft " + tag)
                # Claim a missing tag by creation only. A concurrent creation cannot be overwritten.
                refs = api.request("git/matching-refs/tags/")
                remote = next((r for r in refs if r["ref"] == "refs/tags/" + tag), None)
                if remote is None:
                    remote = api.request("git/refs", "POST", ref="refs/tags/" + tag, sha=target)
                require(remote["object"]["type"] == "commit" and remote["object"]["sha"] == target,
                        "Conflicting tag before publication " + tag)
                api.request(endpoint, "PATCH", draft=False, make_latest="false")
            require(not verify(False), "Incomplete published release " + tag)
            ref = api.request("git/ref/tags/" + tag)
            require(ref["ref"] == "refs/tags/" + tag and ref["object"]["type"] == "commit"
                    and ref["object"]["sha"] == target, "Wrong tag " + tag)
            for name, data in assets.items():
                print("MATCH", tag, target, name, sha256(data).hexdigest(), flush=True)


if __name__ == "__main__":
    write = sys.argv[1:] == ["--publish"]
    require(sys.argv[1:] in ([], ["--publish"]), "Invalid mode")
    if write:
        require(os.environ["GITHUB_REPOSITORY"] == "Immutive/Immutive"
                and os.environ["GITHUB_EVENT_NAME"] == "push"
                and os.environ["GITHUB_REF"] == "refs/heads/main"
                and GitHub.request("git/ref/heads/main")["object"]["sha"] == os.environ["GITHUB_SHA"]
                == provenance.git("rev-parse", "HEAD"), "Only publish the reviewed main commit")
    run(GitHub, list(originals()), write)
