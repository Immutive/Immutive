"""Connect the product generator to the shared design in a checkout or its source ZIP."""
from pathlib import Path
import sys

HERE = Path(__file__).resolve().parent
ROOT = HERE.parent
sys.path.insert(0, str(ROOT if (ROOT / "design").is_dir() else ROOT.parents[1]))
from design import brand  # noqa: E402

PORTAL = "https://immutive.github.io/Immutive/"
REPO = "https://github.com/Immutive/Immutive"


def product_source(commit, view="blob"):
    return f"{REPO}/{view}/{commit}/products/StructuralView"


def products(lang, local, invariants):
    links = {"Immutive": PORTAL + ("ja/" if lang == "ja" else ""), "StructuralView": local}
    if invariants:
        links["Invariants"] = local + "invariants/"
    readme = "README.ja.md" if lang == "ja" else "README.md"
    links["ValueCollections"] = f"{REPO}/blob/main/products/ValueCollections/{readme}"
    return links


def dress_report(path, revision):
    """Style the new site's copy only. Leave all evidence and previous releases intact."""
    from bs4 import BeautifulSoup

    page = BeautifulSoup(path.read_text(encoding="utf-8"), "html.parser")
    page.head.style.replace_with(page.new_tag("link", rel="stylesheet", href=f"../../styles.css?rev={revision}"))
    page.main.header.name = "div"
    package, version = page.h1.get_text().split(" ", 1)
    page.h1.string = package + " "
    label = page.new_tag("span")
    label.string = version
    page.h1.append(label)
    page.main["class"] = ["wrap", "prose", "report"]
    page.main["id"] = "main"
    bar = (f'<header><div class="wrap bar">{brand.logo(PORTAL + "ja/")}'
           '<a href="../../ja/invariants/#quality">Invariants</a></div></header>')
    page.main.insert_before(BeautifulSoup(bar, "html.parser"))
    for table in page.main.find_all("table"):
        table.wrap(page.new_tag("div", attrs={"class": "table-scroll", "tabindex": "0"}))
    path.write_text(str(page), encoding="utf-8")
