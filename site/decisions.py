"""Turn two small Markdown tables into keyboard-operable, verified comparisons on Pages."""
from html import escape
import re

from icons import icon


def _lines(second, t):
    # The example changes the order and the price in one edit. Keep the two tracks visible.
    # 並べ替えと単価の変更を同時に見せ、選ばなかった明細も残す。
    def line(number, price, active):
        state = ' class="tracked"' if active else ""
        return f'<div{state}><b>ID {number}</b><span>{price}</span></div>'

    curve = "M0 25 C50 25 50 75 100 75"
    level = "M0 25 H100"
    path = level if second else curve
    other = "M0 75 H100" if second else "M0 75 C50 75 50 25 100 25"
    return f"""<div class="tracking" aria-hidden="true">
<div>{t("Before", "変更前")}</div><div>{t("After", "変更後")}</div>
<div>{line(7, 100, True)}{line(8, 20, False)}</div>
<svg viewBox="0 0 100 100" preserveAspectRatio="none">
<path d="{other}"/><path d="{path}"/><path d="{path}"/></svg>
<div>{line(8, 20, second)}{line(7, 50, not second)}</div></div>"""


def first_look(outputs, t):
    """Show the mismatch first, using the same input, tracks and numbers as the keys guide."""
    if outputs["48"][49] != "ByKey(7) · ID 7 → 7 · 100 → 50\nByIndex(0) · ID 7 → 8 · 100 → 20":
        raise ValueError("The opening order must match Case48(50).")
    labels, panels = [], []
    for position, label, target, amount, result in (
        (True, t("Compare first lines", "先頭どうしを比べる"), 8, 20, t("Different lines", "別の明細")),
        (False, t("Follow line 7", "明細 7 を追う"), 7, 50, t("Same line", "同じ明細")),
    ):
        control = f"follow-{target}"
        labels.append(f'<input type="radio" name="follow" id="{control}" aria-describedby="{control}-result"'
                      f'{" checked" if position else ""}><label for="{control}">{label}</label>')
        panels.append(f"""<div class="decision-result">{_lines(position, t)}
<div id="{control}-result"><span>{result} · ID 7 → {target}</span>
<strong><span class="sr-only">{t("Unit price", "単価")} </span>100 → {amount}</strong></div></div>""")
    return f"""<fieldset class="decision first-look">
<legend class="sr-only">{t("Which line should the report follow?", "帳票でどの明細を追いますか")}</legend>
{"".join(labels)}<div class="alternatives" aria-live="polite">{"".join(panels)}</div>
<details class="how"><summary>{t("What decides which line I get?", "どの明細を読むか、何で決まる？")}</summary>
<div><div><b>{t("Schema", "スキーマ")}</b>
<div class="mini-tree">{t("Order", "注文")}<div>{t("Lines · 0 or more", "明細 · 0 件以上")}
<div>ID <em class="by-id">{t("key", "キー")}</em></div><div>{t("Unit price", "単価")}</div></div></div></div>
<div><b>{t("Selection", "今回の選択")}</b>
<p class="by-position">{t("Match by position. Read the first line.", "位置で照合し、先頭を読みます。")}<code>ByIndex(0)</code></p>
<p class="by-id">{t("Match by ID. Read line 7.", "ID で照合し、明細 7 を読みます。")}<code>ByKey(7)</code></p></div></div>
</details></fieldset>"""


def _shipping(hide, t):
    included = t("Counted", "数える")
    status = included if hide else t("Excluded", "対象外")
    result = t("Hidden", "非表示") if hide else "—"
    return f"""<div class="shipping-flow" aria-hidden="true">
<div>{t("Field", "項目")}</div><div>{t("Comparison", "比較")}</div><div>{t("Report", "レポート")}</div>
<b>{t("Unit price", "単価")}</b><span>{included}</span><span>100 → 50</span>
<b>{t("Shipping", "送料")}</b><span class="{'counted' if hide else 'skipped'}">{status}</span>
<span class="skipped">{result}</span></div>"""


def illustrate(route, article, outputs, ja):
    """Keep GitHub legible without scripts. Reuse the table labels and verify both alternatives."""
    case = {"docs/keys/": "48", "docs/display/": "49"}.get(route)
    if not case:
        return
    source = article["html"]
    table = re.search(r'<div class="table-scroll"><table>.*?<tbody>(.*?)</tbody>\s*</table></div>', source, re.S)
    if not table or f'href="../../playground/?case={case}&amp;value=50"' not in source:
        raise ValueError(f"Check the table and Playground link for example {case}.")
    rows = [re.findall(r"<td>(.*?)</td>", row) for row in re.findall(r"<tr>(.*?)</tr>", table[1], re.S)]
    if len(rows) != 2 or any(len(row) != 4 for row in rows):
        raise ValueError(f"Expected two choices with four columns in {route}.")

    def t(en, jp):
        return jp if ja else en

    by_line = case == "48"
    legend = t("What should follow the move?", "何を追跡しますか") if by_line else t(
        "How should shipping be handled?", "送料をどう扱いますか")
    labels, panels = [], []
    expected = [] if by_line else ["Unit price · 100 → 50"]
    for i, (label, code, value, detail) in enumerate(rows):
        api = re.fullmatch(r"<code>([^<]+)</code>", code)
        if not api or any(not item or "<" in item for item in (label, value, detail)):
            raise ValueError(f"Check the choice labels in {route}.")
        control = f"choice-{case}-{i}"
        labels.append(f'<input type="radio" name="choice-{case}" id="{control}" aria-describedby="{control}-result"'
                      f'{" checked" if i == 0 else ""}><label for="{control}">{label}{code}</label>')
        if by_line:
            expected.append(f"{api[1]} · ID {value} · {detail}")
            graphic = _lines(bool(i), t)
            result = f'{t("Line ID", "明細 ID")} {value}　{t("Unit price", "単価")} <strong>{detail}</strong>'
        else:
            expected.append(f"{api[1]} · {value} change{'s' if i else ''} · {i} hidden")
            graphic = _shipping(bool(i), t)
            count = t(f"{value} change{'s' if i else ''}", f"変更 {value} 件")
            result = f'<strong>{count}</strong>　{t("Shipping", "送料")} · {detail}'
        panels.append(f'<div class="decision-result">{graphic}<div id="{control}-result">{result}</div></div>')

    # Check the Markdown and the numeric labels inside both diagrams against the real sample.
    # 原稿と図の数値が、入力 50 で実行した C# の結果と一致することを確認する。
    if (outputs[case][49] != "\n".join(expected)
            or (by_line and [r[2:] for r in rows] != [["7 → 7", "100 → 50"], ["7 → 8", "100 → 20"]])
            or (not by_line and [r[2] for r in rows] != ["1", "2"])):
        raise ValueError(f"The diagram in {route} disagrees with Case{case}(50).")
    figure = f"""<fieldset class="decision" data-case="{case}">
<legend class="sr-only">{escape(legend)}</legend>
{"".join(labels)}<div class="alternatives" aria-live="polite">{"".join(panels)}</div>
</fieldset>"""
    article["html"] = source[:table.start()] + figure + source[table.end():]


def start_links(html):
    """Present the guide's opening list as three shortcuts with the same URLs and names."""
    # The Pages landing page already displays the tagline.
    html = html.removeprefix("<p><strong>Define once. View anywhere.</strong></p>\n")
    first, end, tail = html.partition("</ul>")
    icons = ("play", "code", "search")
    if not end or not first.startswith("<ul>") or first.count("<a ") != len(icons):
        raise ValueError("Expected three entry points at the top of the guide index.")
    symbols = iter(icons)
    first = re.sub(r"<a [^>]*>", lambda tag: tag[0] + icon(next(symbols)), first)
    return first.replace("<ul>", '<ul class="shortcuts">') + end + tail
