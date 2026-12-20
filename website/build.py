"""Build one immutable version of the bilingual StructuralView site."""
import argparse
import hashlib
import json
from pathlib import Path
import re
import shutil
import subprocess
import sys
from tempfile import TemporaryDirectory

from bs4 import BeautifulSoup
from jinja2 import Environment, FileSystemLoader, StrictUndefined
from markdown import markdown
from markupsafe import Markup, escape
from pygments import highlight
from pygments.formatters import HtmlFormatter
from pygments.lexers import CSharpLexer
from sample_build import TESTED_CORE

HERE = Path(__file__).resolve().parent
ROOT = HERE.parent
sys.path.append(str(ROOT / "eng"))
from package_set import DEPENDENCIES, NAME, EDITING, VALIDATION  # noqa: E402

REPO = "https://github.com/Immutive/StructuralView"
# One ordered reading path. Hands-on application routes are linked from the relevant lessons.
CHAPTERS = {
    "concepts": ("Schema and data", "スキーマとデータ"),
    "selection": ("Select and read", "選択と読み取り"),
    "comparison": ("Compare", "比較"),
    "display": ("Display and export", "表示と出力"),
    "editing": ("Validate and edit", "検証と編集"),
    "guide": ("Install and run", "導入と実行"),
    "adoption": ("Evaluate the fit", "採用の判断"),
    "migration": ("Upgrade safely", "移行"),
}
ENV = Environment(loader=FileSystemLoader(HERE / "templates"), autoescape=True,
                  undefined=StrictUndefined, trim_blocks=True, lstrip_blocks=True)


def dump(file, data):
    file.write_text(json.dumps(data, ensure_ascii=False, separators=(",", ":")), encoding="utf-8")


def fingerprint(file):
    return hashlib.sha256(file.read_bytes()).hexdigest()[:16]


def csharp(code):
    tokens = highlight(code, CSharpLexer(), HtmlFormatter(nowrap=True)).rstrip()
    return Markup(re.sub(r'<span class="n">(\w+)</span>(?=<span class="p">\()', r'<span class="nf">\1</span>', tokens))


def code_block(code, language="csharp"):
    text = csharp(code) if language == "csharp" else escape(code)
    return f'<pre tabindex="0"><code class="language-{language}">{text}</code></pre>'


def overview(packages, t):
    if EDITING in packages:
        use = t("compare immutable .NET models by key, edit drafts and validate input",
                "キーで比較し、元の値を保ったまま編集・検証")
    elif VALIDATION in packages:
        use = t("compare immutable .NET models by key and validate input",
                "キーで比較し、入力を検証")
    else:
        use = t("compare immutable .NET models by key", "キーで比較")
    return t(f"Use one schema generated from C# attributes to {use}. "
             "Show changes in trees, tables and multilingual reports.",
             f"C# の属性から生成したスキーマで、不変の .NET モデルを{use}できます。"
             "差分はツリーや表に表示し、多言語レポートにも出力できます。")


def install(version, t):
    result = code_block("dotnet run --project website/sample", "sh")
    if version != "next":
        result += "\n\n" + t("In a separate application, install Core with",
                              "自分のアプリに Core を導入するときは、次のコマンドを使います。")
        result += "\n\n" + code_block(f"dotnet package add {NAME} --version {version}", "sh")
    return result


def package_table(ctx):
    t = ctx["t"]
    rows = ["| " + t("Package | Direct dependencies", "パッケージ | 直接の依存先") + " |", "|---|---|"]
    for name in ctx["packages"]:
        dependencies = [dep.removeprefix(NAME + ".") if dep != NAME else "Core"
                        for dep in DEPENDENCIES[name]]
        rows.append(f"| `{name}` | {', '.join(dependencies) or '—'} |")
    return "\n".join(rows)


def guide(ctx):
    lang, route, version = (ctx[x] for x in ["lang", "route", "version"])
    text = (HERE / "content" / (route + (".ja" if lang == "ja" else "") + ".md")).read_text("utf-8")
    flags = {"next": version=="next", "stable": version!="next"}
    for suffix in ("Editing", "Validation", "Blazor", "WinForms", "Wpf"):
        flags[suffix.lower()] = NAME + "." + suffix in ctx["packages"]
    for key, enabled in flags.items():
        text = re.sub(rf"<!-- {key} -->(.*?)<!-- /{key} -->", r"\1" if enabled else "", text, flags=re.S)
    text = text.replace("{{base}}sample.zip", "{{base}}sample.zip?rev=" + ctx["hashes"]["sample.zip"])
    heading, _, text = text.partition("\n")
    if not heading.startswith("# "):
        raise ValueError(route)
    text = re.sub(r"{{code:(\w+)}}", lambda m: code_block(ctx["snippets"][m[1]]), text)
    for key, value in {"base": ctx["base"], "github": ctx["github"], "version": version, "testedCore": TESTED_CORE,
                       "packages": package_table(ctx), "install": install(version, ctx["t"])}.items():
        text = text.replace("{{" + key + "}}", value)
    if re.search(r"{{|<!-- /?(?:next|stable|editing|validation|blazor|winforms|wpf) -->", text):
        raise ValueError(f"{route}: unexpanded template")
    return heading[2:], markdown(text, extensions=["tables", "fenced_code", "attr_list"])


def article(body, title, is_api):
    """Assign stable section anchors. Index whole sections, including code."""
    soup = BeautifulSoup(body, "html.parser")
    toc, sections = [], []
    for i, heading in enumerate(soup.find_all("h2"), start=1):
        if "id" not in heading.attrs:
            heading["id"] = f"section-{i}"
        toc.append((heading["id"], heading.get_text(strip=True)))
    if not is_api:
        topic = (title, "", [])
        for element in soup.children:
            if element.name == "h2":
                sections.append(topic)
                topic = (element.get_text(strip=True), element["id"], [])
            topic[2].append(element.get_text(" ", strip=True))
        sections.append(topic)
    for table in soup.find_all("table"):
        table.wrap(soup.new_tag("div", attrs={"class": "table-scroll", "tabindex": 0}))
    return Markup(str(soup)), toc, [(name, anchor, " ".join(parts)) for name, anchor, parts in sections]


def render(out, version, sha, packages, runtime, references):
    editing = EDITING in packages
    snippets = json.loads((out / "snippets.json").read_text("utf-8"))
    scripts = ("site.js", "styles.css", "versions.js", "demo.js", "sample.zip")
    shutil.copytree(HERE / "assets", out / "assets", dirs_exist_ok=True)
    for name in scripts[:-1]:
        shutil.copyfile(HERE / name, out / name)
    with (out / "styles.css").open("a", encoding="utf-8") as css:
        css.write((HERE / "reference/api.css").read_text("utf-8"))
    hashes = {key: fingerprint(out / key) for key in scripts}
    prepared = {key: str(csharp(code)) for key, code in snippets.items() if key != "starter"}
    basic = {key: code for key, code in prepared.items() if key in {
        "basicModel", "basicBefore", "basicAfter", "basicKeep", "basicBoth", "basicA", "basicB"}}
    review = {key: code for key, code in prepared.items() if not key.startswith("basic")}
    simple_result = json.loads((out / "basic.json").read_text("utf-8"))
    for lang in ("en", "ja"):
        ja = lang == "ja"

        def t(en, jp):
            return jp if ja else en

        chapters = {slug: t(*label) for slug, label in CHAPTERS.items() if slug != "editing" or editing}
        path_order = list(chapters)
        articles = {**chapters, "examples": t("Service configuration", "サービス設定への応用"),
                    "playground": t("Review service settings", "設定を操作する")}
        first = [("", "Define once. View anywhere.", "", [])]
        pages = first + [(slug, title, "", []) for slug, title in articles.items()]
        pages.extend((slug, title, body, entries) for slug, loc, title, body, entries in references if loc == lang)
        initial = json.loads((out / t("initial.json", "initial.ja.json")).read_text(encoding="utf-8"))
        index, results = [], []
        for route, title, body, entries in pages:
            path = ("ja/" if ja else "") + (route + "/" if route else "")
            base = "../" * path.count("/") or "./"
            local = base + ("ja/" if ja else "")
            dest = out / path
            dest.mkdir(parents=True, exist_ok=True)
            position = path_order.index(route) if route in chapters else None
            ctx = dict(lang=lang, t=t, chapters=chapters, route=route, base=base, local=local,
                       previous=path_order[position-1] if position else None,
                       following=path_order[position+1] if position is not None and position+1 < len(path_order) else None,
                       alternate=base + ("" if ja else "ja/") + (route + "/" if route else ""),
                       version=version, packages=packages, sha=sha, editing=editing,
                       overview=overview(packages, t), hashes=hashes,
                       repo=REPO, github=f"{REPO}/blob/{sha}", snippets=snippets, runtime=runtime,
                       initial=initial if route else simple_result, prepared=review if route else basic,
                       home=not route, demo=route in ("", "playground"))
            toc = []
            api = route.split("/")[0] == "api"
            if not ctx["demo"]:
                if not api:
                    title, body = guide(ctx)
                body, toc, sections = article(body, title, api)
                entries = list(entries) + sections
            if not entries or entries[0][0] != title or entries[0][1]:
                summary = ctx["overview"] if ctx["home"] else (
                    t("C# • Compare • TimeoutMs", "C# • 比較 • TimeoutMs") if ctx["demo"] else title)
                entries = [(title, "", summary)] + entries
            for item, anchor, description in entries:
                index.append(dict(title=item, url=(path or "./") + ("#" + anchor if anchor else ""),
                                  text=description, page=title))
            results.append((ctx, dict(title=title, body=body, toc=toc, api=api)))
        search = out / f"search.{lang}.json"
        dump(search, index)
        digest = fingerprint(search)
        for ctx, info in results:
            html = ENV.get_template("page.html").render(**ctx, **info, search=digest)
            dest = out / ("ja" if ja else "") / ctx["route"]
            (dest / "index.html").write_text(html, encoding="utf-8")
        print(lang, len(pages), "pages,", len(index), "search entries")


def build(out, version, sha, packages):
    import api
    import sample_build
    with TemporaryDirectory(dir=out.parent) as temp:
        stage = Path(temp)
        sample_build.build(stage, version, sha, packages)
        runtime = stage / "runtime"
        digest = hashlib.sha256()
        for path in sorted(runtime.rglob("*")):
            if path.is_file():
                digest.update(str(path.relative_to(runtime)).encode())
                digest.update(path.read_bytes())
        name = "runtime-" + digest.hexdigest()[:16]
        runtime.rename(stage / name)
        render(stage, version, sha, packages, name, list(api.pages(version, sha, packages)))
        dump(stage / "site.json", dict(version=version, sha=sha, packages=packages, runtime=name))
        if out.exists():
            if any(out.iterdir()) and not (out / "site.json").is_file():
                raise ValueError(f"Refusing to replace unrelated directory: {out}")
            out.rename(stage.parent / Path(temp + ".old").name)
            shutil.rmtree(temp + ".old")
        stage.rename(out)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--output", type=Path, default=ROOT / "artifacts/website")
    parser.add_argument("--version", default="next")
    parser.add_argument("--sha", default=subprocess.check_output(
        ["git", "rev-parse", "HEAD"], text=True, cwd=ROOT).strip())
    parser.add_argument("--packages", nargs="+", choices=list(DEPENDENCIES))
    args = parser.parse_args()
    if args.version != "next" and (not args.packages or not re.fullmatch(r"[1-9]\d*\.\d+\.\d+", args.version)):
        parser.error("A release needs a v1+ version number and explicit --packages from NuGet")
    if not re.fullmatch("[a-f0-9]{40}(?:[a-f0-9]{24})?", args.sha):
        parser.error("Use the complete product commit SHA")
    names = args.packages or list(DEPENDENCIES)
    if NAME not in names or any(dep in DEPENDENCIES and dep not in names for n in names for dep in DEPENDENCIES[n]):
        parser.error("Incomplete package set")
    args.output.parent.mkdir(parents=True, exist_ok=True)
    build(args.output.absolute(), args.version, args.sha, names)
