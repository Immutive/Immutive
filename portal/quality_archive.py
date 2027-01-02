"""Link to published evidence independently of the retained documentation."""

from hashlib import sha256
import json
from pathlib import Path
import re

from catalog import REPO
from releases_index import git, route
from shell import header, footer, link, switch_targets
from views import document, release_url


RUNS = Path(__file__).with_name("release_runs.json")
RUNS_SHA256 = "bc30743ec5a873714d9fa82065066a7ceb9a4cb1a764c3e55a4e9b9a6e2ed81e"


def verified_runs():
    """Use reviewed publish-job bindings offline, even after Actions logs expire."""
    text = RUNS.read_text(encoding="utf-8")
    rows = json.loads(text, object_pairs_hook=route.unique)
    route.require(type(rows) is dict and rows, "Expected release runs")
    runs, digests = set(), set()
    for tag, row in rows.items():
        product, _, version = tag.partition("/v")
        route.require(route.tag_version(product, version) and type(row) is dict
                      and row.keys() == {"commit", "release_sha256", "run", "attempt"},
                      f"Invalid release record: {tag}")
        run, digest = row["run"], row["release_sha256"]
        route.require(type(run) is int and run > 0 and type(row["attempt"]) is int and row["attempt"] == 1
                      and type(row["commit"]) is str and re.fullmatch(route.SHA, row["commit"])
                      and type(digest) is str and re.fullmatch("[0-9a-f]{64}", digest),
                      f"Invalid release run: {tag}")
        route.require(run not in runs and digest not in digests, f"Duplicate release run or digest: {tag}")
        runs.add(run)
        digests.add(digest)
    # Uniqueness alone cannot catch two valid run IDs swapped at the same commit.
    route.require(sha256(text.encode()).hexdigest() == RUNS_SHA256, "Review the release run bindings")
    return rows


def write_archive(site, releases):
    # Package sets can change. Read the manifest that shipped with each tag once.
    manifests = {}
    for versions in releases.values():
        for sha in versions.values():
            if sha not in manifests:
                route.require(re.fullmatch(route.SHA, sha), "Invalid report revision")
                manifests[sha] = json.loads(git("show", sha + ":eng/products.json"))["products"]
    runs = verified_runs() if manifests else {}
    for lang in ("en", "ja"):
        ja = lang == "ja"
        locale = "ja/" if ja else ""
        rel = "../../" if ja else "../"
        home = rel + locale
        other = rel + ("reports/" if ja else "ja/reports/")
        title = "パッケージ別の品質評価報告書" if ja else "Package quality reports"
        digest_title = "release.json の SHA-256" if ja else "SHA-256 of release.json"
        note = ("パッケージ名を選ぶと、その版の検査記録への固定リンクを共有できます。"
                "公開済みの版でも JSON の candidate は配布前の検査時点を示します。"
                "版、コミット、各 .nupkg の SHA-256 は release.json で照合できます。"
                "製品の公開記録は、未確認の検査の合格や再実行を示すものではありません。" if ja else
                "Select a package name to share a link to that version’s checks. "
                "The candidate label in the JSON refers to checks before distribution, even for published versions. "
                "Verify the version, commit and SHA-256 of each .nupkg against release.json. "
                "A product release run does not show that unverified checks passed or ran again.")
        if not any(releases.values()):
            note = "この一覧では旧版の検査記録を参照できます。" if ja else "This index includes the archived report."
        body = [header(lang, home, other, products=switch_targets(site, rel, locale)),
                f'<main class="wrap portal archive" id="main" tabindex="-1"><h1>{title}</h1><p>{note}</p>']
        seen = set()
        for name, versions in releases.items():
            if not versions:
                continue
            body.append(f"<section><h2>{name}</h2>")
            for version in sorted(versions, key=lambda v: route.version_order(v, legacy_preview=True), reverse=True):
                product = manifests[versions[version]][name.lower()]
                route.require(product["tagPrefix"] == name.lower() + "/v" and product["packages"] and
                              all(re.fullmatch(r"Immutive[.][A-Za-z0-9.]+", p) for p in product["packages"]),
                              "Invalid report identity")
                tag = product["tagPrefix"] + version
                base = f"{REPO}/releases/download/{tag}/"
                body.append(f'<h3>{link(release_url(name, version), version)} · '
                            f'{link(base + "release.json", "release.json")}</h3>')
                row = runs.get(tag)
                if row and row["commit"] == versions[version]:
                    run = f'{REPO}/actions/runs/{row["run"]}/attempts/{row["attempt"]}'
                    guide = f'{REPO}/blob/{row["commit"]}/assurance/README{".ja" if ja else ""}.md'
                    body.append(f'<p>{link(run, "製品の公開記録" if ja else "Release run")} · '
                                f'{link(guide, "候補報告の再現手順" if ja else "Reproduce candidate reports")}</p>')
                    body.append(f'<div class="prose"><details><summary>{digest_title}</summary>'
                                f'<textarea readonly cols="32" rows="2" aria-label="{name} {version} · {digest_title}">'
                                f'{row["release_sha256"]}</textarea></details></div>')
                else:
                    body.append("<p>この版の公開記録との対応は未確認です。</p>" if ja else
                                "<p>The release run for this version is unverified.</p>")
                body.append("<ul>")
                for package in product["packages"]:
                    anchor = f"{package}-{version}"
                    route.require(anchor not in seen, f"Ambiguous report link: {anchor}")
                    seen.add(anchor)
                    label = f"{package} {version}"
                    body.append(f'<li id="{anchor}" tabindex="-1">{link("#" + anchor, label)}'
                                f'<a href="{base}{package}.json" aria-label="{label} JSON">JSON</a></li>')
                body.append("</ul>")
            body.append("</section>")
        body.append(link(rel + "ValueCollections/" + locale + "report/",
                         "ValueCollections 1.0.2（旧版）" if ja else "ValueCollections 1.0.2 (archived)"))
        body.append("</main>" + footer(lang, home))
        dest = site / locale / "reports"
        dest.mkdir(parents=True, exist_ok=True)
        (dest / "index.html").write_text(document(lang, rel, title, "".join(body)), encoding="utf-8")
