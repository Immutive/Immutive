"""Connect the concepts guide to the results from site/OrderSample/Tour.cs."""
from html import escape
import json
import re

from icons import icon


def checked_choices(source, sample):
    """Keep GitHub's plain table, the order drawing and the six compiled views in sync."""
    table = re.search(r'<div class="table-scroll"><table>.*?<tbody>(.*?)</tbody>\s*</table></div>', source, re.S)
    if not table:
        raise ValueError("Missing shipping choices in the concepts guide.")
    rows = [re.findall(r"<td[^>]*>([^<]*)</td>", row) for row in re.findall(r"<tr>(.*?)</tr>", table[1], re.S)]
    if len(rows) != 3 or any(len(r) != 5 or not r[0].strip() for r in rows):
        raise ValueError("Expected three shipping choices, counts and two price pairs.")
    if len({row[0] for row in rows}) != 3:
        raise ValueError("Each shipping option needs a distinct label.")

    reports = {}
    for report in sample["reports"]:
        index = 2 if report["hide"] else int(report["shipping"])
        variant = ("extended" if report["extended"] else "base") + str(index)
        values = json.loads(report["json"])["blocks"][0]["rows"]
        # The report also contains localized group rows. Compare the numeric values only.
        pairs = [" → ".join(row[1:3]) for row in values if row[1][:1].isdigit()]
        counts = [str(report["ChangeCount"]), str(report["HiddenChangeCount"])]
        expected = rows[index][3:5 if report["extended"] else 4]
        if index == 1:
            expected.append(f'{sample["before"]["Shipping"]} → {sample["after"]["Shipping"]:.2f}')
        if (variant in reports or counts != rows[index][1:3] or pairs != expected
                or (report["hide"] and not report["shipping"])):
            raise ValueError(f"Check the compiled comparison against the concepts table for {variant}.")
        reports[variant] = report
    if len(reports) != 6:
        raise ValueError("Missing a comparison in the concepts guide.")
    return table, [r[0] for r in rows], reports


def illustrate_concepts(article, sample, t):
    source = article["html"]
    table, fees, reports = checked_choices(source, sample)
    formats = [("flat", t("Table", "表")), ("tree", t("Tree", "ツリー")),
               ("markdown", "Markdown"), ("html", "HTML"), ("json", "JSON"), ("xml", "XML")]
    options = "".join(f'<option value="{key}">{label}</option>' for key, label in formats)
    policies = "".join(f'<option value="{idx}">{label}</option>' for idx, label in enumerate(fees))
    shipping = t("Shipping", "送料")
    price = t("Unit price", "単価")
    quantity = t("Quantity", "数量")
    subtotal = t("Subtotal", "小計")

    def line(item, extra=False):
        attr = ' id="extra-line" hidden' if extra else ' class="chosen-line"'
        return f"""<div{attr}><b>ID {item["Id"]}</b>
<span>{price} <strong>{item["UnitPrice"]}</strong></span>
<span>{quantity} <strong>{item["Quantity"]}</strong></span></div>"""

    def snapshot(order, after):
        return f"""<div class="snapshot"><b>{t("After", "変更後") if after else t("Before", "変更前")}</b>
<div class="fee">{shipping} <strong>{order["Shipping"]:,.2f}</strong></div>
{line(sample["extra"], True) if after else ""}{line(order["Lines"][0])}</div>"""

    def template(key, report):
        # Only trusted library HTML becomes markup. Source formats must remain literal.
        # ライブラリが生成した表示用 HTML だけを展開し、各形式のソースは文字列として扱う。
        raw = "".join(f'<pre data-format="{fmt}"><code>{escape(report[fmt])}</code></pre>'
                      for fmt, _ in formats[2:])
        return f"""<template id="report-{key}" data-count="{report["ChangeCount"]}" data-hidden="{report["HiddenChangeCount"]}">
<div data-format="flat">{report["html"]}</div><div data-format="tree">{report["tree"]}</div>{raw}</template>"""

    figure = f"""<section id="tour" aria-label="{t("Explore the order", "注文を図で試す")}" hidden>
<div class="tour-options">
<label><input id="add-line" type="checkbox">{t("Add line 8", "明細 8 を追加")}</label>
<label><input id="extend" type="checkbox">{t("Add subtotal", "小計を追加")}</label>
<label>{shipping}<select id="fee-policy">{policies}</select></label>
</div>
<div class="tour-scene">
<div class="definition">
<div class="tour-heading">{icon("tree")}{t("Schema", "スキーマ")}</div>
<ul><li>{t("Order", "注文")}<ul>
<li><span class="fee">{shipping}</span></li>
<li>{t("Lines", "明細")} <small>{t("0 or more", "0 件以上")}</small><ul>
<li>ID <small>{t("key", "キー")}</small></li>
<li><span class="chosen">{price}</span></li>
<li>{quantity}</li>
<li id="pricing" hidden>{t("Pricing", "計算")}<ul><li><span class="chosen">{subtotal}</span></li></ul></li>
</ul></li></ul></li></ul>
</div>
<div class="inputs-view">
<div class="tour-heading">{icon("layers")}{t("Snapshots", "スナップショット")}</div>
<div>{snapshot(sample["before"], False)}{snapshot(sample["after"], True)}</div>
</div></div>
<div class="selection-bar">{icon("check")}{t("Selected", "選択中")} <b>{t("Line 7", "明細 7")} · {price}<span id="with-subtotal" hidden> + {subtotal}</span><span id="with-fee" hidden> + {shipping}</span></b></div>
<div class="tour-output">
<div><output id="tour-count" aria-live="polite"></output>
<label>{t("Output", "出力")}<select id="tour-format">{options}</select></label></div>
<div id="tour-report"></div></div>
{"".join(template(key, report) for key, report in reports.items())}
</section>"""
    article["html"] = source[:table.start()] + figure + source[table.start():]
