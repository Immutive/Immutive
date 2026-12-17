"""Render the repository's paired guides for a static site mounted at any base URL."""
from html import unescape
from pathlib import Path
import posixpath
import re
from urllib.parse import quote, unquote, urlsplit

from markdown_it import MarkdownIt
from pygments import highlight
from pygments.formatters import HtmlFormatter
from pygments.lexers import get_lexer_by_name
from pygments.util import ClassNotFound


REPOSITORY = "https://github.com/Immutive/StructuralView"
PAGES = "https://immutive.github.io/StructuralView/"
EXTRA_GUIDES = {
    "skills/structuralview/SKILL.md": "docs/separate-projects/",
    "src/StructuralView.Generator/README.md": "docs/generator/",
    "benchmarks/README.md": "docs/benchmarks/",
    "benchmarks/price-sharing.md": "docs/price-sharing/",
    "benchmarks/Competitors/README.md": "docs/competitors/",
    "site/Playground/README.md": "playground/",
}


def sources(root: Path) -> dict[str, str]:
    """Map each English and Japanese source to a site directory, excluding old bookmarks."""
    return guide_routes((root / "docs").glob("*.md"), lambda name: (root / name).is_file())


def guide_routes(documents, exists):
    """Resolve the same pages from a working tree or a Git file listing."""
    guides = dict(EXTRA_GUIDES)
    for file in sorted(documents):
        if file.name.endswith(".en.md"):
            continue
        stem = file.stem.removesuffix(".ja")
        guides[f"docs/{stem}.md"] = "docs/" if stem == "README" else f"docs/{stem}/"

    routes = {}
    for source, route in guides.items():
        japanese = source.removesuffix(".md") + ".ja.md"
        present = exists(source), exists(japanese)
        if not any(present):
            continue
        if not all(present):
            missing, target = (japanese, "ja/" + route) if present[0] else (source, route)
            raise ValueError(f"Missing translation for {target}. Restore {missing}.")
        if route in routes.values():
            raise ValueError(f"Duplicate site directory {route}")
        routes[source] = route
        routes[japanese] = "ja/" + route
    return routes


def _url(root, source, routes, revision, href):
    on_site = href.startswith(PAGES)
    url = urlsplit(href.removeprefix(PAGES))
    if url.scheme or url.netloc or (not on_site and not url.path):
        return href
    parent = "" if on_site else posixpath.dirname(source)
    path = posixpath.normpath(posixpath.join(parent, unquote(url.path)))
    if path == ".." or path.startswith(("../", "/")):
        raise ValueError(f"Link outside repository in {source}: {href}")

    if on_site:
        target = posixpath.relpath(path, routes[source])
        if not url.path or url.path.endswith("/"):
            target += "/"
    elif path in routes:
        target = posixpath.relpath(routes[path], routes[source]) + "/"
    elif path.lower().endswith((".svg", ".gif")):
        media = "assets/media/" + posixpath.basename(path)
        target = posixpath.relpath(media, routes[source])
    else:
        kind = "tree" if (root / path).is_dir() else "blob"
        target = f"{REPOSITORY}/{kind}/{revision}/{path}"
    return url._replace(path=quote(target, safe="/:")).geturl()


def _highlight(code, language, attributes):
    # An empty result asks markdown-it to escape the original source.
    if not language or language == "text":
        return ""
    try:
        lexer = get_lexer_by_name(language, stripnl=False, ensurenl=False)
    except ClassNotFound:
        return ""
    return highlight(code, lexer, HtmlFormatter(nowrap=True))


def _heading_id(heading, seen):
    # Match eng/verify_docs.py, including punctuation, repeated spaces and duplicate headings.
    title = re.sub(r"\[([^\]]+)\]\([^)]+\)", r"\1", heading.strip())
    base = re.sub(r"[^\w -]", "", title.lower()).replace(" ", "-")
    name = base
    number = 0
    while name in seen:
        number += 1
        name = f"{base}-{number}"
    seen.add(name)
    return name


def _intro(md, tokens):
    # The first links after the title duplicate site navigation. Keep links to examples,
    # benchmarks and project status that share the same paragraph.
    for i in (0, 3):  # A tagline may precede the language switch.
        if i >= len(tokens) or tokens[i].type != "paragraph_open":
            return
        line = tokens[i + 1].content
        if not line.startswith(("[日本語](", "[English](")):
            continue
        separator = " · " if " · " in line else " ・ "
        navigation = (r"日本語|English|All guides|ガイド一覧|利用ガイド|Website|公式サイト"
                      r"|Online guides|オンラインガイド")
        links = [part for part in line.split(separator)
                 if not re.fullmatch(rf"\[(?:{navigation})\]\([^)]+\)", part)]
        if links:
            tokens[i + 1] = md.parseInline(separator.join(links))[0]
        else:
            del tokens[i:i + 3]
        return


# The README includes a literal sample table and several guides use disclosure blocks.
# Permit only their static tags and named anchors. Fenced HTML always remains code.
_TAG = re.compile(
    r'</?(?:details|summary|table|thead|tbody|tr|td|th|em)>|<th scope="(?:row|col)">'
    r'|<a (?:id|name)="[\w.-]+">|</a>'
)


def _plain(inline):
    return "".join(" " if child.type in {"softbreak", "hardbreak"} else child.content
                   for child in inline.children if child.type != "html_inline")


def render(root: Path, source: str, routes: dict[str, str], revision: str, *, markdown=None) -> dict:
    """Return the plain H1, article HTML, H2/H3 navigation and text grouped by heading."""
    if markdown is None:
        markdown = (root / source).read_text(encoding="utf-8")
    # SKILL.md starts with YAML metadata for the agent.
    markdown = re.sub(r"\A---\n.*?\n---\n", "", markdown, count=1, flags=re.S)
    md = MarkdownIt("commonmark", {"highlight": _highlight}).enable(["table", "strikethrough"])
    tokens = md.parse(markdown)
    if not tokens or tokens[0].type != "heading_open" or tokens[0].tag != "h1":
        raise ValueError(f"Expected a title in {source}")
    title = _plain(tokens[1])
    seen = set()
    _heading_id(tokens[1].content, seen)
    del tokens[:3]
    _intro(md, tokens)

    # Playground can also be generated separately from the guide articles.
    routes = {"site/Playground/README.md": "playground/", "site/Playground/README.ja.md": "ja/playground/",
              **routes}
    toc = []
    text = []
    boundaries = [(0, "", "")]
    for i, token in enumerate(tokens):
        if token.type == "heading_open":
            heading = tokens[i + 1]
            slug = _heading_id(heading.content, seen)
            token.attrSet("id", slug)
            boundaries.append((len(text), slug, _plain(heading)))
            if token.tag in ("h2", "h3"):
                toc.append((int(token.tag[1]), slug, _plain(heading)))
        elif token.type == "inline":
            text.append(_plain(token))
            for child in token.children:
                if child.type in ("link_open", "image"):
                    attr = "src" if child.type == "image" else "href"
                    child.attrSet(attr, _url(root, source, routes, revision, child.attrGet(attr)))
                elif child.type == "html_inline" and "<" in _TAG.sub("", child.content):
                    raise ValueError(f"Unexpected inline HTML in {source}")
        elif token.type in ("fence", "code_block"):
            text.append(token.content)
        elif token.type == "html_block":
            plain = _TAG.sub(" ", token.content)
            if "<" in plain:
                raise ValueError(f"Unexpected HTML in {source}")
            text.append(unescape(plain))

    # Apply the same scrolling container to Markdown and literal HTML tables.
    html = md.renderer.render(tokens, md.options, {})
    html = html.replace("<table>", '<div class="table-scroll"><table>').replace("</table>", "</table></div>")

    def plain(parts):
        return " ".join(" ".join(parts).split())

    # Retain the introductory paragraph at the page URL and link the rest to the rendered heading IDs.
    # 冒頭はページの URL へ、それ以降は実際に出力する見出しの ID へリンクする。
    sections = []
    for i, (start, slug, heading) in enumerate(boundaries):
        end = boundaries[i + 1][0] if i + 1 < len(boundaries) else len(text)
        if heading:
            start += 1
        sections.append([slug, heading, plain(text[start:end])])
    return {"title": title, "html": html, "toc": toc, "text": plain(text), "sections": sections}
