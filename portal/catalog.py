"""Build localized search entries only from checked, versioned sources."""
from html import escape
import json
import re
from urllib.parse import urlsplit, unquote

PROJECT = "/Immutive/"
PROJECT_SV = "https://immutive.github.io" + PROJECT + "StructuralView/"
REPO = "https://github.com/Immutive/Immutive"
QUALITY_POLICY = REPO + "/blob/main/docs/quality.md"
SOURCES = REPO + "/blob/main/products/"
VC = SOURCES + "ValueCollections/"
REPORT = VC + "docs/quality/1.0.2.md"
APP_NAMES = {"ConfigurationEditor": "Configuration Editor", "BusinessDataManagement": "Business Data Management",
             "FactorySimulator": "Immutive Factory Simulator",
             "DeviceControl": "Device Control", "DataProcessing": "Data Processing", "Reporting": "Reporting"}
NAMES = {
    "StructuralView": "StructureSchema 表示 差分 構造 変更点 編集 comparison tree diff edit",
    "Invariants": "TryCreate GenerateInvariantFactory 不変条件 生成 不正な値 検証 construction validation",
    "ValueCollections": "IValueList ValueList 値等価性 比較 リスト 一致 Equals collections equality record",
    "Immutability": "Immutable IMM001 IMM002 可変性 可変状態 不変性 診断 ビルド 警告 エラー analyzer mutable state build error",
    "Purity": "Pure PureByDefault C# Roslyn 隠れた入力 時計 時刻 副作用 hidden inputs clock side effects analyzer",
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


def has_sv(site):
    return (site / "StructuralView/next/index.html").is_file()


def sources(commit):
    if not re.fullmatch(r"[a-f0-9]{40}(?:[a-f0-9]{24})?", commit):
        raise ValueError("Expected the exact Git commit")
    return f"{REPO}/blob/{commit}/products/"


def stage(version):
    if version == "next":
        return "dev"
    if not re.fullmatch(r"(?:0|[1-9][0-9]*)(?:\.(?:0|[1-9][0-9]*)){2}(?:-(?:alpha|beta|rc|preview)\.[1-9][0-9]*)?", version):
        raise ValueError(f"Not a public version: {version}")
    return "preview" if "-" in version else "stable"


def prefix(version):
    return "next/" if stage(version) == "dev" else f"v/{version}/"


def description(lang, version):
    ja = lang == "ja"
    if version == "next":
        return "開発版（main）" if ja else "Development (main)"
    if "-" in version:
        return ("公開プレビュー " if ja else "Public preview ") + version
    return ("安定版 " if ja else "Stable ") + version


def badge(lang, version):
    kind = "badge stable" if stage(version) == "stable" else "badge"
    return f'<span class="{kind}">{escape(description(lang, version))}</span>'


def product_root(site, name):
    return PROJECT_SV if name == "StructuralView" and not has_sv(site) else name + "/"


def write_catalog(site, lang, info, versions, apps):
    ja = lang == "ja"
    locale = "ja/" if ja else ""
    sv = site / "StructuralView"
    rows = []

    def add(title, group, kind, path, text=""):
        rows.append([title, group, kind, path, " ".join(text.split())])

    for name, (purpose, detail) in info.items():
        for version in versions[name]["versions"]:
            path = product_root(site, name) + prefix(version) + locale
            group = "Immutive." + name + " · " + version
            add(name + " · " + purpose, group, stage(version), path, NAMES[name] + " " + detail)
            if name != "StructuralView" and 'id="quality"' in (site / path / "index.html").read_text(encoding="utf-8"):
                add(name + (" の品質評価と制約" if ja else " quality and limitations"), group,
                    stage(version), path + "#quality", "quality checks limitations 品質 評価 検証 制約")
            if name == "Purity":
                add("Purity · " + ("属性と診断" if ja else "Attributes and diagnostics"), group,
                    stage(version), path + "api/", "API Pure Impure PureByDefault AssumePure AssumePureWhen "
                    "PURE001 PURE002 PURE003 PURE004 PURE005 PURE006 editorconfig")
                add("Purity · " + ("実行例と検査の限界" if ja else "Examples and analysis limits"), group,
                    stage(version), path + "guide/", "LINQ lambda ラムダ 例外 スタックトレース 条件 "
                    "exceptions stack traces generics DateTime Invariants Immutability")
            if name == "ValueCollections":
                add("ValueCollections API", group, stage(version), path + "api/", NAMES[name])

    add("品質保証方針" if ja else "Quality policy", "Immutive", "dev", QUALITY_POLICY, "quality policy 品質保証方針")
    for name, url in apps.items():
        if name == "ConfigurationEditor":
            task = "設定の差分表示" if ja else "Compare settings"
            terms = "設定エディター 設定編集 設定変更 バックグラウンド処理 JSON キュー capacity queues"
        elif name == "FactorySimulator":
            task = "生産設定と日産量の変化を比較" if ja else "Compare production settings and daily output"
            terms = "工場 生産 工程 設備 速度 律速 電力 シミュレーター factory simulator bottleneck throughput energy"
        elif name == "BusinessDataManagement":
            task = "注文を編集・在庫を確認" if ja else "Edit orders and check inventory"
            terms = "ビジネスデータ管理 業務データ管理 注文と在庫 受注 商品 在庫 SQLite Orders inventory"
        elif name == "DeviceControl":
            task = "装置制御で応答消失後に指示と記録を照合" if ja else "Reconcile a lost reply"
            terms = "StateMachines WorkflowLab 装置制御 外部操作 応答消失 照合 復旧 device recovery"
        elif name == "DataProcessing":
            task = "データ処理で入力を訂正して再集計" if ja else "Correct readings and recalculate a total"
            terms = "StateMachines WorkflowLab データ処理 取り込み 取込 変換 集計 import transform aggregate"
        elif name == "Reporting":
            task = "レポーティングで発行条件を確認" if ja else "Check whether a count is ready to publish"
            terms = "StateMachines WorkflowLab レポーティング レポート 発行 母集団 検証 CSV publish report"
        else:
            raise ValueError(f"Unknown sample app: {name}")
        add(APP_NAMES[name] + " · " + task, "サンプルアプリ" if ja else "Sample app", "dev", url, name + " " + terms)

    add("ValueCollections 1.0.2", "品質報告" if ja else "Quality report", "archive",
        f"ValueCollections/{locale}report/", "quality 品質 成績")
    root = product_root(site, "StructuralView")
    for version in versions["StructuralView"]["versions"]:
        branch = prefix(version)
        kind = stage(version)
        path = sv / branch / f"search.{lang}.json"
        source = json.loads(path.read_bytes()) if path.exists() else []
        playground = locale + "playground/"
        has_playground = (sv / branch / playground / "index.html").is_file()
        if has_playground:
            intro = " ".join(r["title"] + " " + r["text"] for r in source if r["url"] == playground)
            add("Playground · " + ("差分表示を試す" if ja else "Try a diff"), "StructuralView " + version,
                kind, root + branch + playground, "StructuralView 差分 比較 diff " + intro)
        for row in source:
            if has_playground and row["url"] == playground:
                continue
            add(row["title"], f'StructuralView {version} · {row["page"]}', kind,
                root + branch + localized(row["url"], ja), row["text"])
        for slug, name in (("core", ""), ("validation", ".Validation"), ("editing", ".Editing"),
                           ("blazor", ".Blazor"), ("winforms", ".WinForms"), ("wpf", ".Wpf")):
            target = branch + locale + slug + "/"
            if not (sv / target / "index.html").is_file():
                target = branch + locale
            add("Immutive.StructuralView" + name, "NuGet · " + version, kind, root + target, slug)

    if (site / "quality/index.json").is_file():
        for f in sorted((site / "quality").glob("*/*/candidate/*/index.html")):
            name, version, _, commit, _ = f.relative_to(site / "quality").parts
            add(name + " " + version, ("候補 " if ja else "Candidate ") + commit[:12], "candidate",
                f.relative_to(site).as_posix(), "品質候補 quality candidate " + commit)
    (site / f"catalog.{lang}.json").write_text(
        json.dumps(rows, ensure_ascii=False, separators=(",", ":")), encoding="utf-8")


def form(rel, lang):
    def t(ja, en):
        return ja if lang == "ja" else en
    options = (f'<option value="stable">{t("安定版", "Stable")}</option>'
               f'<option value="preview">{t("公開プレビュー", "Public preview")}</option>'
               f'<option value="dev">{t("開発版", "Development")}</option>')
    sample = t("例　差分、TryCreate、ValueList","Try diff, TryCreate or ValueList")
    from brand import icon
    return f"""<dialog id="search" aria-labelledby="search-title">
<form role="search" id="lookup" data-root="{rel or './'}" hidden>
<div class="search-heading"><label id="search-title" for="query">{t("製品・ガイド・アプリ・品質評価を検索", "Search products, guides, apps and quality reports")}</label>
<button type="button" aria-label="{t('閉じる','Close')}" id="close-search">{icon('close')}</button></div>
<div class="fields">{icon('search',22)}<input type="search" id="query" placeholder="{sample}" maxlength="100">
<select id="stage" aria-label="{t("対象の版", "Version scope")}">
<option value="all">{t("すべての版", "All versions")}</option>
{options}
<option value="archive">{t("旧版（非推奨）", "Deprecated")}</option></select></div>
<p role="status" id="found"></p><ul id="hits"></ul>
<button type="button" id="more" hidden>{t("さらに表示", "Show more")}</button></form></dialog>
<script defer src="{rel}lookup.js"></script>"""


def not_found(site, base=PROJECT):
    from brand import not_found
    # A missing URL can be several directories deep. Always return to the host-specific entry point.
    (site / "404.html").write_text(f"""<!doctype html><html lang="en"><head><meta charset="utf-8">
<meta name="viewport" content="width=device-width,initial-scale=1">
<meta name="robots" content="noindex"><title>404 · Immutive</title>
<link rel="stylesheet" href="{base}portal.css"></head><body>
{not_found(base, base+"ja/")}</body></html>""", encoding="utf-8")
