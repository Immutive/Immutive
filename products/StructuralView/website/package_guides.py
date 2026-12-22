"""Navigation and the direct dependency diagram for the selected distribution."""
from collections import defaultdict
from pathlib import Path
import re
from textwrap import dedent
from xml.etree import ElementTree as ET

from package_set import DEPENDENCIES, NAME, EDITING, VALIDATION, BLAZOR, INVARIANTS, project_name

ROOT = Path(__file__).resolve().parents[1]
LABEL = {NAME: "Core", INVARIANTS: "Invariants", VALIDATION: "Validation", EDITING: "Editing",
         BLAZOR: "Blazor", NAME + ".Wpf": "WPF", NAME + ".WinForms": "WinForms"}
UI = {BLAZOR, NAME + ".Wpf", NAME + ".WinForms"}
SECTIONS = (
    (("Start here", "はじめに"), ["overview", "guide"]),
    (("Packages", "パッケージ"), ["core", "concepts", "selection", "comparison", "display", "invariants", "validation", "editing"]),
    (("User interfaces", "画面を作る"), ["ui", "blazor", "wpf", "winforms"]),
    (("Resources", "活用と評価"), ["examples", "performance", "adoption", "migration"]),
)
CHAPTERS = {
    "overview": ("Choose packages", "パッケージを選ぶ"),
    "guide": ("Install and run", "導入と実行"),
    "concepts": ("Schema and data", "スキーマとデータ"),
    "selection": ("Select and read", "選択と読み取り"),
    "comparison": ("Compare", "比較"),
    "display": ("Display and export", "表示と出力"),
    "ui": ("Compare UI options", "UI の選び方"),
    "examples": ("Examples", "目的別の実行例"),
    "performance": ("Performance", "性能とメモリ"),
    "adoption": ("Evaluate the fit", "採用の判断"),
    "migration": ("Upgrade safely", "移行"),
}


def navigation(packages, t):
    labels = {label.lower(): label for package, label in LABEL.items() if package in packages}
    labels.update({slug: t(*pair) for slug, pair in CHAPTERS.items()})
    if not UI.intersection(packages):
        del labels["ui"]
    groups = [(t(*section), [slug for slug in slugs if slug in labels]) for section, slugs in SECTIONS]
    return groups, {slug: labels[slug] for _, slugs in groups for slug in slugs}


def package_table(ctx):
    t = ctx["t"]
    rows = ['<dl class="package-list">']
    requires = t("Direct dependencies", "直接の依存先")
    framework = t("Target", "対象")
    for name in ctx["packages"]:
        deps = [LABEL.get(dep, dep) for dep in DEPENDENCIES[name]]
        project = project_name(name)
        target = ET.parse(ROOT / "src" / project / (project + ".csproj")).findtext(".//TargetFramework")
        label = LABEL[name]
        rows.append(f'<dt><a href="../{label.lower()}/">{label}</a><br><code>{name}</code></dt>'
                    f'<dd><span>{requires}</span> {", ".join(deps) or "—"}<br>'
                    f'<span>{framework}</span> <code>{target}</code></dd>')
    return "".join([*rows, "</dl>"])


def diagram(ctx):
    """Position links by dependency depth. A side track shows Editing's direct edge to Core."""
    packages = ctx["packages"]
    levels = defaultdict(list)
    ranks = {}
    for name, deps in DEPENDENCIES.items():
        if name in packages:
            ranks[name] = 1 + max((ranks[d] for d in deps if d in DEPENDENCIES), default=-1)
            levels[ranks[name]].append(name)
    height = 2 * len(levels) - 1
    positions = {name: (round(300 * (2 * j + 1) / len(layer)), 2 * (len(levels)-1-rank))
                 for rank, layer in levels.items() for j, name in enumerate(layer)}
    nodes, edges = [], []
    for name, (x, row) in positions.items():
        label = LABEL[name]
        size = 94 / len(levels[ranks[name]])
        nodes.append(f'<a href="../{label.lower()}/" style="left:{x/6:g}%;width:{size:g}%;top:{row*2.75}rem">{label}</a>')
        for dep in DEPENDENCIES[name]:
            if dep not in positions:
                continue
            end, dest = positions[dep]
            y = (row + 1) * 44
            end += (x - end) // 3
            path = f'M{x} {y} L{end} {dest*44-5}'
            if dest - row > 2:
                # Bypass Validation on the Core side of the bottom row.
                path = f'M{x-85} {y} v22 H55 V{dest*44-22} H{positions[dep][0]-65} v17'
            edges.append(f'<path data-from="{label}" data-to="{LABEL[dep]}" d="{path}"/>')
    return (f'<div class="package-map" style="height:{height*2.75}rem">'
            f'<svg aria-hidden="true" viewBox="0 0 600 {height*44}" preserveAspectRatio="none">'
            '<defs><marker id="arrow" markerWidth="6" markerHeight="6" refX="5" refY="3" orient="auto">'
            '<path fill="currentColor" d="M0 0L6 3L0 6Z"/></marker></defs>'
            '<g stroke="currentColor" stroke-width="2" fill="none" marker-end="url(#arrow)">'
            + "".join(edges) + "</g></svg>" + "".join(nodes) + "</div>")


def ui_snippets(packages):
    files = []
    if BLAZOR in packages:
        files.extend([ROOT / "eng/BlazorModes/Client/Editor.razor", ROOT / "examples/EditingDomain/Shipment.cs"])
    if UI.intersection(packages) - {BLAZOR}:
        files.extend(sorted((ROOT / "website/ui/Desktop").glob("*.cs")))
    result = {}
    for file in files:
        text = file.read_text("utf-8").replace("@* <snippet ", "// <snippet ").replace("@* </snippet> *@", "// </snippet>")
        for key, code in re.findall(r"^ *// <snippet (\w+)>(?: \*@)?\n(.*?)^ *// </snippet>$", text, re.M | re.S):
            if key in result or not code.strip():
                raise ValueError(f"Duplicate or empty UI snippet {key}")
            result[key] = dedent(code).strip()
    return result
