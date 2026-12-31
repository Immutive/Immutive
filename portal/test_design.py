"""Check what every generation path consumes, independently of browser screenshots."""
import json
from pathlib import Path
import re
import tempfile
import unittest

import assemble
import views
from shell import brand

ROOT = Path(__file__).resolve().parents[1]
DESIGN = ROOT / "design"
SV = ROOT / "products/StructuralView/website"


def overrides(source):
    # CSS selectors such as #abc and SVG fragments are not declarations.
    return re.findall(r"(?:[:\s,(])(?:#[a-f\d]{3,8}\b|(?:rgb|hsl|oklch|color)a?\(|(?:white|black)\b(?!-))",
                      re.sub(r"/\*.*?\*/", "", source, flags=re.S), re.I)


class DesignTests(unittest.TestCase):
    def test_local_styles_use_semantic_tokens(self):
        self.assertEqual(3, len(overrides("p{color:#fff;background: rgb(1 2 3);border:1px solid black}")))
        self.assertFalse(overrides("#abc{color:var(--ink);fill:url(#shape); white-space:pre-wrap}"))
        for folder in (DESIGN, ROOT / "portal", SV):
            for path in folder.rglob("*.css"):
                if path.parent == DESIGN and path.name in ("tokens.css", "product-tokens.css"):
                    continue
                with self.subTest(path=path):
                    self.assertEqual([], overrides(path.read_text(encoding="utf-8")))

    def test_shared_output(self):
        with tempfile.TemporaryDirectory() as name:
            site = Path(name) / "portal"
            assemble.build(site)
            views.render_product(site, "ValueCollections", "2.0.0", "a"*64)
            css = (site / "portal.css").read_text(encoding="utf-8")
            self.assertIn("--blue:#2156df", css)
            self.assertIn("data:font/woff2;base64,", css)
            self.assertNotIn("@media (--", css)
            self.assertFalse(set(re.findall(r"var\((--[\w-]+)", css)) - set(re.findall(r"(--[\w-]+):", css)))
            for page in site.rglob("*.html"):
                html = page.read_text(encoding="utf-8")
                self.assertNotRegex(html, r'(?i)<style\b|\sstyle\s*=')
                if page.name != "404.html" and "location.replace(" not in html:
                    if page.relative_to(site).as_posix() == "status/ja/index.html":
                        self.assertIn('<html lang="ja">', html)
                        self.assertNotIn('id="locale-switch"', html)
                        self.assertIn('data-products="' + " ".join(views.PRODUCTS) + '"', html)
                        self.assertIn('href="../../portal.css"', html)
                    else:
                        self.assertIn('id="locale-switch"', html)
                        self.assertEqual(html.count(brand.LOCALE_SCRIPT), 1)
                        self.assertTrue(html.split('id="locale-switch"', 1)[1].split("</a>", 1)[1]
                                        .startswith(brand.LOCALE_SCRIPT))
                    self.assertIn('id="main"', html)
                    if {"v", "next"}.intersection(page.relative_to(site).parts):
                        self.assertIn('id="version"', html)

    def test_portal_links_only_to_staged_apps(self):
        paths = {"configuration-editor": "ConfigurationEditor", "business-data-management": "BusinessDataManagement",
                 "factory-simulator": "FactorySimulator"}
        for staged in ((), ("configuration-editor",), ("business-data-management",), ("factory-simulator",),
                       ("configuration-editor", "business-data-management"), tuple(paths), ("workflow-lab",),
                       (*paths, "workflow-lab")):
            with self.subTest(staged=staged), tempfile.TemporaryDirectory() as name:
                site = Path(name)
                for slug in staged:
                    folder = site / "examples" / slug
                    folder.mkdir(parents=True)
                    (folder / "index.html").touch()
                views.render(site, views.PRODUCTS[1:], commit="a"*40)
                for index, prefix, readme in (("index.html", "", "README.md"), ("ja/index.html", "../", "README.ja.md")):
                    html = (site / index).read_text(encoding="utf-8")
                    self.assertEqual(bool(staged), 'href="#examples"' in html)
                    self.assertEqual(bool(staged), 'id="examples"' in html)
                    lang = "ja" if prefix else "en"
                    results = json.loads((site / f"catalog.{lang}.json").read_bytes())
                    for slug, source in paths.items():
                        url = f"examples/{slug}/?lang={lang}"
                        self.assertEqual(slug in staged, f'href="{prefix}{url}"' in html)
                        self.assertEqual(int(slug in staged), sum(row[2:4] == ["dev", url] for row in results))
                        self.assertEqual(slug in staged, f"/blob/main/examples/{source}/{readme}" in html)
                    lab = "workflow-lab" in staged
                    self.assertEqual(3 if lab else 0, html.count(f"/blob/main/examples/WorkflowLab/{readme}"))
                    for sample, ja, en in (("device", "装置制御", "Device Control"), ("data", "データ処理", "Data Processing"),
                                           ("report", "レポーティング", "Reporting")):
                        url = f"examples/workflow-lab/?lang={lang}&sample={sample}"
                        self.assertEqual(int(lab), html.count(f'href="{prefix}{url.replace("&", "&amp;")}"'))
                        hits = [row for row in results if row[2:4] == ["dev", url]]
                        self.assertEqual(int(lab), len(hits))
                        if lab:
                            self.assertIn(ja if lang == "ja" else en, hits[0][0])
                            self.assertIn(ja if lang == "ja" else en, html)
                            self.assertIn("StateMachines", hits[0][4])

    def test_development_guides_cover_products_without_versioned_sites(self):
        import catalog
        products = json.loads((ROOT / "eng/products.json").read_bytes())["products"]
        with tempfile.TemporaryDirectory() as name:
            site = Path(name) / "site"
            assemble.build(site)
            for lang, locale, readme in [("ja", "ja/", "README.ja.md"), ("en", "", "README.md")]:
                home = (site / locale / "index.html").read_text(encoding="utf-8")
                rows = assemble.read(site / f"catalog.{lang}.json")
                guides = catalog.development(lang)
                self.assertFalse(set(guides) & set(views.PRODUCTS))
                self.assertLessEqual(set(products), {name.lower() for name in (*views.PRODUCTS, *guides)})
                for product in guides:
                    self.assertTrue((ROOT / "products" / product / readme).is_file())
                    path = f"{product}/next/{locale}"
                    self.assertIn(f'href="{("../" if locale else "") + path}"', home)
                    self.assertEqual(["dev"], [row[2] for row in rows if row[3] == path])
                    page = (site / path / "index.html").read_text(encoding="utf-8")
                    self.assertIn(f"/products/{product}/{readme}", page)
                    self.assertIn('id="version-note"', page)
                    self.assertEqual(assemble.read(site / product / "versions.json"),
                                     {"latest": None, "versions": ["next"]})
                self.assertIn("releases/tag/rollingstatistics/v1.0.0-alpha.1", home)

    def test_one_local_version_list_per_task(self):
        with tempfile.TemporaryDirectory() as name:
            site = Path(name)
            versions = {p: {"versions": ["next"]} for p in views.PRODUCTS}
            versions["StructuralView"]["versions"] = ["1.0.1", "1.0.0", "1.0.0-alpha.1", "next"]
            views.render(site, views.PRODUCTS[1:], versions=versions, commit="a"*40)
            for locale in ("", "ja/"):
                html = (site / locale / "index.html").read_text(encoding="utf-8")
                self.assertIn('id="versions"', html)  # discovery fallback on archived pages
                self.assertIn('id="libraries"', html)
                task = html.split('id="StructuralView"')[1].split('id="Invariants"')[0]
                for path in ("v/1.0.1", "v/1.0.0", "v/1.0.0-alpha.1", "next"):
                    self.assertIn(f'StructuralView/{path}/{locale}"', task)
                self.assertEqual(1, html.count("<details class=\"versions\""))

    def test_contrast(self):
        # WCAG 2.2 relative luminance for the normal text and status pairs we own.
        values = dict(re.findall(r"(--[\w-]+):#([\da-f]{3,6});", brand.css("tokens.css")))

        def luminance(name):
            value = values["--" + name]
            if len(value) == 3:
                value = "".join(c * 2 for c in value)
            channels = [int(value[i:i + 2], 16) / 255 for i in (0, 2, 4)]
            linear = [c / 12.92 if c <= .04045 else ((c + .055) / 1.055) ** 2.4 for c in channels]
            return sum(a * b for a, b in zip(linear, (.2126, .7152, .0722)))

        for background, foregrounds in {
            "paper": ["ink", "body", "muted", "blue"],
            "dark": ["code", "code-label", "syntax-comment", "syntax-string",
                     "syntax-keyword", "syntax-number", "syntax-function", "syntax-name"],
            "soft": ["muted", "blue"], "hover": ["blue", "pressed", "muted"],
            "warning-bg": ["warning", "body"], "success-bg": ["success"],
            "danger-bg": ["danger", "body"],
        }.items():
            for foreground in foregrounds:
                lo, hi = sorted(map(luminance, [foreground, background]))
                self.assertGreaterEqual((hi + .05) / (lo + .05), 4.5, (foreground, background))

    def test_sv_components_resolve_in_a_product_build(self):
        styles = (brand.stylesheet(fonts="assets") + brand.css("product-tokens.css")
                  + brand.css(SV / "styles.css") + brand.css(SV / "reference/api.css"))
        self.assertNotIn("--at-", styles + brand.script())
        self.assertNotRegex(styles, r"var\(--[\w-]+\)[\da-f]")
        self.assertFalse(set(re.findall(r"var\((--[\w-]+)", styles)) - set(re.findall(r"(--[\w-]+):", styles)))
