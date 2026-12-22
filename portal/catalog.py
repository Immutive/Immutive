"""Build localized search entries only from checked, versioned sources."""
import json
from urllib.parse import urlsplit, unquote

PROJECT = "/Immutive/"
PROJECT_SV = "https://immutive.github.io" + PROJECT + "StructuralView/"
EXTERNAL = "https://immutive.github.io/StructuralView/"
VC_RELEASE = "https://github.com/Immutive/ValueCollections/releases/tag/v1.0.2"
NAMES = {
    "StructuralView": "StructureSchema 表示 差分 構造 comparison tree diff",
    "Invariants": "TryCreate GenerateInvariantFactory 不変条件 生成 construction",
    "ValueCollections": "IValueList ValueList 値等価性 比較 Equals collections equality",
    "Immutability": "Immutable IMM001 IMM002 可変性 不変性 診断 analyzer mutable state",
}


def localized(path, ja):
    if not isinstance(path, str):
        raise ValueError("Expected a relative guide URL")
    url = urlsplit(path)
    decoded = unquote(url.path)
    if (url.scheme or url.netloc or url.query or not decoded or decoded.startswith("/")
            or "\\" in decoded or ".." in decoded.split("/") or decoded.startswith("ja/") != ja):
        raise ValueError(f"Invalid guide path {path}")
    return path


def write_catalog(site, lang, info):
    ja = lang == "ja"
    locale = "ja/" if ja else ""
    sv = site / "StructuralView"
    rows = []
    def add(title, group, kind, path, text=""):
        rows.append([title, group, kind, path, " ".join(text.split())])

    for name, (purpose, description) in info.items():
        base = EXTERNAL if name == "StructuralView" and not sv.is_dir() else name + "/"
        if name == "StructuralView":
            base += "next/"
        add(name + " · " + purpose, "Immutive." + name, "dev", base + locale, NAMES[name] + " " + description)

    add("ValueCollections 1.0.2", "GitHub Release", "stable", VC_RELEASE, NAMES["ValueCollections"])
    add("ValueCollections 1.0.2", "品質報告" if ja else "Quality report", "stable",
        "https://github.com/Immutive/ValueCollections/blob/main/docs/quality/1.0.2.md",
        "release quality 品質 成績")
    for section, kind, label in (("api", "dev", "API"), ("report", "stable", "1.0.2 · " + ("品質報告" if ja else "Quality report"))):
        target = f"ValueCollections/{locale}{section}/"
        if (site / target / "index.html").is_file():
            add("ValueCollections " + label, "Immutive.ValueCollections", kind, target, NAMES["ValueCollections"])
    versions = json.loads((sv / "versions.json").read_bytes())["versions"] if sv.exists() else ["next"]
    links = []
    for version in versions:
        kind = "dev" if version == "next" else "stable"
        prefix = "next/" if version == "next" else f"v/{version}/"
        root = "StructuralView/" if sv.exists() else EXTERNAL
        links.append((root + prefix + locale, version))
        if kind == "stable":
            add("StructuralView " + version, "公開版" if ja else "Released", kind,
                root + prefix + locale, NAMES["StructuralView"])
        path = sv / prefix / f"search.{lang}.json"
        source = json.loads(path.read_bytes()) if path.exists() else []
        for row in source:
            add(row["title"], f'StructuralView {version} · {row["page"]}', kind,
                root + prefix + localized(row["url"], ja), row["text"])
        if version == "next":
            for slug, name in (("core", ""), ("validation", ".Validation"), ("editing", ".Editing"),
                               ("blazor", ".Blazor"), ("winforms", ".WinForms"), ("wpf", ".Wpf")):
                target = prefix + locale + slug + "/"
                if not (sv / target / "index.html").is_file():
                    target = prefix + locale
                add("Immutive.StructuralView" + name, "NuGet · next", kind, root + target, slug)

    for f in sorted((site / "quality").glob("*/*/candidate/*/index.html")):
        name, version, _, commit, _ = f.relative_to(site / "quality").parts
        add(name + " " + version, ("候補 " if ja else "Candidate ") + commit[:12], "candidate",
            f.relative_to(site).as_posix(), "品質候補 quality candidate " + commit)
    (site / f"catalog.{lang}.json").write_text(
        json.dumps(rows, ensure_ascii=False, separators=(",", ":")), encoding="utf-8")
    return links


def form(rel, lang, companion=False):
    def t(ja, en):
        return ja if lang == "ja" else en
    options = (f'<option value="guide">{t("ガイド", "Guide")}</option>' if companion else
               f'<option value="dev">{t("開発版", "Development")}</option>'
               f'<option value="candidate">{t("品質評価の候補", "Quality candidates")}</option>')
    sample = t("例　差分、TryCreate、ValueList","Try diff, TryCreate or ValueList")
    from brand import icon
    return f"""<dialog id="search" aria-labelledby="search-title">
<form role="search" id="lookup" data-root="{rel or './'}" hidden>
<div class="search-heading"><label id="search-title" for="query">{t("製品・ガイド・品質報告を検索", "Search products, guides and quality reports")}</label>
<button type="button" aria-label="{t('閉じる','Close')}" id="close-search">{icon('close')}</button></div>
<div class="fields">{icon('search',22)}<input type="search" id="query" placeholder="{sample}" maxlength="100">
<select id="stage" aria-label="{t("対象の版", "Version scope")}">
<option value="all">{t("すべての版", "All versions")}</option>
<option value="stable">{t("公開版", "Released")}</option>
{options}</select></div>
<p role="status" id="found"></p><ul id="hits"></ul>
<button type="button" id="more" hidden>{t("さらに表示", "Show more")}</button></form></dialog>
<script defer src="{rel}lookup.js"></script>"""


def not_found(site, base="/"):
    from brand import not_found
    # A missing URL can be several directories deep. Always return to the host-specific entry point.
    (site / "404.html").write_text(f"""<!doctype html><html lang="en"><head><meta charset="utf-8">
<meta name="viewport" content="width=device-width,initial-scale=1">
<meta name="robots" content="noindex"><title>404 · Immutive</title>
<link rel="stylesheet" href="{base}portal.css"></head><body>
{not_found(base, base+"ja/")}</body></html>""", encoding="utf-8")
