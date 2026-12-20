"""Stable reader tasks from #250. These are evidence checks, not a comprehension score."""
import json
import re
from functools import lru_cache
from pathlib import Path

from bs4 import BeautifulSoup

# ID: (guide, relevant sections, evidence on that page). Keep acceptance criteria on the issue.
TASKS = {
    "R01": ("", "demo", "GenerateStructureSchema StructureSchema StructureSchemaKey"),
    "R02": ("validation", "standalone", "101 Range Validate website/validation"),
    "R03": ("editing", "point history commit", "BeginEdit CommitAsync Revert"),
    "R04": ("selection", "keys", "ByKey ByIndex"),
    "R05": ("display", "visibility", "Select ForDisplay"),
    "R06": ("editing", "input commit", "TryBuild HasInvalidInput CommitAsync"),
    "R07": ("editing", "commit", "CommitAsync CommitConfirmedAsync"),
    "R08": ("wpf", "views groups", "CreateWithGroups CreateView GroupColumn"),
    "R09": ("blazor", "start layout lifecycle", "Session Changed Dispose"),
    "R10": ("winforms", "lifetime", "Dispose"),
    "R11": ("guide", "run packages", "SDK quickstart net10.0 NuGet"),
    "R12": ("adoption", "manual", "Single LINQ"),
    "N01": ("editing", "history", "Undo Redo Revert"),
    "N02": ("concepts", "sources compute", "From Define Extend"),
    "N03": ("overview", "dependencies projects", "Blazor Editing StructureRule Core"),
    "N04": ("performance", "evaluation", "HasChanges VisitChanges Changes"),
    "N05": ("editing", "input", "InvalidText HasInvalidInput Problems"),
    "N06": ("guide", "troubleshoot", ".NET 8 net10.0"),
    "N07": ("display", "visibility language", "ForDisplay HiddenChangeCount"),
    "N08": ("adoption", "cost measure", "MIT"),
}


def evaluate(site, lang):
    prefix = site / ("ja" if lang == "ja" else "")
    supplied = set(json.loads((site / "site.json").read_bytes())["packages"])

    @lru_cache(None)
    def page(slug):
        return BeautifulSoup((prefix / slug / "index.html").read_bytes(), "html.parser", from_encoding="utf-8")

    reports = {}
    for task, (slug, anchors, terms) in TASKS.items():
        package = {"blazor": "Blazor", "wpf": "Wpf", "winforms": "WinForms",
                   "editing": "Editing", "validation": "Validation"}.get(slug)
        if task == "N03":
            package = "Blazor"
        if package and "Immutive.StructuralView." + package not in supplied:
            continue
        doc = page(slug)
        article = doc.select_one("article" if slug else "main")
        for anchor in anchors.split():
            if not article.find(id=anchor):
                raise ValueError(f"{task} {lang}: missing {slug}/#{anchor}")
        # Estimate the initial scanning burden of the chosen sections. Exclude code,
        # folded detail and duplicate reference links. This is not a reading time.
        sections = []
        if slug:
            active = False
            for element in article.find_all(recursive=False):
                if element.name == "h2":
                    active = element.get("id") in anchors.split()
                elif element.name == "h1":
                    active = task == "R11"
                if active:
                    sections.append(str(element))
        else:
            sections = [str(article)]
        body = BeautifulSoup("".join(sections), "html.parser")
        contents = body.get_text(" ", strip=True)
        missing = [t for t in terms.split() if t not in contents]
        if missing:
            raise ValueError(f"{task} {lang}: {slug} lacks {missing}")
        if task == "N08" and (not body.select_one("a[href*='migration/']")
                              or ("画面" if lang == "ja" else "screen") not in contents):
            raise ValueError(f"{task} {lang}: missing migration path")
        for hidden in body.select("details:not([open]), [hidden], .sr, script, .try-next, .article-source, .article-end"):
            hidden.decompose()
        lines = sum(len(p.get_text().strip().splitlines()) for p in body.select("pre"))
        for pre in body.select("pre"):
            pre.decompose()
        reports[task] = (len(re.sub(r"\s", "", body.get_text())), lines)
    return reports


if __name__ == "__main__":
    import argparse
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--site", type=Path, required=True)
    args = parser.parse_args()
    for language in ("ja", "en"):
        report = evaluate(args.site, language)
        print(language, report)
