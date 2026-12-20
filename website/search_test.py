"""Find task destinations using the result links shown by the built search dialog."""
import csv
from fnmatch import fnmatchcase
from pathlib import Path
import re

from playwright.sync_api import expect


def queries(lang, packages):
    available = {p.rsplit(".", 1)[-1].lower() for p in packages} | {"core"}
    with Path(__file__).with_name("search_queries.tsv").open(encoding="utf-8") as source:
        for row in csv.DictReader(source, delimiter="\t"):
            if set(row["package"].lower().split("+")) <= available:
                for term in row[lang].split("|"):
                    yield term, row["expected"].split("|")


def indexes(page):
    return page.evaluate("""() => performance.getEntriesByType("resource")
        .map(entry => entry.name).filter(url => new URL(url).pathname.includes("/search."))""")


def measure(page, base, lang, packages):
    """An exact path and fragment count. Only API signature hashes vary by build."""
    page.goto(base)
    if indexes(page):
        raise AssertionError("Search index requested before opening the dialog")
    page.locator("#search-open").click()
    results = page.locator("#search-results a")
    expect(results.first).to_be_visible()
    for term, targets in queries(lang, packages):
        page.locator("#search-input").fill(term)
        paths = results.evaluate_all("""(links, base) => links.slice(0, 5)
            .map(a => a.href.startsWith(base) ? a.href.slice(base.length) : a.href)""", base)
        rank = next((k for k, path in enumerate(paths, 1)
                     if any(fnmatchcase(path, target) for target in targets)), None)
        yield term, rank, paths
    page.keyboard.press("Escape")


def check_queries(page, base, lang, packages):
    observed = list(measure(page, base, lang, packages))
    scores = [sum(rank is not None and rank <= k for _, rank, _ in observed) for k in (1, 3, 5)]
    print(f"{lang} search Top1/3/5 {scores} of {len(observed)}")
    api = {term for term, targets in queries(lang, packages) if targets[0].startswith("api/")}
    missed = [(term, rank, paths) for term, rank, paths in observed
              if rank is None or rank > (1 if term in api else 3)]
    if missed:
        raise AssertionError(f"{lang} search outside Top1 for API or Top3 for tasks: {missed}")

    page.locator("#search-open").click()
    box = page.locator("#search-input")
    first = page.locator("#search-results a").first
    # Exploratory queries found in the independent walkthrough, outside the fixed benchmark.
    for term in (["段階導入", "切り戻し"] if lang == "ja" else ["gradual adoption", "roll back"]):
        box.fill(term)
        expect(first).to_have_attribute("href", re.compile(r"adoption/#measure$"))
    if "Immutive.StructuralView.Editing" in packages:
        box.fill("マイナス記号" if lang == "ja" else "minus sign")
        expect(first).to_have_attribute("href", re.compile(r"editing/#input$"))
        box.fill("変更を取り消す" if lang == "ja" else "undo last edit")
        expect(first).to_have_attribute("href", re.compile(r"editing/#history$"))
        expect(first.locator("small")).to_have_text(re.compile(r"^Editing · .+"))
        box.fill("EditSession.Undo()")
        expect(first).to_have_attribute("href", re.compile(r"#member-undo-"))
        expect(first.locator("small")).to_have_text(re.compile(r"^Editing · .+"))
    box.fill("NoSuchTerm_StructuralView")
    expect(first).to_have_count(0)
    page.keyboard.press("Escape")
    version_root = base.removesuffix("ja/") if lang == "ja" else base
    revision = page.locator("html").get_attribute("data-search")
    if indexes(page) != [f"{version_root}search.{lang}.json?rev={revision}"]:
        raise AssertionError(f"Expected one revisioned {lang} index, got {indexes(page)}")
