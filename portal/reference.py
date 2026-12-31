"""Render the supported Markdown subset and the ValueCollections contracts and historical record."""
from html import escape
from pathlib import Path
import re
from urllib.parse import urljoin

import catalog
from shell import brand, footer, header, switch_targets

DOCS = Path(__file__).resolve().parents[1] / "products/ValueCollections/docs"
LEGACY = "https://github.com/Immutive/ValueCollections/"
# The guides use a small subset of Markdown. Never pass through raw HTML or arbitrary URLs.
TOKEN = re.compile(r"`([^`]+)`|\*\*([^*]+)\*\*|\[([^\]]+)\]\(([^)]+)\)")


def blocks(text):
    # Preserve blank lines and Markdown-looking characters inside complete examples.
    for i, part in enumerate(re.split(r"(^```\w*\n.*?^```$)", text, flags=re.S | re.M)):
        if i % 2:
            yield part
        elif "```" in part:
            raise ValueError("Unclosed code block")
        elif part.strip():
            for piece in re.split(r"(^#{1,3} [^\n]+$)", part, flags=re.M):
                if piece.strip():
                    yield from re.split(r"\n\s*\n", piece.strip())


def slug(title):
    return re.sub(r"[^\w -]", "", title.lower()).replace(" ", "-")


def headings(parts):
    return [part.split(" ", 1) for part in parts if part.startswith(("## ", "### "))]


def anchors(english, docs, *, reserved=()):
    # The language switch keeps the fragment. Give corresponding sections the same ID in both locales.
    result = {}
    for key in english:
        ids = {}
        original, translated = headings(english[key]), headings(docs[key])
        if len(original) != len(translated):
            raise ValueError(f"Check paired headings in {key}")
        for (level, title), (other, label) in zip(original, translated):
            anchor = slug(title)
            if anchor in reserved:
                anchor = "section-" + anchor
            if not anchor or level != other or label in ids or anchor in ids.values():
                raise ValueError(f"Check paired headings in {key}")
            ids[label] = anchor
        result[key] = ids
    return result


def inline(text, source, local=None):
    parts, end = [], 0
    for token in TOKEN.finditer(text):
        parts.append(escape(text[end:token.start()]))
        code, strong, label, href = token.groups()
        if local and href in local:
            parts.append(f'<a href="{escape(local[href])}">{inline(label, source)}</a>')
        elif href:
            for base in (LEGACY + "blob/main/", catalog.VC):
                if href.startswith(base):
                    href = source.split("/docs/", 1)[0] + "/" + href.removeprefix(base)
                    break
            url = urljoin(source, href)
            if not url.startswith("https://"):
                raise ValueError(f"Invalid reference in {source}")
            if source.endswith("/docs/quality/1.0.2.md") and url == LEGACY + "releases/download/v1.0.2/SHA256SUMS":
                checksum = catalog.REPO + "/releases/download/valuecollections%2Fv1.0.2/SHA256SUMS"
                parts.append(f'<a href="{checksum}">{inline(label, source)}</a>')
            elif source.endswith("/docs/quality/1.0.2.md") and url.startswith(LEGACY):
                # Preserve the original record without depending on retired CI jobs.
                parts.append(inline(label, source))
                if url.startswith(LEGACY + "commit/"):
                    parts.append(f' <code>{escape(url.removeprefix(LEGACY + "commit/"))}</code>')
            else:
                parts.append(f'<a href="{escape(url)}">{inline(label, source)}</a>')
        elif strong:
            parts.append(f"<strong>{escape(strong)}</strong>")
        else:
            value = escape(code).replace("&lt;", "<wbr>&lt;")
            parts.append(f"<code>{value}</code>")
        end = token.end()
    parts.append(escape(text[end:]))
    return "".join(parts)


def table(block, source, heading, local=None):
    head, align, *rows = [[inline(cell.strip(), source, local) for cell in line.strip("|").split("|")]
                          for line in block.splitlines()]
    if (not rows or any(len(row) != len(head) for row in [align, *rows])
            or any(not re.fullmatch(r":?-{3,}:?", cell) for cell in align)):
        raise ValueError(f"Malformed table in {source}")
    columns = "".join(f'<th scope="col">{name}</th>' for name in head)
    kind = "metrics" if align[-1].endswith(":") else "contracts" if len(head) == 3 else "facts"
    body = ""
    for name, *cells in rows:
        body += f'<tr><th scope="row">{name}</th>'
        for label, cell in zip(head[1:], cells):
            hint = f'<span class="cell-label" aria-hidden="true">{label}</span>' if kind == "contracts" else ""
            body += f"<td>{hint}<span>{cell}</span></td>"
        body += "</tr>"
    return (f'<div class="table-scroll" role="region" aria-labelledby="{heading}" tabindex="0">'
            f'<table class="{kind}"><thead><tr>{columns}</tr></thead><tbody>{body}</tbody></table></div>')


def article(blocks, source, *, local=None, anchors=None):
    content, toc = [], []
    anchor = "title"
    for block in blocks:
        if block.startswith("```"):
            import landing
            lang, code = block[3:].removesuffix("\n```").split("\n", 1)
            if lang == "csharp":
                content.append(landing.code(code))
            else:
                content.append(f'<pre tabindex="0"><code>{escape(code)}</code></pre>')
        elif block.startswith(("## ", "### ")):
            level, title = block.split(" ", 1)
            tag = "h" + str(len(level))
            anchor = anchors[title] if anchors else re.sub(r"[^\w]+", "-", title.lower()).strip("-")
            toc.append(f'<a href="#{anchor}">{escape(title)}</a>')
            content.append(f'<{tag} id="{anchor}">{escape(title)}</{tag}>')
        elif block.startswith("|"):
            content.append(table(block, source, anchor, local))
        elif block.startswith(("- ", "* ")) or re.match(r"\d+\. ", block):
            tag = "ol" if block[0].isdigit() else "ul"
            items = re.split(r"^(?:[-*]|\d+\.) ", block, flags=re.M)[1:]
            content.append(f"<{tag}>" + "".join(f"<li>{inline(item.strip(), source, local)}</li>"
                                                 for item in items) + f"</{tag}>")
        elif not local and block.startswith("**"):
            content.append(f'<div class="notice warning" role="note">{inline(block, source)}</div>')
        else:
            content.append(f"<p>{inline(block, source, local)}</p>")
    return "\n".join(content), "".join(toc)


def release(ja):
    # A fixed release record has bilingual paragraphs and two tables. A structural change
    # must be reviewed before we can still claim the summary matches this release.
    source = (DOCS / "quality/1.0.2.md").read_text(encoding="utf-8")
    title, links, intro_ja, intro_en, checks, coverage, counts, limits_ja, limits_en, identity, assets, note = (
        source.strip().split("\n\n"))
    if title != "# Immutive.ValueCollections 1.0.2":
        raise ValueError("Unexpected release evidence")
    # Localize paired labels, keeping numeric ratios (e.g. 302 / 312) intact.
    checks, feed, end = checks.rsplit("|", 2)
    feed_ja, feed_en = feed.split("。")
    note_ja, note_en = note.split("。")
    checks += "|" + (feed_ja + "。" if ja else feed_en) + "|" + end
    note = note_ja + "。" if ja else note_en
    sections = links.split(" · ")
    links = sections[0 if ja else 1] + f" · [GitHub Release]({catalog.REPO}/releases/tag/valuecollections/v1.0.2)"
    blocks = [intro_ja if ja else intro_en, "## 検証結果" if ja else "## Checks", checks, coverage,
              counts, "**制約と未測定項目** " + limits_ja if ja else "**Measurement limits** " + limits_en,
              identity, assets, note, links]
    labels = re.compile(r"([ぁ-んァ-ヶー一-龯]+) / ([A-Za-z]+(?: [A-Za-z]+)*)")
    return title[2:], [labels.sub(r"\1" if ja else r"\2", block) for block in blocks]


def render(site, lang, commit, version=None):
    """A historical report has no API version selector or implicit link to the newest API."""
    ja = lang == "ja"
    locale = "ja/" if ja else ""
    base = "ValueCollections/" + (catalog.prefix(version) if version else "")
    section = "api/" if version else "report/"
    folder = base + locale + section
    rel = "../" * len(Path(folder).parts)
    home = rel + locale
    other = rel + base + ("" if ja else "ja/") + section
    source = catalog.sources(commit) + "ValueCollections/docs/"
    if version:
        label = "API 契約" if ja else "API contracts"
        path = f"{lang}/api.md"
        heading, links, *blocks = (DOCS / path).read_text(encoding="utf-8").strip().split("\n\n")
        title = heading[2:]
        source += path
        blocks.insert(0, links.split(" · ", 1)[1])
        badge = catalog.badge(lang, version)
    else:
        label = "品質評価報告書" if ja else "Quality report"
        title, blocks = release(ja)
        source += "quality/1.0.2.md"
        badge = '<span class="badge">' + ("旧版・非推奨" if ja else "Deprecated") + "</span>"
    body, toc = article(blocks, source)
    robots = '<meta name="robots" content="noindex">' if version in (None, "next") else ""
    top = header(lang, home, other, "ValueCollections", products=switch_targets(site, rel, locale, version),
                 version=version, section=section)
    overview = ("概要" if ja else "Overview") if version else ("製品トップ" if ja else "Product home")
    page = f"""<!doctype html>
<html lang="{lang}"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
{robots}<title>{label} · ValueCollections {version or '1.0.2'} · Immutive</title>
<link rel="stylesheet" href="{rel}portal.css"></head><body class="docs">
{top}
<main class="wrap reading" id="main" tabindex="-1">
<nav class="sidebar" aria-label="ValueCollections">
<details open><summary>ValueCollections</summary>
<a href="../">{overview}</a><a href="./" aria-current="page">{label}</a>
<a class="download" href="{source}">{"原文" if ja else "View source"} {brand.icon("external", 14)}</a></details></nav>
<article class="prose reference">
<div class="report-heading">{badge} {"ValueCollections" if version else label}</div>
<h1 id="title">{escape(title)}</h1>
{body}
</article>
<nav class="toc" aria-label="{"目次" if ja else "Contents"}"><strong>{"このページの内容" if ja else "On this page"}</strong>
{toc}</nav></main>
{footer(lang, home, "ValueCollections")}</body></html>
"""
    destination = site / folder
    destination.mkdir(parents=True, exist_ok=True)
    (destination / "index.html").write_text(page, encoding="utf-8")
