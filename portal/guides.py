"""Read public Markdown guides from the checkout. No product-specific build step is needed."""
from html import escape
from pathlib import Path
import posixpath
import re

import catalog
import reference
from shell import brand, footer, header, link, switch_targets
from views import document


def read_docs(folder, sections, suffix):
    docs = {}
    for route in sections:
        path = folder / (catalog.GUIDE_DOCS[route] + suffix)
        parts = list(reference.blocks(path.read_text(encoding="utf-8-sig")))
        # Keep version notes and links to related material, regardless of whether
        # the GitHub language switch precedes or follows the title.
        for i, block in enumerate(parts[:2]):
            parts[i] = re.sub(r"^\[(?:日本語|English)\]\([^)]+\)\s*[·・]?\s*", "", block)
        docs[route] = [part for part in parts if part and not part.startswith("# ")]
        if not docs[route]:
            raise ValueError(f"Empty guide: {path}")
    return docs


def local_links(route, suffix, ids, names):
    base = "../" if route else "./"
    directory = posixpath.dirname(catalog.GUIDE_DOCS[route]) or "."
    links = {}
    for section, titles in ids.items():
        relative = posixpath.relpath(catalog.GUIDE_DOCS[section] + suffix, directory)
        links[relative] = base + section
        for title, anchor in titles.items():
            fragment = "#" + reference.slug(title)
            links[relative + fragment] = base + section + "#" + anchor
            if route == section:
                links[fragment] = "#" + anchor
    locale = "ja/" if suffix == ".ja.md" else ""
    for name in names:
        relative = posixpath.relpath("../" + name, directory)
        target = base + ("../" if locale else "") + "../../" + name + "/" + locale
        links[relative + "/"] = links[relative + "/README" + suffix] = target
    links.update({"./" + path: target for path, target in links.items() if not path.startswith("#")})
    return links


def render(site, index, commit):
    for lang, suffix in (("en", ".md"), ("ja", ".ja.md")):
        ja = lang == "ja"
        locale = "ja/" if ja else ""
        labels = catalog.guide_labels(lang)
        descriptions = catalog.development(lang)
        for name, sections in index.items():
            folder = catalog.PRODUCT_ROOT / name
            docs = read_docs(folder, sections, suffix)
            english = read_docs(folder, sections, ".md") if ja else docs
            try:
                ids = reference.anchors(english, docs, reserved=catalog.RESERVED | {"title", "version", "version-note"})
            except ValueError as error:
                raise ValueError(f"{folder}: {error}") from error
            _, purpose, detail = descriptions[name]
            branch = name + "/next/"
            source = catalog.sources(commit) + name + "/"
            for route in sections:
                path = branch + locale + route
                rel = "../" * len(Path(path).parts)
                home = rel + locale
                other = rel + branch + ("" if ja else "ja/") + route
                top = header(lang, home, other, name, products=switch_targets(site, rel, locale),
                             version="next", section=route)
                title = labels[route] if route else (purpose if detail else name)
                original = source + catalog.GUIDE_DOCS[route] + suffix
                links = local_links(route, suffix, ids, index)
                article, toc = reference.article(docs[route], original, local=links, anchors=ids[route])
                nav = ""
                for section in sections:
                    active = ' aria-current="page"' if section == route else ""
                    url = ("../" if route else "./") + section
                    nav += f'<a href="{url}"{active}>{labels[section]}</a>'
                nav += link(original, "原文" if ja else "View source", True)
                nav += link(home + "#development", "開発中の製品" if ja else "Libraries in development")
                evidence = ""
                if not route:
                    tree = f"{catalog.REPO}/tree/{commit}/products/{name}"
                    evidence = brand.quality(lang,
                        "このガイドと同じ時点のソースで、使用例と検査条件を確認できます。" if ja else
                        "Review examples and checks in the source revision used for this guide.",
                        "開発版の仕様や測定結果は変更されることがあります。" if ja else
                        "Behavior and measurements can change during development.",
                        [(tree, "この版のソース" if ja else "Source for this revision")])
                body = f"""{top}
<main class="wrap reading" id="main" tabindex="-1">
<nav class="sidebar" aria-label="{name}"><details open>
<summary>{name} {"のガイド" if ja else "guides"}</summary>{nav}</details></nav>
<article class="prose reference">
<div class="report-heading">{catalog.badge(lang, "next")} Immutive.{name}</div>
<h1 id="title">{escape(title)}</h1>
{article}
{evidence}
</article>
<nav class="toc" aria-label="{"目次" if ja else "Contents"}"><strong>{"このページの内容" if ja else "On this page"}</strong>
{toc}</nav></main>
{footer(lang, home, name)}"""
                dest = site / path
                dest.mkdir(parents=True, exist_ok=True)
                html = document(lang, rel, f"{title} · {name}", body)
                (dest / "index.html").write_text(html, encoding="utf-8")
