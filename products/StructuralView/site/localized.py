"""Use the quick start's tested files for the homepage and the downloadable console app."""
from html import escape
from textwrap import dedent
from xml.etree import ElementTree
from zipfile import ZipFile, ZipInfo

from markdown_it import MarkdownIt

from first_schema import snippet
from navigation import RELEASE


def files(markdown):
    blocks = [t for t in MarkdownIt().parse(markdown) if t.type == "fence"]
    code, typed = (t.content for t in blocks if t.info == "csharp")
    en, ja = (t.content for t in blocks if t.info == "xml")
    output, = (t.content for t in blocks if t.info == "text")
    # The project name is also the resource namespace. Use the installed SDK for dotnet run.
    # プロジェクト名はリソースの名前空間にもなる。dotnet run は手元の SDK に合わせる。
    project = f"""<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
    <TargetFramework Condition="$(NETCoreSdkVersion.StartsWith('11.'))">net11.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Immutive.StructuralView" Version="{RELEASE}" />
  </ItemGroup>
</Project>
"""
    return {"FirstView.csproj": project, "Program.cs": code, "Labels.resx": en, "Labels.ja.resx": ja}, output, typed


def archive(destination, sources):
    with ZipFile(destination, "w") as package:
        for name, content in sources.items():
            item = ZipInfo(name)
            item.create_system = 3
            item.external_attr = 0o100644 << 16
            package.writestr(item, content.encode("utf-8"))


def labels(sources):
    def read(name):
        root = ElementTree.fromstring(sources[name])
        return {node.attrib["name"]: node.findtext("value") for node in root.findall("data")}

    neutral, japanese = read("Labels.resx"), read("Labels.ja.resx")
    if not neutral or neutral.keys() != japanese.keys() or not all([*neutral.values(), *japanese.values()]):
        raise ValueError("The introductory example needs a label in both languages for every key.")
    rows = "".join(f'<tr><th scope="row">{escape(key)}</th><td lang="en">{escape(value)}</td>'
                   f'<td lang="ja">{escape(japanese[key])}</td></tr>' for key, value in neutral.items())
    return f"""<table><thead><tr><th>Key</th><th>Labels.resx</th><th>Labels.ja.resx</th></tr></thead>
<tbody>{rows}</tbody></table>"""


def options(name, legend, choices, selected):
    controls = "".join(f'<input type="radio" class="sr-only" id="sample-{key}" name="sample-{name}"'
                       f'{" checked" if key == selected else ""}><label for="sample-{key}">{label}</label>'
                       for key, label in choices)
    return f'<fieldset><legend class="sr-only">{legend}</legend>{controls}</fieldset>'


def report_options(page):
    t = page.t
    view = options("view", t("Report", "レポート"),
                   [("changes", t("Changes", "変更点")), ("current", t("Current", "現在値"))], "changes")
    language = options("locale", t("Report language", "レポートの言語"),
                       [("en", "English"), ("ja", "日本語")], page.lang)
    return f'<div class="report-options">{view}{language}</div>'


def report_tables(output):
    # Only render the four reports in the console transcript checked by eng/verify_usage.py.
    # 配布版で検証した標準出力から 4 つのレポートを取り出す。
    md = MarkdownIt("commonmark", {"html": False}).enable("table")
    current_en, changes_en, current_ja, changes_ja = output.strip().split("\n\n")
    results = ""
    for lang, current, changes in (("en", current_en, changes_en), ("ja", current_ja, changes_ja)):
        results += (f'<div class="report-{lang}" lang="{lang}">'
                    f'<div class="changes">{md.render(changes)}</div>'
                    f'<div class="current">{md.render(current)}</div></div>')

    return f'<div class="reports" aria-live="polite">{results}</div>'


def preview(sources, output, typed, page):
    t = page.t
    code = sources["Program.cs"]
    _, resources, model, _, _, main_end = code.strip().split("\n\n")
    loop = dedent(main_end.removesuffix("\n    }\n}"))
    comparison = loop.splitlines()[0]
    render = dedent(loop[loop.index("    var culture"):loop.index("    Console.Write")]).rstrip()
    if (code.count(".Compare(") != 1 or ".Select(" in code
            or "[assembly: StructureDisplayResource(typeof(Labels))]" not in resources
            or '[GenerateStructureSchema("app")]' not in model
            or "ImmutableArray<Node>" not in model or "Limits Limits" not in model
            or 'fields.Nodes.ByKey("web").Port' not in typed or "fields.Limits.Timeout" not in typed
            or "diff.After.RenderMarkdown(style)" not in render or "diff.RenderMarkdown(style)" not in render):
        raise ValueError("Start with a generated schema, resources and two reports from one full comparison.")

    if 'new[] { "en", "ja" }' not in loop or 'GetCultureInfo(language)' not in render:
        raise ValueError("Show each language from the example's culture loop.")
    source = options("source", t("Source files", "ソース"), [
        ("cs", t("Model", "モデル")), ("fields", t("Typed fields", "型付きの項目")), ("resx", ".resx")], "cs")
    styles = ""
    for lang in ("en", "ja"):
        localized = render.replace("GetCultureInfo(language)", f'GetCultureInfo("{lang}")')
        styles += f'<pre class="render report-{lang}"><code>{snippet(localized)}</code></pre>'

    declaration = snippet(resources + "\n" + model).replace("Resource(typeof", "Resource(<wbr>typeof")
    return f"""<section class="report-demo" aria-label="{t('One comparison, two reports', '一度の比較から二つのレポート')}">
<div class="report-tools">{source}
<a href="{page.root}assets/FirstView.zip" download>ZIP ↓</a></div>
<div class="report-source">
<div class="report-code">
<pre class="model"><code>{declaration}</code></pre>
<pre class="compare"><code>{snippet(comparison)}</code></pre>
{styles}
</div>
<div class="typed-fields">
<dl><dt>Name</dt><dd>Scalar</dd><dt>Limits</dt><dd>Group</dd><dt>Nodes</dt><dd>Repeated</dd></dl>
<pre><code>{snippet(typed.strip())}</code></pre>
<p>{t("Optional. Replace the comparison with this code to focus on web. The preview below uses the full schema.",
      "対象を絞るときだけ、この例のように生成された項目を指定します。下の表示はスキーマ全体の結果です。")}</p></div>
<div class="resources">{labels(sources)}
<p>{t("Use Type_Member as the key. StructuralView supplies the column headings and change labels.",
      "キーは「型名_プロパティ名」です。表の見出しと変更の種類は StructuralView が翻訳します。")}</p></div>
</div>
{report_options(page)}
{report_tables(output)}
</section>"""
