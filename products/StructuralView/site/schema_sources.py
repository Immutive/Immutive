"""Use one compiled example for the three layers, independent of browser scripting."""
from html import escape
from pathlib import Path
import sys

from first_schema import snippet
from icons import icon
from localized import options, report_options, report_tables

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "eng"))
from schema_sample import compose


def illustrate(article, sample, full, page):
    t = page.t
    source = options("schema", t("Schema source", "定義方法"), [
        ("attributes", t("Attributes", "属性")), ("reflection", t("Reflection", "リフレクション")),
        ("code", t("Code", "コード"))], "attributes")
    scope = options("scope", t("Comparison scope", "比較範囲"), [
        ("all", t("All fields", "全項目")), ("web", "web · Port")], "all")
    definitions = "".join(
        f'<code class="via-{name}">{snippet("schema = " + expression + ";")}</code>'
        for name, expression in sample.choices.items())
    # The full source and the matching declarations live directly below the diagram.
    # 図の直下に同じコードと実際の宣言を掲載する。
    narrow = next(line.strip() for line in sample.selected.splitlines() if "schema.Select(" in line)
    diagram = f"""<figure class="report-demo schema-flow" data-program="{escape(sample.program)}">
<figcaption>{t("Recorded output from the console app. Change the schema source, then narrow the selection.",
                "実行例の出力です。定義方法を切り替えてから、比較範囲を絞ってみてください。")}</figcaption>
<div class="flow-input">
<img src="{page.root}assets/layers.svg" width="174" height="134" alt="">
<div class="flow-step"><strong>1 · {t("Schema", "スキーマ")}</strong>{source}</div>
<div class="flow-line">{definitions}</div>
<div class="flow-step"><strong>2 · {t("Selection (optional)", "選択（任意）")}</strong>{scope}</div>
<div class="flow-line focus-only"><code>{snippet(narrow)}</code></div>
<div class="flow-step"><strong>3 · {t("View", "ビュー")}</strong>
<code>Report(schema, before, after);</code></div>
</div>
{report_options(page)}
<div class="all-only">{report_tables(full)}</div>
<div class="focus-only">{report_tables(sample.focused_output)}</div>
<div class="flow-actions">
<a class="full-code" href="{page.root}assets/SchemaSources.zip" download>{t("Project", "プロジェクト一式")} ↓ ZIP</a>
<button type="button" class="copy-program" hidden>{icon("copy")}<span>{t("Copy Program.cs", "Program.cs をコピー")}</span></button>
</div></figure>"""
    # Keep the accessible Markdown table on GitHub and in search.
    # GitHub と検索では、同じ違いを表で読めるようにする。
    html = article["html"]
    start = html.index('<div class="table-scroll">')
    end = html.index("</table></div>", start) + len("</table></div>")
    if "web" not in html[start:end] or "443" not in html[start:end]:
        raise ValueError("Keep the three-stage fallback table beside the sample.")
    article["html"] = html[:start] + diagram + html[end:]
