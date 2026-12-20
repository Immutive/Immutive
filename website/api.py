"""Generate localized reference pages from the assemblies an application consumes."""
from collections import defaultdict
from hashlib import sha256
from html import escape
import json
from pathlib import Path
import re
import subprocess
from tempfile import TemporaryDirectory
from xml.etree import ElementTree as ET

ROOT = Path(__file__).resolve().parents[1]
REFERENCE = ROOT / "website/reference"
CORE = "Immutive.StructuralView"
JAPANESE = re.compile("[ぁ-んァ-ン一-龯]")
TOPICS = {
    "define": ("Define a schema", "スキーマを定義する", "concepts"),
    "select": ("Select and restore fields", "項目を選択・復元する", "selection"),
    "read": ("Read a snapshot", "値と位置を取得する", "selection"),
    "compare": ("Compare and track changes", "変更を追う", "comparison"),
    "display": ("Format and export", "表示を変えて出力する", "display"),
    "Validation": ("Validate inputs", "入力を検証する", "guide"),
    "Editing": ("Edit a draft", "下書きを編集する", "editing"),
    "Blazor": ("Blazor", "Blazor", "editing"),
    "WinForms": ("WinForms", "WinForms", "editing"),
    "Wpf": ("WPF", "WPF", "editing"),
}


def extract(version, packages):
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
            project = name.removeprefix("Immutive.")
            path = ROOT / "src" / project / f"{project}.csproj"
            ET.SubElement(items, "ProjectReference", Include=str(path))
        else:
            ET.SubElement(items, "PackageReference", Include=name, Version=f"[{version}]")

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


def read_table(name):
    rows = (REFERENCE / name).read_text(encoding="utf-8").splitlines()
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


def descriptions(types):
    translations = read_table("translations.tsv")
    extras = read_table("supplement.tsv")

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
                pair = extras.get(item["id"].split(CORE + ".", 1)[1], ())
            if len(pair) != 2 or not all(pair) or pair[0] == pair[1]:
                raise ValueError(f"Missing localized summary for {item['id']}")
            item["text"] = pair
            item["details"] = [(kind, key, translate(content)) for kind, key, content in item["details"]]


def slug(entry):
    return re.sub(r"[^a-z0-9]+", "-", entry["id"].split(CORE + ".", 1)[1].lower())


def anchor(member):
    return "member-" + re.sub(r"[^a-z0-9]+", "-", member.lower()).strip("-")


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
    optional = {"SVGEN005", "SVGEN006"} if CORE + ".Validation" not in packages else set()
    if set(levels) - optional != {entry[0] for entry in diagnostics}:
        raise ValueError("Check generator diagnostics against AnalyzerReleases")
    body = '<p><a href="../">API</a> · <a href="../../concepts/#model">' + ("Sample model", "モデルの例")[jp] + '</a></p>'
    search = []
    for heading, entries in [(("Generated members", "生成されるメンバー"), rows),
                             (("Build diagnostics", "ビルド時の診断"), diagnostics)]:
        body += f'<h2>{heading[jp]}</h2>'
        for name, en, ja in entries:
            text = (en, ja)[jp]
            label = name + " · " + levels[name] if name.startswith("SVGEN") else name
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
    source = f'https://github.com/Immutive/StructuralView/tree/{sha}/src/{package.removeprefix("Immutive.")}'
    text = entry["text"][jp]
    body = [f'<p><a href="../#{group}">API</a> · <a href="../../{category[2]}/">{category[jp]}</a> · '
            f'<a href="{source}">{("Source", "ソース")[jp]}</a></p>',
            f'<p>{escape(text)}</p>', f'<p>NuGet · <code>{package}</code><br>namespace · <code>{entry["ns"]}</code></p>',
            f'<pre class="api-signature"><code>{escape(entry["signature"])}</code></pre>']
    body.append(notes(entry, jp))
    if entry["bases"]:
        body.append('<p>' + ("Base types", "基底型とインターフェイス")[jp] + " · " +
                    ", ".join(f'<code>{escape(s)}</code>' for s in entry["bases"]) + '</p>')
    search = [(name, "", f'{package} {entry["signature"]} {text}')]
    families = defaultdict(list)
    for item in entry["members"]:
        families[item["name"]].append(item)
    for member, overloads in sorted(families.items(), key=lambda it: it[0].casefold()):
        first = anchor(member)
        body.append(f'<h2 id="{first}">{escape(member)}</h2>')
        for i, item in enumerate(overloads, start=1):
            # Always append a stable suffix. Adding an overload must leave existing URLs valid.
            token = first + "-" + sha256(item["id"].encode()).hexdigest()[:10]
            summary = item["text"][jp]
            signature = item["signature"]
            body.append(f'<section class="api-entry" id="{token}">')
            if len(overloads) > 1:
                body.append(f'<h3><a href="#{token}">{("Overload", "オーバーロード")[jp]} {i}</a></h3>')
            code = signature_html(item, entry["id"])
            body.append(f'<pre class="api-signature"><code>{code}</code></pre><p>{escape(summary)}</p>')
            body.append(notes(item, jp) + "</section>")
            label = name + "." + member
            if len(overloads) > 1:
                label += signature[signature.index("("):]
            simple_name = re.sub(r"<[^>]+>", "", name)
            detail = " ".join(pair[jp] for _, _, pair in item["details"])
            search.append((label, token, f"{simple_name}.{member} {signature} {summary} {detail} {package}"))
    if len({token for _, token, _ in search}) != len(entry["members"]) + 1:
        raise ValueError(f"Missing or duplicate member URL: {name}")
    return "api/" + slug(entry), lang, name, "".join(body), search


def pages(version, sha, packages):
    types = sorted(extract(version, packages), key=lambda t: t["name"])
    if not types or len({slug(item) for item in types}) != len(types):
        raise ValueError("Expected a unique page for each public type")
    if unknown := {topic(entry) for entry in types} - TOPICS.keys():
        raise ValueError(f"Missing API groups: {unknown}")
    descriptions(types)
    for lang in ("en", "ja"):
        jp = lang == "ja"
        title = ("API reference", "API リファレンス")[jp]
        intro = ("Search by type or member, such as StructureChangeKind.Reordered. Each page lists declared members. "
                 "Property signatures include accessors. Compiler-generated record helpers are omitted.",
                 "StructureChangeKind.Reordered のように型名やメンバー名で検索できます。各型で宣言したメンバーを掲載し、"
                 "アクセサーはプロパティに併記します。コンパイラーが自動生成した record の補助メソッドは省いています。")[jp]
        body = [f'<p>{intro}</p>']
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
            links.append(f'<a href="#{key}">{group[jp]}</a>')
            sections.append(f'<h2 id="{key}">{group[jp]}</h2><ul class="api-types">')
            search.append((group[jp], key, " ".join(entry["name"] for entry in matching)))
            for entry in matching:
                sections.append(f'<li><a href="{slug(entry)}/"><code>{escape(entry["name"])}</code></a>'
                                f'{escape(entry["text"][jp])}</li>')
                yield type_page(entry, lang, sha)
            sections.append("</ul>")
        body.extend(['<div class="api-index">', *links, "</div>", *sections])
        yield "api", lang, title, "".join(body), search
