"""Check versioned report links in a local GitHub Release rehearsal. No network or writes."""
import argparse
from html.parser import HTMLParser
from pathlib import Path
import re
import sys
from xml.etree import ElementTree as ET
from zipfile import ZipFile

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from eng import release_route, route
from eng.route import require


class Archive(HTMLParser):
    """Keep each JSON link with the row the reader lands on."""

    def __init__(self):
        super().__init__()
        self.lang = None
        self.ids = []
        self.rows = {}
        self.row = None

    def handle_starttag(self, tag, attrs):
        attrs = dict(attrs)
        if "id" in attrs:
            self.ids.append(attrs["id"])
        if tag == "html":
            self.lang = attrs.get("lang")
        elif tag == "li":
            self.row = []
            self.rows[attrs.get("id")] = self.row
        elif tag == "a" and self.row is not None:
            self.row.append(attrs.get("href"))

    def handle_endtag(self, tag):
        if tag == "li":
            self.row = None


def prose(text):
    # Direct inline Markdown links in prose, excluding the examples in these documents.
    text = re.sub(r"^ {0,3}(```|~~~).*?^ {0,3}\1[ \t]*\r?$", "", text, flags=re.M | re.S)
    return re.sub(r"<!--.*?-->|`[^`\n]*`|^ {4}[^\n]*", " ", text, flags=re.M | re.S)


def check_links(text, expected, source):
    links = re.findall(r"(?<![!\\])\[([^\]\n]+)\]\(([^)\s]*/reports/[^)\s]*)\)", text)
    # A release listing several packages can have the right URLs under the wrong names.
    if len(expected) > 1:
        matches = sorted(links) == sorted(expected.items())
    else:
        matches = [url for label, url in links] == list(expected.values())
    require(matches, f"{source}: expected {expected}, found {links}")


def verify(bundle, digest, product, version, commit, notes, site):
    # Identity, SHA-256 and JSON contents are checked independently of the link text.
    release_route.verify(bundle, digest, product, version, "github-release", commit, [])
    spec = route.manifest()[product]
    tag = spec["tagPrefix"] + version
    sections = re.split(r"^## (English|日本語)[ \t]*$", prose(notes.read_text(encoding="utf-8-sig")), flags=re.M)
    require(sections[1::2] == ["English", "日本語"], f"{notes}: expected English and 日本語 sections")
    check_links(sections[0], {}, notes)
    for lang, locale, filename, section in (("en", "", "README.md", sections[2]),
                                           ("ja", "ja/", "README.ja.md", sections[4])):
        page = site / locale / "reports/index.html"
        archive = Archive()
        archive.feed(page.read_text(encoding="utf-8"))
        archive.close()
        require(archive.lang == lang, f"{page}: expected language {lang}")
        targets = {}
        for name in spec["packages"]:
            anchor = f"{name}-{version}"
            url = f"https://immutive.github.io/Immutive/{locale}reports/#{anchor}"
            asset = f"{route.REPOSITORY}/releases/download/{tag}/{name}.json"
            require(archive.ids.count(anchor) == 1 and archive.rows.get(anchor) == ["#" + anchor, asset],
                    f"{page}: expected one {anchor} row with self-link and {asset}")
            package = bundle / "packages" / f"{name}.{version}.nupkg"
            with ZipFile(package) as z:
                spec_xml = ET.fromstring(z.read(name + ".nuspec"))
                require([r.text for r in spec_xml.findall("{*}metadata/{*}readme")] == ["README.md"],
                        f"{package.name}: expected README.md in nuspec")
                require(filename in z.namelist(), f"{package.name}: missing {filename}")
                check_links(prose(z.read(filename).decode("utf-8-sig")), {name: url}, f"{package.name}/{filename}")
            targets[name] = url
        check_links(section, targets, f"{notes} ({lang})")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--bundle", type=Path, required=True)
    parser.add_argument("--digest", required=True)
    parser.add_argument("--product", choices=route.PRODUCTS, required=True)
    parser.add_argument("--version", required=True)
    parser.add_argument("--commit", required=True)
    parser.add_argument("--notes", type=Path, required=True)
    parser.add_argument("--site", type=Path, required=True)
    args = parser.parse_args()
    verify(**vars(args))
    print(f"PASS offline report links: {args.product} {args.version} (en, ja)")


if __name__ == "__main__":
    main()
