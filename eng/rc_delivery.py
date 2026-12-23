"""旧 RC の登録・保持手順を模擬クライアントだけで検証する。実行用ワークフローは持たない。"""
from base64 import b64decode, b64encode
from hashlib import sha256
from io import BytesIO
import json
import os
from pathlib import Path
import re
from time import sleep
from urllib.error import HTTPError
from xml.etree import ElementTree as ET
from zipfile import ZipFile

if __package__:
    from .rc_registry import Registry
    from .rc_retention import GROUPS, RC, plan, resume
else:
    from rc_registry import Registry
    from rc_retention import GROUPS, RC, plan, resume

INV = GROUPS["invariants"][0]


def require(ok, text):
    if not ok:
        raise ValueError(text)


def scope(repo, product, version, commit):
    allowed = {"Immutive/StructuralView": ("structuralview", "invariants"),
               "Immutive/ValueCollections": ("valuecollections",)}
    require(product in allowed.get(repo, ()) and RC.fullmatch(version), "Unexpected repository, product or RC")
    require(re.fullmatch(r"[a-f0-9]{40}(?:[a-f0-9]{24})?", commit), "Expected the tested commit")


def inspect(feed, repo, product, version, commit):
    scope(repo, product, version, commit)
    files = {f"{p}.{version}.nupkg": p for p in GROUPS[product]}
    require(not feed.is_symlink() and {p.name for p in feed.iterdir()} == files.keys(), "Unexpected RC files")
    hashes = {}
    for file, package in files.items():
        path = feed / file
        require(path.is_file() and not path.is_symlink(), "Expected an original RC")
        data = path.read_bytes()
        with ZipFile(BytesIO(data)) as z:
            names = [p.casefold() for p in z.namelist()]
            require(len(names) == len(set(names)) and ".signature.p7s" not in names and
                    [p for p in names if p.endswith(".nuspec")] == [package.lower() + ".nuspec"], "Ambiguous RC")
            spec = ET.fromstring(z.read(package + ".nuspec"))
            meta, = spec.findall("./{*}metadata")
            for field, value in (("id", package), ("version", version)):
                node, = meta.findall("{*}" + field)
                require(node.text == value, "RC identity mismatch")
            origin, = meta.findall("{*}repository")
            require(origin.get("commit") == commit and origin.get("url") == "https://github.com/" + repo
                    and origin.get("type") == "git", "Wrong RC source")
        hashes[package] = sha256(data).hexdigest()
    fingerprint = sha256(json.dumps(hashes, sort_keys=True).encode()).hexdigest()
    return hashes, fingerprint


def inventory(client, product, missing=False):
    return {p: client.listing(p, missing_ok=missing) for p in GROUPS[product]}


def fetch(client, package, version, expected):
    data = client.fetch(package, version)
    require(sha256(data).hexdigest() == expected, "Registry package differs from tested RC")
    return data


def wait_for(client, package, version, expected):
    for delay in (0, 2, 4, 8, 16, 30, 60):
        sleep(delay)
        try:
            if any(r["name"] == version for r in client.listing(package)):
                fetch(client, package, version, expected)
                return
        except HTTPError as error:
            if error.code != 404:
                raise
    raise RuntimeError("Wait for indexing, then retry the failed job with the original artifact")


def protect_floors(client, removals):
    # 並行する2製品は同じキューを使う。既存 Validation の復元に必要な版は削除しない。
    targets = {name for package, _, name in removals if package == INV}
    if not targets:
        return
    validation = GROUPS["structuralview"][1]
    # 404 は非公開パッケージに対する権限不足の可能性もある。
    for row in client.listing(validation):
        version = row["name"]
        if not RC.fullmatch(version):
            continue
        with ZipFile(BytesIO(client.fetch(validation, version))) as archive:
            doc = ET.fromstring(archive.read(validation + ".nuspec"))
            require(doc.findtext("./{*}metadata/{*}id") == validation and
                    doc.findtext("./{*}metadata/{*}version") == version, "Unexpected Validation package")
            floor, = [dep.get("version") for dep in doc.findall(".//{*}dependency") if dep.get("id") == INV]
            require(floor and (RC.fullmatch(floor) or re.fullmatch(r"[1-9][0-9]*([.][0-9]+){2}", floor)),
                    "Unknown Invariants dependency range")
            require(floor not in targets, f"Validation {version} still needs Invariants {floor}")


def publish(client, feed, product, version, commit, fingerprint):
    hashes, actual = inspect(feed, client.repo, product, version, commit)
    require(actual == fingerprint, "RC artifact digest mismatch")
    before = inventory(client, product, missing=True)
    prior = {p: [r for r in records if r["name"] != version] for p, records in before.items()}
    plan(product, prior)  # この版以外の不完全な配布が残っていれば止める。
    pending = []
    for p, digest in hashes.items():
        require(not any(r["name"].casefold() == version and r["name"] != version for r in before[p]),
                "Ambiguous prerelease spelling")
        if any(r["name"] == version for r in before[p]):
            fetch(client, p, version, digest)
        else:
            pending.append(p)
    if product == "invariants" and pending:
        projected = prior[INV] + [dict(id=max([0] + [r["id"] for r in prior[INV]]) + 1,
                                       name=version, created_at="9999-12-31T23:59:59Z")]
        protect_floors(client, plan(product, {INV: projected}, version))
    for p in pending:
        path = feed / f"{p}.{version}.nupkg"
        require(sha256(path.read_bytes()).hexdigest() == hashes[p], "RC changed")
        client.push(path)
        wait_for(client, p, version, hashes[p])
    approved = inventory(client, product)
    for p, records in approved.items():
        require({r["id"]: r for r in records if r["name"] != version} ==
                {r["id"]: r for r in prior[p]}, "Other versions changed")
        fetch(client, p, version, hashes[p])
    deletions = plan(product, approved, version)
    print(f"Simulation: {len(hashes)} RC packages verified, {len(deletions)} old package versions to remove")
    return approved


def prune(client, product, version, approved):
    # ジョブ再実行時も元の全件一覧を使う。新しい候補を増やさない。
    remaining = resume(product, approved, inventory(client, product), version)
    for package, number, name in remaining:
        current = resume(product, approved, inventory(client, product), version)
        if (package, number, name) in current:
            protect_floors(client, [(package, number, name)])
            client.delete(package, number)
            print("Simulated removal of old RC:", package, name, number)
    final = inventory(client, product)
    require(not resume(product, approved, final, version) and not plan(product, final, version),
            "Retention is incomplete. Retry only the failed cleanup job after indexing.")


def output(key, value):
    with open(os.environ["GITHUB_OUTPUT"], "a", encoding="utf-8") as stream:
        print(f"{key}={value}", file=stream)


def main(action, directory):
    env = os.environ
    repo, commit = env["GITHUB_REPOSITORY"], env["GITHUB_SHA"]
    product, version = env["PRODUCT"], env["VERSION"]
    scope(repo, product, version, commit)
    if action == "inspect":
        hashes, digest = inspect(directory, repo, product, version, commit)
        for name, checksum in hashes.items():
            print(name, version, checksum)
        output("digest", digest)
        return
    require(env["GITHUB_REF"] == "refs/heads/main" and env["GITHUB_EVENT_NAME"] == "workflow_dispatch",
            "Restricted to a manual main run")
    client = Registry(env["GH_TOKEN"], env["GITHUB_ACTOR"], repo)
    if action == "floor":
        floor = env["FLOOR"]
        require(product == "structuralview" and RC.fullmatch(floor), "Expected the pinned Invariants RC")
        require(any(r["name"] == floor for r in client.listing(INV)), "Unknown RC")
        data = fetch(client, INV, floor, env["INVARIANTS_SHA256"])
        directory.mkdir(exist_ok=False)
        (directory / f"{INV}.{floor}.nupkg").write_bytes(data)
        return
    require(env["CONFIRM"] == "PRIVATE-RC-10", "No approval for private RC upload and retention")
    identity = [repo, commit, product, version, env["GITHUB_RUN_ID"]]
    if action == "publish":
        approved = publish(client, directory, product, version, commit, env["DIGEST"])
        payload = json.dumps([identity, approved], separators=(",", ":")).encode()
        output("snapshot", b64encode(payload).decode())
    elif action == "prune":
        origin, approved = json.loads(b64decode(env["SNAPSHOT"], validate=True))
        require(origin == identity, "Wrong retention snapshot")
        prune(client, product, version, approved)
    else:
        raise ValueError("Unknown action")
