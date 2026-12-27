"""Link to published evidence independently of the retained documentation."""

import json
import re

from catalog import REPO
from releases_index import git, route
from shell import header, footer, link, switch_targets
from views import document, release_url


def write_archive(site, releases):
    # Package sets can change. Read the manifest that shipped with each tag once.
    manifests = {}
    for versions in releases.values():
        for sha in versions.values():
            if sha not in manifests:
                route.require(re.fullmatch(route.SHA, sha), "Invalid report revision")
                manifests[sha] = json.loads(git("show", sha + ":eng/products.json"))["products"]
    for lang in ("en", "ja"):
        ja = lang == "ja"
        locale = "ja/" if ja else ""
        rel = "../../" if ja else "../"
        home = rel + locale
        other = rel + ("reports/" if ja else "ja/reports/")
        title = "パッケージ別の品質評価報告書" if ja else "Package quality reports"
        note = ("公開したパッケージの検査記録です。JSON の candidate は配布前の検査時点を示します。"
                "版、コミット、SHA-256 は各版の release.json で照合できます。" if ja else
                "Records for published packages. The candidate label refers to checks before distribution. "
                "Verify the version, commit and SHA-256 against release.json.")
        body = [header(lang, home, other, products=switch_targets(site, rel, locale)),
                f'<main class="wrap portal" id="main" tabindex="-1"><h1>{title}</h1><p>{note}</p>']
        for name, versions in releases.items():
            if not versions:
                continue
            body.append(f"<section><h2>{name}</h2>")
            for version in sorted(versions, key=lambda v: route.version_order(v, legacy_preview=True), reverse=True):
                product = manifests[versions[version]][name.lower()]
                route.require(product["tagPrefix"] == name.lower() + "/v" and
                              all(re.fullmatch(r"Immutive[.][A-Za-z0-9.]+", p) for p in product["packages"]),
                              "Invalid report identity")
                tag = product["tagPrefix"] + version
                base = f"{REPO}/releases/download/{tag}/"
                records = "".join(f'<li>{link(base + package + ".json", package)}</li>'
                                  for package in product["packages"])
                body.append(f'<h3>{link(release_url(name, version), version)}</h3>'
                            f'{link(base + "release.json", "release.json")}<ul>{records}</ul>')
            body.append("</section>")
        body.append(link(rel + "ValueCollections/" + locale + "report/",
                         "ValueCollections 1.0.2（旧版）" if ja else "ValueCollections 1.0.2 (archived)"))
        body.append("</main>" + footer(lang, home))
        dest = site / locale / "reports"
        dest.mkdir(parents=True, exist_ok=True)
        (dest / "index.html").write_text(document(lang, rel, title, "".join(body)), encoding="utf-8")
