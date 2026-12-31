"""Build both locales of a Purity version from the paired documents shipped in that revision."""
from html import escape
from pathlib import Path
import re

import catalog
import landing
import reference
from shell import brand, footer, header, link, switch_targets
from views import document, product_info, release_url

ROUTES = {"README": "", "API": "api/", "Guide": "guide/"}


def blocks(text):
    # Preserve blank lines and Markdown-looking characters inside complete examples.
    for i, part in enumerate(re.split(r"(^```\w*\n.*?^```$)", text, flags=re.S | re.M)):
        if i % 2:
            yield part
        elif "```" in part:
            raise ValueError("Unclosed code block")
        elif part.strip():
            yield from part.strip().split("\n\n")


def slug(title):
    return re.sub(r"[^\w -]", "", title.lower()).replace(" ", "-")


def read_docs(folder, suffix):
    return {key: list(blocks((folder / (key + suffix)).read_text(encoding="utf-8"))) for key in ROUTES}


def headings(parts):
    return [part.split(" ", 1) for part in parts if part.startswith(("## ", "### "))]


def anchors(english, docs):
    # The language switch keeps the fragment. Give corresponding sections the same ID in both locales.
    result = {}
    for key in ROUTES:
        ids = {}
        for (level, title), (other, label) in zip(headings(english[key]), headings(docs[key]), strict=True):
            if level != other or label in ids or slug(title) in ids.values():
                raise ValueError(f"Check paired headings in Purity {key}")
            ids[label] = slug(title)
        result[key] = ids
    return result


def local_links(current, suffix, ids):
    base = "../" if ROUTES[current] else "./"
    urls = {}
    for key, route in ROUTES.items():
        name = key + suffix
        urls[name] = base + route
        for title, anchor in ids[key].items():
            fragment = "#" + slug(title)
            urls[name + fragment] = base + route + "#" + anchor
            if key == current:
                urls[fragment] = "#" + anchor
    return urls


def example(ja):
    before = "実行日の曜日に依存" if ja else "Reads the current day"
    after = "引数で受け取った曜日を使用" if ja else "Uses the day passed by the caller"
    example = "[Pure] を付けた計算での比較" if ja else "Inside a calculation marked [Pure]"
    return f"""<figure class="preview"><figcaption>{example}</figcaption>
{landing.code_file(before, "DateTime.Today.DayOfWeek == DayOfWeek.Sunday")}
{landing.code_file(after, "day == DayOfWeek.Sunday")}
<div class="output"><code>PURE001</code> → {"修正後の料金" if ja else "Fee after the fix"} <code>250</code></div>
</figure>"""


def quality(lang, version, source):
    ja = lang == "ja"
    scope = ("検出した副作用は PURE001、純粋性を確認できない処理は PURE003 で区別します。" if ja else
             "PURE001 identifies a detected effect. PURE003 identifies code the analyzer could not verify.")
    limit = ("例外の可能性は PURE002 で別に通知します。実行時の例外やスタックトレースは変更しません。" if ja else
             "PURE002 reports possible exceptions separately. Runtime exceptions and stack traces are unchanged.")
    links = [("guide/#scope-and-verification", "検査範囲と再現手順" if ja else "Scope and verification"),
             (source + "tests/Field/README.md", "実コードでの検証" if ja else "Field checks")]
    if version != "next":
        links.append((f"{catalog.REPO}/releases/download/purity/v{version}/Immutive.Purity.json",
                      "この版の品質報告（JSON）" if ja else "Quality report for this release (JSON)"))
    return brand.quality(lang, scope, limit, links)


def render(site, version, commit, folder):
    source = catalog.sources(commit) + "Purity/"
    branch = "Purity/" + catalog.prefix(version)
    english = read_docs(folder, ".md")
    for lang in ("en", "ja"):
        ja = lang == "ja"
        suffix = ".ja.md" if ja else ".md"
        locale = "ja/" if ja else ""
        docs = read_docs(folder, suffix) if ja else english
        ids = anchors(english, docs)
        labels = {"README": "使い始める" if ja else "Get started",
                  "API": "属性と診断" if ja else "Attributes and diagnostics",
                  "Guide": "実行例と検査の限界" if ja else "Examples and analysis limits"}
        for key, section in ROUTES.items():
            path = branch + locale + section
            rel = "../" * len(Path(path).parts)
            home = rel + locale
            other = rel + branch + ("" if ja else "ja/") + section
            top = header(lang, home, other, "Purity", products=switch_targets(site, rel, locale, version),
                         version=version, section=section)
            title = labels[key] if section else product_info(lang)["Purity"][0]
            original = source + key + suffix
            local = local_links(key, suffix, ids)
            nav = ""
            for name, label in labels.items():
                active = ' aria-current="page"' if name == key else ""
                nav += f'<a href="{local[name + suffix]}"{active}>{label}</a>'
            # Replace the repository's language/navigation row with the site controls.
            heading, navigation, *parts = docs[key]
            if not heading.startswith("# Immutive.Purity") or not navigation.startswith("["):
                raise ValueError(f"Expected the Purity document header in {original}")
            if not section:
                if version == "next":
                    # Use the checkout instructions and its local package, even when the package ID
                    # and version still match the latest release in the NuGet cache.
                    start = next(i for i, part in enumerate(parts) if part.startswith("## "))
                    pack = next(i for i, part in enumerate(parts) if part.startswith("```sh\ndotnet pack "))
                    run = next(i for i, part in enumerate(parts) if part.startswith("### "))
                    checkout = f"{catalog.REPO}/tree/{commit}/products/Purity"
                    note = (f"[この開発版のソース]({checkout})でパッケージを作ります。安定版と混ざらないように、"
                            "復元先には新しいフォルダーを使ってください。" if ja else
                            f"Build from [this development revision]({checkout}). Restore into a fresh package "
                            "folder to keep the build separate from any cached release.")
                    parts = parts[:start + 1] + [note, parts[pack - 1], parts[pack]] + parts[run:]
                    parts = [part.replace("dotnet restore examples/FirstCheck --source ./bin/feed",
                                          "dotnet restore examples/FirstCheck --source ./bin/feed --packages ./bin/packages")
                             for part in parts]
                    nav += link(checkout, "開発版のソース" if ja else "Development source", True)
                else:
                    nav += link(release_url("Purity", version), "配布物" if ja else "Downloads", True)
                    nav += link(rel + "Purity/next/" + locale, catalog.description(lang, "next"), True)
            content, toc = reference.article(parts, original, local=local, anchors=ids[key])
            if not section:
                lead, rest = content.split("</p>", 1)
                content = lead + "</p>" + example(ja) + rest
            evidence = "" if section else quality(lang, version, source)
            body = f"""{top}
<main class="wrap reading" id="main" tabindex="-1">
<nav class="sidebar" aria-label="Purity">
<details open><summary>{"Purity のガイドと API" if ja else "Purity guides and API"}</summary>{nav}
{link(original, "原文" if ja else "View source", True)}</details></nav>
<article class="prose reference">
<div class="report-heading">{catalog.badge(lang, version)} Immutive.Purity</div>
<h1 id="title">{escape(title)}</h1>
{content}
{evidence}
</article>
<nav class="toc" aria-label="{"目次" if ja else "Contents"}"><strong>{"このページの内容" if ja else "On this page"}</strong>
{toc}</nav></main>
{footer(lang, home, "Purity")}"""
            dest = site / path
            dest.mkdir(parents=True, exist_ok=True)
            html = document(lang, rel, f"{title} · Purity {version}", body, noindex=version == "next")
            (dest / "index.html").write_text(html, encoding="utf-8")
