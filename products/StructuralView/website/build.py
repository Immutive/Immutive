"""Build one immutable version of the bilingual StructuralView site."""
import argparse
from concurrent.futures import ThreadPoolExecutor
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
from branding import REPO, brand, dress_report, product_source, products
from releases import COMMIT, VERSION, version_notice

HERE = Path(__file__).resolve().parent
ROOT = HERE.parent
sys.path.append(str(ROOT / "eng"))
from package_set import DEPENDENCIES, INVARIANTS, NAME, EDITING, VALIDATION, project_name  # noqa: E402

from package_guides import LABEL, UI, navigation, diagram, package_table, ui_snippets  # noqa: E402
import search_index  # noqa: E402

ENV = Environment(loader=FileSystemLoader(HERE / "templates"), autoescape=True,
                  undefined=StrictUndefined, trim_blocks=True, lstrip_blocks=True)
ENV.globals["icon"] = lambda name, size=18: Markup(brand.icon(name, size))


def dump(file, data):
    file.write_text(json.dumps(data, ensure_ascii=False, separators=(",", ":")), encoding="utf-8")


def fingerprint(file):
    return hashlib.sha256(file.read_bytes()).hexdigest()[:16]


def csharp(code):
    tokens = highlight(code, CSharpLexer(), HtmlFormatter(nowrap=True)).rstrip()
    return Markup(re.sub(r'<span class="n">(\w+)</span>(?=<span class="p">\()', r'<span class="nf">\1</span>', tokens))


def code_block(code, language="csharp"):
    text = escape(code)
    if language == "csharp":
        # Allow a method chain to wrap at a dot without changing copied C#.
        text = str(csharp(code)).replace('<span class="p">.', '<wbr><span class="p">.')
    return f'<pre tabindex="0"><code class="language-{language}">{text}</code></pre>'


def overview(packages, t):
    extra = ""
    if EDITING in packages:
        extra = t(" You can edit drafts and validate input without changing the original.",
                  "元のモデルを変えずに下書きを編集・検証できます。")
    elif VALIDATION in packages:
        extra = t(" You can also validate input.", "入力の検証にも使えます。")
    return t("See exactly what changed in your model. Show the same changes in trees, tables and multilingual reports.",
             "モデルのどこが変わったか、一目でわかる。同じ差分をツリーや表、多言語レポートで確認できます。") + extra


def guide(ctx):
    lang, route, version = (ctx[x] for x in ["lang", "route", "version"])
    text = (HERE / "content" / (route + (".ja" if lang == "ja" else "") + ".md")).read_text("utf-8")
    flags = {"next": version == "next", "stable": version != "next", "ui": bool(UI.intersection(ctx["packages"]))}
    flags["query"] = "invariantQuery" in ctx["snippets"]
    for package, label in LABEL.items():
        flags[label.lower()] = package in ctx["packages"]
    for key, enabled in flags.items():
        text = re.sub(rf"(?m)^<!-- {key} -->\n(.*?)^<!-- /{key} -->(?:\n|$)", r"\1" if enabled else "", text, flags=re.S)
    text = text.replace("{{base}}sample.zip", "{{base}}sample.zip?rev=" + ctx["hashes"]["sample.zip"])
    heading, _, text = text.partition("\n")
    if not heading.startswith("# "):
        raise ValueError(route)
    text = re.sub(r"{{code:(\w+)}}", lambda m: code_block(ctx["snippets"][m[1]]), text)
    if "{{references}}" in text:
        if version == "next":
            lines = [f"src/{project}/{project}.csproj" for project in map(project_name, ctx["packages"])]
            label = ctx["t"]("Find the matching projects in [the full source]({{repozip}}).",
                             "[この版のソース一式]({{repozip}})で、必要なプロジェクトの場所を確認します。")
            result = label + "\n\n" + code_block("\n".join(lines), "text")
        else:
            label = ctx["t"]("Run only the command for the chosen package.",
                             "選んだパッケージのコマンドを 1 つだけ実行します。")
            result = label + "\n\n" + "\n\n".join(
                code_block(f"dotnet package add {name} --version {ctx['invariants_version'] if name == INVARIANTS else version}", "sh")
                for name in ctx["packages"])
        text = text.replace("{{references}}", result)
    if route == "invariants" and ctx["invariants_quality"]:
        readme = "README.ja.md" if lang == "ja" else "README.md"
        text = text.replace("({{github}}/eng/quality/" + readme + ")",
                            "(" + ctx["base"] + "quality/invariants/report.html)")
    if "{{diagram}}" in text:
        text = text.replace("{{diagram}}", diagram(ctx))
    if "{{packages}}" in text:
        text = text.replace("{{packages}}", package_table(ctx))
    for key, value in {"base": ctx["base"], "github": ctx["github"], "version": version,
                       "invariantsVersion": ctx["invariants_version"],
                       "repozip": ctx["repo"] + "/archive/" + ctx["sha"] + ".zip",
                       "tree": ctx["tree"], "install": code_block("dotnet run --project website/sample", "sh")}.items():
        text = text.replace("{{" + key + "}}", value)
    if re.search(r"{{|<!-- /?(?:next|stable|ui|core|invariants|query|editing|validation|blazor|winforms|wpf) -->", text):
        raise ValueError(f"{route}: unexpanded template")
    return heading[2:], markdown(text, extensions=["tables", "fenced_code", "attr_list"])


def related(body, route, coverage, ja):
    """Show a compact reverse index of decisions for each section with mapped declarations."""
    soup = BeautifulSoup(body, "html.parser")
    sections = {}
    for row in coverage["symbols"]:
        if row["guide"].startswith(route + "/"):
            target = row["guide"].partition("#")[2]
            sections.setdefault(target, {}).setdefault(row["feature"], row)
    for target, groups in sections.items():
        heading = soup.find(id=target) if target else None
        if target and not heading:
            raise ValueError(f"Missing guide section {route}#{target}")
        links = soup.new_tag("details", attrs={"class": "related"})
        summary = soup.new_tag("summary")
        summary.string = ("関連 API と使い分け" if ja else "Related APIs and decisions") + f" ({len(groups)})"
        links.append(summary)
        for key, row in groups.items():
            link = soup.new_tag("a", href="../" + row["reference"].partition("#")[0] + "#use-" + key)
            link.string = coverage["features"][key]["feature"][ja] + " · " + row["type"]
            links.append(link)
        following = heading.find_next_sibling(["h2", "h3"]) if heading else None
        if following:
            following.insert_before(links)
        else:
            soup.append(links)
    return str(soup)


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
            # Keep paragraph boundaries for a readable search preview.
            prefix = "\n" if element.name == "p" else " "
            topic[2].append(prefix + element.get_text(" ", strip=True).replace("\n", " ") + prefix)
        sections.append(topic)
    for table in soup.find_all("table"):
        table.wrap(soup.new_tag("div", attrs={"class": "table-scroll", "tabindex": 0}))
    return Markup(str(soup)), toc, [(name, anchor, " ".join(parts)) for name, anchor, parts in sections]


def render(out, version, sha, packages, runtime, references, coverage, invariants=None):
    editing = EDITING in packages
    snippets = json.loads((out / "snippets.json").read_text("utf-8"))
    snippets.update(ui_snippets(packages))
    scripts = ("site.js", "styles.css", "versions.js", "demo.js", "sample.zip")
    shutil.copytree(HERE / "assets", out / "assets", dirs_exist_ok=True)
    shutil.copytree(brand.FONTS, out / "assets", dirs_exist_ok=True)
    for name in ("versions.js", "demo.js"):
        shutil.copyfile(HERE / name, out / name)
    report = out / "quality/invariants/report.html"
    css = (brand.stylesheet(fonts="assets") + brand.css("product-tokens.css")
           + brand.css(HERE / "styles.css") + brand.css(HERE / "reference/api.css"))
    if report.is_file():
        css += brand.css("reports.css")
    (out / "styles.css").write_text(css, encoding="utf-8")
    (out / "site.js").write_text(brand.script() + (HERE / "site.js").read_text("utf-8"), encoding="utf-8")
    hashes = {key: fingerprint(out / key) for key in scripts}
    if report.is_file():
        dress_report(report, hashes["styles.css"])
    prepared = {key: str(csharp(code)) for key, code in snippets.items() if key != "starter"}
    basic = {key: code for key, code in prepared.items() if key in {
        "basicModel", "basicBefore", "basicAfter", "basicKeep", "basicBoth", "basicA", "basicB"}}
    review = {key: code for key, code in prepared.items() if not key.startswith("basic")}
    simple_result = json.loads((out / "basic.json").read_text("utf-8"))
    package_labels = {row["reference"].partition("#")[0].rstrip("/"): LABEL[row["package"]]
                      for row in coverage["symbols"]}
    for lang in ("en", "ja"):
        ja = lang == "ja"

        def t(en, jp):
            return jp if ja else en

        groups, chapters = navigation(packages, t)
        path_order = list(chapters)
        articles = {**chapters,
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
            ctx = dict(lang=lang, t=t, chapters=chapters, groups=groups, route=route, base=base, local=local,
                       brand=brand, products=products(lang), version_note=version_notice(version, lang),
                       previous=path_order[position-1] if position else None,
                       following=path_order[position+1] if position is not None and position+1 < len(path_order) else None,
                       alternate=base + ("" if ja else "ja/") + (route + "/" if route else ""),
                       version=version, packages=packages, sha=sha, editing=editing,
                       overview=overview(packages, t), hashes=hashes,
                       invariants_version=invariants["version"] if invariants else version,
                       invariants_quality=report.is_file(),
                       repo=REPO, github=product_source(sha), tree=product_source(sha, "tree"),
                       snippets=snippets, runtime=runtime,
                       initial=initial if route else simple_result, prepared=review if route else basic,
                       home=not route, demo=route in ("", "playground"))
            toc = []
            api = route.split("/")[0] == "api"
            if not ctx["demo"]:
                if not api:
                    title, body = guide(ctx)
                    body = related(body, route, coverage, ja)
                body, toc, sections = article(body, title, api)
                entries = list(entries) + sections
            if not entries or entries[0][0] != title or entries[0][1]:
                summary = ctx["overview"] if ctx["home"] else (
                    t("C# • Compare • TimeoutMs", "C# • 比較 • TimeoutMs") if ctx["demo"] else title)
                entries = [(title, "", summary)] + entries
            if ctx["home"]:
                entries.append((t("Quality and limitations", "品質評価と制約"), "quality",
                                t("Comparison, display and API coverage", "比較と表示の検証、API の検証範囲")))
            for item, anchor, description in entries:
                index.append(dict(title=item, url=(path or "./") + ("#" + anchor if anchor else ""),
                                  text=description, page=(package_labels[route] + " · " + title if route in package_labels else title)))
            results.append((ctx, dict(title=title, body=body, toc=toc, api=api)))
        search = out / f"search.{lang}.json"
        dump(search, search_index.prepare(index, lang, packages))
        digest = fingerprint(search)
        for ctx, info in results:
            html = ENV.get_template("page.html").render(**ctx, **info, search=digest)
            dest = out / ("ja" if ja else "") / ctx["route"]
            (dest / "index.html").write_text(html, encoding="utf-8")
        print(lang, len(pages), "pages,", len(index), "search entries")


def build(out, version, sha, packages, quality=None, invariants=None, *, parallel_preview=False, verify_core=False):
    import api
    import coverage_report
    import sample_build
    if verify_core and version != "next":
        raise ValueError("--verify-core requires --version next")
    with TemporaryDirectory(dir=out.parent) as temp:
        stage = Path(temp)
        inv_version, inv_sha = (invariants["version"], invariants["sha"]) if invariants else (version, sha)
        if quality:
            from quality.publication import install_site
            install_site(quality, stage, inv_version, inv_sha, packages)

        def samples():
            # Each sample builds from its own extracted ZIP. Keep the two .NET builds sequential.
            sample_build.build(stage, version, sha, packages, invariants_version=inv_version)
            if verify_core:
                print("Checking the Core-only ZIP after the full sample", flush=True)
                sample_build.verify_core()
                print("Core-only ZIP passed", flush=True)

        if parallel_preview and version == "next":
            # Only the API uses checkout build outputs.
            # Join the worker before rendering or cleaning up the stage, even if the API fails.
            with ThreadPoolExecutor(max_workers=1) as worker:
                sample = worker.submit(samples)
                types = api.prepare(version, sha, packages, invariants)
                sample.result()
        else:
            types = api.prepare(version, sha, packages, invariants)
            samples()
        runtime = stage / "runtime"
        digest = hashlib.sha256()
        for path in sorted(runtime.rglob("*")):
            if path.is_file():
                digest.update(str(path.relative_to(runtime)).encode())
                digest.update(path.read_bytes())
        name = "runtime-" + digest.hexdigest()[:16]
        runtime.rename(stage / name)
        references = list(api.pages(version, sha, packages, types=types, invariants=invariants))
        coverage = coverage_report.generate(stage, types, references, version, sha)
        render(stage, version, sha, packages, name, references, coverage, invariants)
        info = dict(version=version, sha=sha, packages=packages, runtime=name)
        if invariants:
            info["invariants"] = invariants
        dump(stage / "site.json", info)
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
    parser.add_argument("--parallel-preview", action="store_true",
                        help="Build the next preview's sample and API in parallel")
    parser.add_argument("--verify-core", action="store_true",
                        help="Also check the Core-only download for next after the full sample")
    parser.add_argument("--sha", default=subprocess.check_output(
        ["git", "rev-parse", "HEAD"], text=True, cwd=ROOT).strip())
    parser.add_argument("--invariants-quality", type=Path)
    parser.add_argument("--invariants-release", nargs=2, metavar=("VERSION", "SHA"))
    parser.add_argument("--packages", nargs="+", choices=list(DEPENDENCIES))
    args = parser.parse_args()
    if args.parallel_preview and args.version != "next":
        parser.error("--parallel-preview requires --version next")
    if args.verify_core and args.version != "next":
        parser.error("--verify-core requires --version next")
    if args.version != "next" and (not args.packages or not re.fullmatch(r"[1-9]\d*\.\d+\.\d+", args.version)):
        parser.error("A release needs a v1+ version number and explicit --packages from NuGet")
    if not re.fullmatch("[a-f0-9]{40}(?:[a-f0-9]{24})?", args.sha):
        parser.error("Use the complete product commit SHA")
    names = args.packages or list(DEPENDENCIES)
    if NAME not in names or any(dep in DEPENDENCIES and dep not in names for n in names for dep in DEPENDENCIES[n]):
        parser.error("Incomplete package set")
    invariants = None
    if args.invariants_release:
        number, commit = args.invariants_release
        if (not VERSION.fullmatch(number) or not COMMIT.fullmatch(commit) or INVARIANTS not in names
                or args.version == "next" or not args.invariants_quality):
            parser.error("Expected a published Invariants version, commit and verified quality report")
        invariants = {"version": number, "sha": commit}
    args.output.parent.mkdir(parents=True, exist_ok=True)
    build(args.output.absolute(), args.version, args.sha, names, args.invariants_quality, invariants,
          parallel_preview=args.parallel_preview, verify_core=args.verify_core)
