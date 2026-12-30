"""Generate localized reference pages from the assemblies an application consumes."""
from collections import defaultdict
from hashlib import sha256
from branding import product_source
from html import escape
import json
from pathlib import Path
import re
import subprocess
import sys
from tempfile import TemporaryDirectory
from xml.etree import ElementTree as ET

ROOT = Path(__file__).resolve().parents[1]
REFERENCE = ROOT / "website/reference"
sys.path.append(str(ROOT / "eng"))
from package_set import INVARIANTS, NAME as CORE, project_name  # noqa: E402

JAPANESE = re.compile("[ぁ-んァ-ン一-龯]")
TOPICS = {
    "define": ("Define a schema", "スキーマを定義する", "concepts"),
    "select": ("Select and restore fields", "項目を選択・復元する", "selection"),
    "read": ("Read a snapshot", "値と位置を取得する", "selection"),
    "compare": ("Compare and track changes", "変更を追う", "comparison"),
    "display": ("Format and export", "表示を変えて出力する", "display"),
    "Invariants": ("Check before construction", "生成前に不変条件を検証する", "invariants"),
    "Validation": ("Validate inputs", "入力を検証する", "validation"),
    "Editing": ("Edit a draft", "下書きを編集する", "editing"),
    "Blazor": ("Blazor", "Blazor", "blazor"),
    "WinForms": ("WinForms", "WinForms", "winforms"),
    "Wpf": ("WPF", "WPF", "wpf"),
}


def extract(version, packages, invariants=None):
    """Resolve a consumer like the sample. A release must read the distributed NuGet DLLs."""
    desktop = any(name.endswith((".WinForms", ".Wpf")) for name in packages)
    probe = ET.Element("Project", Sdk="Microsoft.NET.Sdk")
    properties = ET.SubElement(probe, "PropertyGroup")
    ET.SubElement(properties, "TargetFramework").text = "net10.0-windows" if desktop else "net10.0"
    if desktop:
        for key in ("EnableWindowsTargeting", "UseWindowsForms", "UseWPF"):
            ET.SubElement(properties, key).text = "true"
    items = ET.SubElement(probe, "ItemGroup")
    for name in packages:
        if version == "next":
            project = project_name(name)
            path = ROOT / "src" / project / f"{project}.csproj"
            ET.SubElement(items, "ProjectReference", Include=str(path))
        else:
            selected = invariants["version"] if name == INVARIANTS and invariants else version
            ET.SubElement(items, "PackageReference", Include=name, Version=f"[{selected}]")

    def run(*args):
        subprocess.run(["dotnet", *args], cwd=ROOT, check=True)

    with TemporaryDirectory() as tmp:
        folder = Path(tmp)
        project = folder / "Probe.csproj"
        ET.ElementTree(probe).write(project, encoding="utf-8")
        resolved = folder / "build.json"
        run("build", REFERENCE / "Reference.csproj", "-c", "Release", "-v:q")
        run("build", project, "-c", "Release", "-v:q", "-m:1", "-target:Build",
            "-getItem:ReferencePath", f"-getResultOutputFile:{resolved}")
        run(REFERENCE / "bin/Release/net11.0/Reference.dll", resolved, *packages)
        for name in packages:
            api = json.loads((folder / (name + ".json")).read_bytes())
            xml = ET.parse(api["xml"])
            if xml.findtext("assembly/name") != name:
                raise ValueError(f"Mismatched XML documentation for {name}")
            docs = {m.attrib["name"]: m for m in xml.findall("members/member")}
            for entry in api["entries"]:
                entry["package"] = name
                for item in [entry, *entry["members"]]:
                    doc = docs.get(item["id"])
                    summary = doc.find("summary") if doc is not None else None
                    item["details"] = []
                    if summary is not None:
                        item["summary"] = plain(summary)
                        for note in doc:
                            if note.tag in {"remarks", "exception", "param", "typeparam", "returns"}:
                                key = note.get("name") or note.get("cref", "").split(".")[-1]
                                item["details"].append((note.tag, key, plain(note)))
                yield entry


def plain(element):
    return " ".join("".join(element.itertext()).split())


def topic(entry):
    if entry["package"] != CORE:
        return entry["package"].split(".")[-1]
    name = entry["name"].removeprefix("I").removeprefix("Structure")
    if name.startswith(("Display", "Style", "ItemStyle", "Layout", "Labels", "Table", "Side",
                        "Resource", "CollectionDisplay", "ChangeVisibility", "ComparisonOrder")):
        return "display"
    if name.startswith(("Change", "Comparison", "CollectionPolicy")):
        return "compare"
    if name.startswith(("Value", "Path", "Node", "Visit", "Report", "Tree", "GroupKind")):
        return "read"
    if name.startswith(("Selection", "ElementSelection", "ElementSelector", "Field", "Group",
                        "Repeat", "Grid", "Flags")):
        return "select"
    return "define"


def reference_text(name, commit=None):
    if commit is None:
        return (REFERENCE / name).read_text(encoding="utf-8")
    # Resolve against cwd whether the product is standalone or nested in the monorepo.
    return subprocess.check_output(["git", "show", f"{commit}:./website/reference/{name}"],
                                   cwd=ROOT, encoding="utf-8")


def read_table(name, *, commit=None):
    rows = reference_text(name, commit).splitlines()
    table = {}
    for line in rows:
        key, *values = line.split("\t")
        if key in table or not all(values):
            raise ValueError(f"Invalid or duplicate translation in {name}: {key}")
        table[key] = values
    return table


def languages(source, target, correction=None):
    # A documentation-only correction can preserve the key from the published XML.
    original = correction or source
    return (target, original) if JAPANESE.search(source) else (original, target)


def local_id(xml_id):
    """Use the same namespace prefixes for page slugs and authored documentation."""
    return xml_id.split(":", 1)[1].removeprefix(CORE + ".").removeprefix("Immutive.")


def descriptions(types, *, commit=None):
    translations = read_table("translations.tsv", commit=commit)
    extras = read_table("supplement.tsv", commit=commit)

    def translate(source):
        if source not in translations:
            raise ValueError(f"Missing XML translation in website/reference/translations.tsv: {source}")
        return languages(source, *translations[source])

    for entry in types:
        for item in [entry, *entry["members"]]:
            if "summary" in item:
                pair = translate(item["summary"])
            elif item["id"].endswith(".#ctor"):
                pair = (f"Create a new {entry['name']} instance.", f"{entry['name']} のインスタンスを作成します。")
            else:
                pair = extras.get(local_id(item["id"]), ())
            if len(pair) != 2 or not all(pair) or pair[0] == pair[1]:
                raise ValueError(f"Missing localized summary for {item['id']}")
            item["text"] = pair
            item["details"] = [(kind, key, translate(content)) for kind, key, content in item["details"]]


def slug(entry):
    return re.sub(r"[^a-z0-9]+", "-", local_id(entry["id"]).lower())


def anchor(member):
    return "member-" + re.sub(r"[^a-z0-9]+", "-", member.lower()).strip("-")


def token(item):
    # Adding an overload must leave existing links valid.
    return anchor(item["name"]) + "-" + sha256(item["id"].encode()).hexdigest()[:10]


def path(entry, item):
    return "api/" + slug(entry) + "/" + ("" if entry["id"] == item["id"] else "#" + token(item))


def annotate(types, strict=True, *, commit=None):
    """Bind authored decisions to declared symbol families, never to words found in prose."""
    expected = {}
    for key, fields in read_table("guidance.tsv", commit=commit).items():
        guide, *localized, selectors = fields
        if (len(localized) != 6 or not re.fullmatch(r"[a-z0-9-]+", key)
                or not re.fullmatch(r"[a-z0-9-]+/(#[a-z0-9-]+)?", guide)):
            raise ValueError(f"Invalid guidance for {key}")
        group = {"id": key, "guide": guide, "related": {}}
        for index, part in enumerate(("feature", "intent", "usage")):
            en, ja = localized[index * 2:index * 2 + 2]
            if JAPANESE.search(en) or not JAPANESE.search(ja) or not en.strip():
                raise ValueError(f"Missing bilingual {part} for {key}")
            group[part] = (en, ja)
        if any(a.strip() == b.strip() for a, b in zip(group["intent"], group["usage"])):
            raise ValueError(f"Duplicate intent and usage for {key}")
        for selector in selectors.split():
            name, members = selector.split(":")
            qualified = "Immutive." + name if name.startswith("Invariants.") else CORE + "." + name
            for spec in members.split(","):
                member, _, count = spec.partition("*")
                family = ("T:" + qualified, member)
                if family in expected:
                    raise ValueError(f"Duplicate guidance for {family}")
                expected[family] = (group, int(count or 1))

    problems = []
    for entry in types:
        families = defaultdict(list)
        families["+"].append(entry)
        for member in entry["members"]:
            families[member["name"]].append(member)
        for member, items in families.items():
            group, count = expected.pop((entry["id"], member), (None, 0))
            if len(items) != count:
                problems.append(f"{entry['id']}.{member} expected {count}, found {len(items)}")
                group = None
            for item in items:
                item["guidance"] = group
            if group:
                # One link per related type, to the first relevant member on that page.
                url = path(entry, entry) + ("" if member == "+" else "#" + anchor(member))
                group["related"].setdefault(slug(entry), (url, entry["name"]))
    # Packages are optional. Only check removed members of types present in this build.
    present = {entry["id"] for entry in types}
    problems.extend(f"obsolete {name}.{member}" for name, member in expected if name in present)
    if strict and problems:
        raise ValueError("Review API guidance in website/reference/guidance.tsv: " + ", ".join(problems))


def guidance_html(entry, item, jp, shown):
    group = item.get("guidance")
    if not group:
        return ""
    key = "use-" + group["id"]
    feature = escape(group["feature"][jp])
    if key in shown:
        return ""
    shown.add(key)
    related = [f'<a href="../../{url}">{escape(name)}</a>'
               for other, (url, name) in group["related"].items() if other != slug(entry)]
    guide = f'<a href="../../{group["guide"]}">{("Guide", "ガイド")[jp]} · {feature}</a>'
    links = "<p>" + " · ".join([guide, *related]) + "</p>"
    members = sorted({m["name"] for m in entry["members"] if m.get("guidance") is group})
    if len(members) > 1:
        local = " · ".join(f'<a href="#{anchor(m)}">{escape(m)}</a>' for m in members)
        if len(members) > 5:
            title = ("Members in this group", "この説明に対応するメンバー")[jp]
            links += f'<details><summary>{title} ({len(members)})</summary>{local}</details>'
        else:
            links += f"<p>{local}</p>"
    return (f'<div class="api-use" id="{key}"><p><strong>{feature}</strong></p>'
            f'<p>{escape(group["intent"][jp])}</p>'
            f'<p><strong>{("Example", "操作例")[jp]}</strong> · {escape(group["usage"][jp])}</p>'
            f'{links}</div>')


def evidence_html(item, jp):
    evidence = item.get("evidence", {})
    links = []
    for key, en, ja in (("source", "Source", "定義"),
                        ("executed", "Executed sample line", "実行した例の行"),
                        ("sample", "Sample reference", "使用例"),
                        ("test", "Related test", "関連テスト")):
        urls = evidence.get(key, [])
        if key == "sample":
            urls = [url for url in urls if url not in evidence.get("executed", [])]
        if urls:
            url = urls[0]
            location = url.rsplit("/", 1)[-1].replace("#L", " · L")
            links.append(f'<a href="{escape(url)}">{(en, ja)[jp]} · {escape(location)}</a>')
    return '<p class="api-evidence">' + "　".join(links) + "</p>" if links else ""


WARNINGS = {
    "RequiresUnreferencedCode": ("Review trimming warnings. Preserve the metadata used at runtime.",
                                 "トリミング警告を確認し、実行時に使うメタデータを保持します。"),
    "RequiresDynamicCode": ("Requires runtime code generation. Review before using Native AOT.",
                            "実行時のコード生成が必要です。Native AOT を使う前に確認してください。"),
    "EditorBrowsable": ("Intended for generated code. Prefer the model's generated entry points.",
                        "生成コード向けの API です。モデルに生成される入口を優先します。"),
}


def notes(item, jp):
    body = [f'<p><code>{warning}</code> · {WARNINGS[warning][jp]}</p>' for warning in item.get("warnings", [])]
    parameters = []
    for kind, name, pair in item["details"]:
        value = escape(pair[jp])
        key = f"<code>{escape(name)}</code> · " if name else ""
        if kind in ("param", "typeparam"):
            parameters.append(f"<li>{key}{value}</li>")
        else:
            body.append(f"<p>{key}{value}</p>")
    if parameters:
        body.append("<details><summary>" + ("Parameters", "引数と型パラメーター")[jp] +
                    "</summary><ul>" + "".join(parameters) + "</ul></details>")
    return "".join(body)


def generator(lang, packages):
    jp = lang == "ja"
    title = ("Source generator", "ソース生成と診断")[jp]
    rows = [
        ("StructureSchema", "The generator adds this static extension property to your model. Build the model and consumers with C# 14 or newer.",
         "モデルの静的拡張プロパティです。モデルと呼び出し側を C# 14 以降でビルドします。"),
        ("StructureFields", "Start a typed selection here. For a name conflict on Data, use DataStructure.Schema and DataStructure.StructureFields.",
         "型付きの選択を開始します。Data で名前が衝突した場合は DataStructure.Schema と DataStructure.StructureFields を使います。"),
        ("ByKey", "On a keyed collection, select the element by its declared key. For a dictionary, Key selects the key itself.",
         "キー付きの一覧から宣言したキーで要素を選びます。辞書のキー自体を選ぶには Key を使います。"),
        ("ByIndex", "Use the original zero-based position in an unkeyed sequence.",
         "キーを持たない一覧の元の位置を 0 始まりで指定します。"),
        ("Key", "Select a dictionary key using the dictionary's own matching rules.",
         "辞書の照合規則でキーを選びます。"),
        ("AllKeys", "Select keys instead of the values in a dictionary.",
         "辞書のすべてのキーを選びます。"),
        ("Where", "Filter using a scalar predicate. If either side matches, the comparison includes both sides.",
         "単一値に条件を指定します。比較では片側に一致すれば両側の値を比較します。"),
        ("WhereDisplayValue", "Filter by formatted text. A change in style or language may affect the selected scope.",
         "表示文字列で絞り込みます。書式や言語の変更により選択範囲が変わる場合があります。"),
        ("All", "Select all matching elements. A selected field can produce many values.",
         "一致するすべての要素を選びます。一つの項目指定から複数の値が得られます。"),
        ("ByCoordinate", "For a rectangular array, select a cell by its coordinates. Shape selects each dimension's lower bound and length.",
         "矩形配列の座標でセルを選択します。Shape は各次元の下限と長さを選びます。"),
    ]
    if INVARIANTS in packages:
        rows += [
            ("Create", "Pass the values in property declaration order. Invariants throws InvariantException when a rule fails.",
             "プロパティの宣言順に値を渡します。不変条件に違反すると InvariantException が発生します。"),
            ("TryCreate", "Use the Boolean result to branch. On success the model is non-null and the violation list is empty. On failure the model is null and the list contains all detected violations.",
             "戻り値が true ならモデルは非 null で違反一覧は空です。false ならモデルは null で、検出したすべての違反を一覧で受け取ります。"),
        ]
    if CORE + ".Editing" in packages:
        rows += [
            ("BeginEdit", "Use GenerateStructureEdits to generate a typed draft session factory. Pass the complete schema.",
             "GenerateStructureEdits で型付き編集セッションの生成処理を追加します。完全なスキーマを渡します。"),
            ("Values.ByIndex", "In a generated draft, select an unkeyed scalar by its current zero-based storage index. The binding follows moves until removal or save.",
             "生成された下書きで、キーのない単一値を現在の格納順の 0 始まりの位置で選びます。削除または保存までは移動した要素を追跡します。"),
            ("Values.Move", "Move a draft value from one index to another. Add appends, RemoveAt deletes by index and RevertAll restores the entire list. Count and HasChanges describe the draft list.",
             "下書きの値を指定位置へ移します。Add で末尾に追加、RemoveAt で指定位置を削除、RevertAll で一覧全体を元に戻します。Count は下書きの要素数、HasChanges は変更の有無です。"),
            ("Editor", "Obtain the generated edit definition to bind the model and schema to an editor.",
             "編集用の定義を取得し、モデルとスキーマをエディターにつなぎます。"),
        ]
    diagnostics = [
        ("SVGEN001", "Check model visibility, type parameters, schema ID and generated name conflicts.",
         "モデルの公開範囲、型引数、スキーマ ID と生成名の衝突を確認します。"),
        ("SVGEN002", "Inspect unsupported shapes and recursion on the reported member.",
         "指摘されたメンバーの形と再帰関係を確認します。"),
        ("SVGEN003", "Check field IDs, keys and display rules including format strings.",
         "項目 ID、キー、表示名と書式を確認します。"),
        ("SVGEN004", "A private backing field received an attribute intended for a public property. Check the property: target.",
         "公開プロパティ向けの属性が非公開フィールドに付いています。property: の指定を確認します。"),
    ]
    if CORE + ".Validation" in packages:
        diagnostics += [
            ("SVGEN005", "Match the validation method's signature and dependencies to the declared members.",
             "検証メソッドのシグネチャと依存関係を宣言メンバーに合わせます。"),
            ("SVGEN006", "Use the full schema for validation or editing. Check the immediate call after selection or restoration.",
             "検証と編集には完全なスキーマが必要です。選択・復元直後の呼び出しを確認します。"),
        ]
    levels = {}
    for path in (ROOT / "src/StructuralView.Generator").glob("AnalyzerReleases.*.md"):
        levels.update(re.findall(r"^(SVGEN\d+) \| StructuralView \| (\w+)", path.read_text(encoding="utf-8"), re.M))
    if INVARIANTS in packages:
        diagnostics += [
            ("INV001", "Use a sealed partial model with get-only auto-properties. Remove handwritten constructors and custom getters. Apply partial to the type only.",
             "sealed partial の型に get 専用の自動プロパティを宣言します。手書きのコンストラクターや getter を取り除き、partial は型だけに付けます。"),
            ("INV002", "Check the static Boolean rule, parameter types, property names and supported attributes. Use one accessible resource type for both the factory and display.",
             "静的な bool メソッドの引数型、プロパティ名、検証属性の対応範囲を確認します。ファクトリと表示には同じ参照可能なリソース型を指定します。"),
            ("INV003", "Call Create or TryCreate even from inside the declaring type.",
             "モデルの型の内部からも Create または TryCreate を呼びます。"),
            ("INV004", "No allowed integers satisfy this direct comparison. Check the ranges, operand order and operator. Other expressions and combinations of rules can still conflict without a diagnostic.",
             "許容範囲の整数ではこの直接比較を満たせません。範囲、引数順、演算子を確認します。別の式や規則の組合せで生じる矛盾には診断が出ない場合があります。"),
            ("INV005", "The reported integer comparisons cannot hold together. Check the bounds and operators. The first 128 eligible direct comparisons can yield one conflict per model. Silence does not establish feasibility.",
             "表示された整数比較を同時に満たせません。範囲と演算子を確認します。対象となる直接比較の先頭 128 件からモデルごとに最大 1 件を通知します。診断がなくても解の存在は保証されません。"),
        ]
        for path in (ROOT / "src/Immutive.Invariants.Generator").glob("AnalyzerReleases.*.md"):
            levels.update(re.findall(r"^(INV\d+) \| Invariants \| (\w+)", path.read_text(encoding="utf-8"), re.M))
    optional = {"SVGEN005", "SVGEN006"} if CORE + ".Validation" not in packages else set()
    if set(levels) - optional != {entry[0] for entry in diagnostics}:
        raise ValueError("Check generator diagnostics against AnalyzerReleases")
    body = '<p><a href="../">API</a> · <a href="../../concepts/#model">' + ("Sample model", "モデルの例")[jp] + '</a></p>'
    if INVARIANTS in packages:
        body += '<p><a href="../../invariants/#create">' + ("Checked factories", "検証付きファクトリ")[jp] + '</a></p>'
    search = []
    for heading, entries in [(("Generated members", "生成されるメンバー"), rows),
                             (("Build diagnostics", "ビルド時の診断"), diagnostics)]:
        body += f'<h2>{heading[jp]}</h2>'
        for name, en, ja in entries:
            text = (en, ja)[jp]
            label = name + " · " + levels[name] if name in levels else name
            body += f'<h3 id="{name}"><code>{label}</code></h3><p>{escape(text)}</p>'
            search.append((name, name, text))
    return "api/generator", lang, title, body, search


def signature_html(item, own_id):
    text = item["signature"]
    html = []
    start = 0
    for ref in item.get("links", []):
        if ref["id"] == own_id:
            continue
        offset, name = ref["offset"], ref["text"]
        if not text.startswith(name, offset):
            raise ValueError(f"Invalid type link in {text}")
        html.append(escape(text[start:offset]))
        html.append(f'<a href="../{slug(ref)}/">{escape(name)}</a>')
        start = offset + len(name)
    html.append(escape(text[start:]))
    return "".join(html)


def type_page(entry, lang, sha):
    jp = lang == "ja"
    name, package = entry["name"], entry["package"]
    group = topic(entry)
    category = TOPICS[group]
    source = f'{product_source(sha, "tree")}/src/{project_name(package)}'
    text = entry["text"][jp]
    body = [f'<p><a href="../#{group}">API</a> · <a href="../../{category[2]}/">{category[jp]}</a> · '
            f'<a href="{source}">{("Source", "ソース")[jp]}</a></p>',
            f'<p>{escape(text)}</p>', f'<p>NuGet · <code>{package}</code><br>namespace · <code>{entry["ns"]}</code></p>',
            f'<pre class="api-signature"><code>{escape(entry["signature"])}</code></pre>']
    shown = set()
    body.append(notes(entry, jp))
    body.append(guidance_html(entry, entry, jp, shown))
    body.append(evidence_html(entry, jp))
    if entry["bases"]:
        body.append('<p>' + ("Base types", "基底型とインターフェイス")[jp] + " · " +
                    ", ".join(f'<code>{escape(s)}</code>' for s in entry["bases"]) + '</p>')
    search = [(name, "", f'{text}\n{package} {entry["signature"]}')]
    families = defaultdict(list)
    for item in entry["members"]:
        families[item["name"]].append(item)
    for member, overloads in sorted(families.items(), key=lambda it: it[0].casefold()):
        first = anchor(member)
        body.append(f'<h2 id="{first}">{escape(member)}</h2>')
        if len(overloads) > 1:
            choices = "".join(f'<li><a href="#{token(item)}">{escape(item["text"][jp])}</a></li>'
                              for item in overloads)
            body.append(f'<ol class="api-choices">{choices}</ol>')
        body.append(guidance_html(entry, overloads[0], jp, shown))
        for i, item in enumerate(overloads, start=1):
            target = token(item)
            summary = item["text"][jp]
            signature = item["signature"]
            body.append(f'<section class="api-entry" id="{target}">')
            if len(overloads) > 1:
                body.append(f'<h3><a href="#{target}">{("Overload", "オーバーロード")[jp]} {i}</a></h3>')
            code = signature_html(item, entry["id"])
            body.append(f'<pre class="api-signature"><code>{code}</code></pre><p>{escape(summary)}</p>')
            body.append(notes(item, jp))
            if guide := item.get("guidance"):
                label = ("When and how", "使い分けと操作例")[jp]
                body.append(f'<p><a href="#use-{guide["id"]}">{label} · {escape(guide["feature"][jp])}</a>'
                            f' · <a href="../../{guide["guide"]}">{("Guide", "ガイド")[jp]}</a></p>')
            body.append(evidence_html(item, jp) + "</section>")
            label = name + "." + member
            if len(overloads) > 1:
                label += signature[signature.index("("):]
            simple_name = re.sub(r"<[^>]+>", "", name)
            detail = " ".join(pair[jp] for _, _, pair in item["details"])
            feature = item["guidance"]["feature"][jp] if item.get("guidance") else ""
            search.append((label, target, f"{summary}\n{simple_name}.{member} {signature} {detail} {package} {feature}"))
    if len({token for _, token, _ in search}) != len(entry["members"]) + 1:
        raise ValueError(f"Missing or duplicate member URL: {name}")
    return "api/" + slug(entry), lang, name, "".join(body), search


def document(types, sha, invariants):
    """Check the shipped APIs against the text and reviewed signatures of their own releases."""
    expected = json.loads(reference_text("surface.json"))
    if invariants and invariants["sha"] != sha:
        commit = invariants["sha"]
        dependency = [entry for entry in types if entry["package"] == INVARIANTS]
        types = [entry for entry in types if entry["package"] != INVARIANTS]
        descriptions(dependency, commit=commit)
        annotate(dependency, commit=commit)
        expected[INVARIANTS] = json.loads(reference_text("surface.json", commit))[INVARIANTS]
    # Use the checked-out text, including approved errata, for the StructuralView release.
    descriptions(types)
    annotate(types)
    return expected


def prepare(version, sha, packages, invariants=None):
    types = sorted(extract(version, packages, invariants), key=lambda t: t["name"])
    if not types or len({slug(item) for item in types}) != len(types):
        raise ValueError("Expected a unique page for each public type")
    if unknown := {topic(entry) for entry in types} - TOPICS.keys():
        raise ValueError(f"Missing API groups: {unknown}")
    import coverage_report
    coverage_report.verify_surface(types, document(types, sha, invariants))
    import symbols
    symbols.attach(types, version, sha, packages, invariants)
    return types


def pages(version, sha, packages, types=None, invariants=None):
    if types is None:
        types = prepare(version, sha, packages, invariants)
    for lang in ("en", "ja"):
        jp = lang == "ja"
        title = ("API reference", "API リファレンス")[jp]
        intro = ("Search by type or member, such as StructureChangeKind.Reordered. Each page lists declared members. "
                 "Property signatures include accessors. Compiler-generated record helpers are omitted.",
                 "StructureChangeKind.Reordered のように型名やメンバー名で検索できます。各型で宣言したメンバーを掲載し、"
                 "アクセサーはプロパティに併記します。コンパイラーが自動生成した record の補助メソッドは省いています。")[jp]
        coverage = ("Coverage by package and feature", "パッケージ別・機能別の網羅性")[jp]
        body = [f'<p>{intro}</p>', f'<p><a href="coverage/">{coverage}</a></p>']
        generated = generator(lang, packages)
        yield generated
        body.append(f'<p><a href="generator/">{generated[2]}</a></p>')
        links = []
        sections = []
        search = [(title, "", intro)]
        for key, group in TOPICS.items():
            matching = [entry for entry in types if topic(entry) == key]
            if not matching:
                continue
            label = group[jp]
            package = matching[0]["package"]
            if package == CORE or key in ("Invariants", "Validation", "Editing"):
                label = ("Core" if package == CORE else key) + " · " + label
            links.append(f'<a href="#{key}">{label}</a>')
            sections.append(f'<h2 id="{key}">{label}</h2><ul class="api-types">')
            search.append((label, key, " ".join(entry["name"] for entry in matching)))
            for entry in matching:
                sections.append(f'<li><a href="{slug(entry)}/"><code>{escape(entry["name"])}</code></a>'
                                f'{escape(entry["text"][jp])}</li>')
                yield type_page(entry, lang, invariants["sha"] if package == INVARIANTS and invariants else sha)
            sections.append("</ul>")
        body.extend(['<div class="api-index">', *links, "</div>", *sections])
        yield "api", lang, title, "".join(body), search
