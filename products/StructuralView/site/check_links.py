"""Check a finished GitHub Pages tree without contacting external sites."""
from html.parser import HTMLParser
from pathlib import Path
import posixpath
import re
from urllib.parse import unquote, urljoin, urlsplit

SITE = "https://immutive.github.io/StructuralView/"
PLAYGROUND_BASES = {"playground/index.html": "../", "ja/playground/index.html": "../../"}
PLACEHOLDER = re.compile(r"{{\s*[\w.-]+\s*}}|{%[^%]+%}|@@[A-Z_]+@@|#\[\.\{fingerprint\}\]")


class Page(HTMLParser):
    def __init__(self, html):
        super().__init__()
        self.language = ""
        self.bases = []
        self.ids = set()
        self.duplicates = set()
        self.links = []
        self.feed(html)
        self.close()

    def handle_starttag(self, tag, attrs):
        props = dict(attrs)
        if tag == "html":
            self.language = props.get("lang") or ""
        if tag == "base":
            self.bases.append(props.get("href"))
            return
        anchor = props.get("id") or (tag == "a" and props.get("name"))
        if anchor:
            if anchor in self.ids:
                self.duplicates.add(anchor)
            self.ids.add(anchor)
        for attr in ("href", "src", "poster", "xlink:href"):
            if props.get(attr):
                self.links.append(props[attr])


def check(output_dir: Path):
    """Resolve relative URLs at /StructuralView/, including the Playground's base."""
    site = urlsplit(SITE)
    errors = []
    pages = {}
    required = {"index.html", "ja/index.html", "docs/index.html", "ja/docs/index.html", *PLAYGROUND_BASES}
    for file in sorted(output_dir.rglob("*.html")):
        name = file.relative_to(output_dir).as_posix()
        html = file.read_text(encoding="utf-8")
        pages[name] = page = Page(html)
        if name.startswith(("docs/", "ja/docs/")):
            required.add(name[3:] if name.startswith("ja/") else "ja/" + name)
        language = "ja" if name.startswith("ja/") else "en"
        if page.language.split("-")[0] != language:
            errors.append(f"{name}: expected lang={language}")
        if page.bases != ([PLAYGROUND_BASES[name]] if name in PLAYGROUND_BASES else []):
            errors.append(f"{name}: unexpected base {page.bases}")
        if page.duplicates:
            errors.append(f"{name}: duplicate ids {sorted(page.duplicates)}")
        if match := PLACEHOLDER.search(html):
            errors.append(f"{name}: unresolved template {match.group()}")

    errors.extend(f"Missing page: {name}" for name in sorted(required - pages.keys()))
    errors.extend(f"Markdown in output: {file}" for file in output_dir.rglob("*.md"))
    for name, page in pages.items():
        base = urljoin(SITE + name, PLAYGROUND_BASES.get(name, ""))
        for link in page.links:
            url = urlsplit(urljoin(base, link))
            if url.hostname != site.hostname:
                continue
            path = posixpath.normpath(unquote(url.path).replace("\\", "/"))
            if not (path + "/").startswith(site.path):
                errors.append(f"{name}: outside /StructuralView/ → {link}")
                continue
            target = path.removeprefix(site.path.rstrip("/")).lstrip("/")
            if (output_dir / target).is_dir():
                target = posixpath.join(target, "index.html")
            if target.lower().endswith(".md") or not (output_dir / target).is_file():
                errors.append(f"{name}: invalid local link → {link}")
            elif target in pages and url.fragment and unquote(url.fragment) not in pages[target].ids:
                errors.append(f"{name}: missing anchor → {link}")

    if errors:
        raise RuntimeError(f"{len(errors)} site errors\n" + "\n".join(errors[:20]))
