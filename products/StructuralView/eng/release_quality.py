"""Bind per-package inspection records to the original, unpublished candidate matrix."""
import argparse
from html import escape
import json
from pathlib import Path
import re
from xml.etree import ElementTree as ET
from zipfile import ZipFile

from candidate import VERSION, inspect_feed
from package_set import DEPENDENCIES, INVARIANTS, NAME, runtime_path, verify_hashes
from verify_distribution import REPOSITORY
from verify_matrix import TARGETS


# Scope of the existing checks. The workflow supplies the matrix result, not per-test counts.
SCOPE = {
    NAME: "Linux · SDK 10 consumer, generated schema, guides and Native AOT / 生成スキーマ・利用例・AOT",
    NAME + ".Validation": "Linux · ValidationContracts / モデルの検証と規則",
    NAME + ".Editing": "Linux · EditingContracts with a separate model / 外部モデルの編集契約",
    NAME + ".Blazor": "Linux · Razor rendering and static assets / Razor 描画・静的ファイル",
    NAME + ".WinForms": "Windows · WinForms in DesktopPlayground, clipboard / 画面操作・クリップボード",
    NAME + ".Wpf": "Windows · WPF in DesktopPlayground, clipboard / 画面操作・クリップボード",
}
LIMITS = ("Unpublished candidate. The workflow reports a combined matrix result. "
          "Individual test totals, coverage, performance limits, compatibility with released versions "
          "and publication are not established here. / 未公開候補。結果は検証ジョブの総合判定です。"
          "個別テスト数、カバレッジ、性能上限、公開版との互換性、配布状況は未確認です。")


def page(title, body):
    return ('<!doctype html><html lang="en"><meta charset="utf-8">'
            '<meta name="viewport" content="width=device-width,initial-scale=1">'
            f'<title>{escape(title)}</title>'
            '<style>body{max-width:52rem;margin:3rem auto;padding:0 1rem;'
            'font:1rem/1.65 system-ui;overflow-wrap:anywhere}h1{font-size:1.45rem}'
            'dt{font-weight:bold}dd{margin:0 0 1rem}a{color:#1259a1}</style>'
            f'<h1>{escape(title)}</h1><p>{LIMITS}</p>{body}</html>\n')


def records(feed, digest, commit, result, run, attempt):
    if result != "success":
        raise ValueError("Candidate matrix must succeed before reporting")
    if not re.fullmatch(r"[0-9a-f]{40}(?:[0-9a-f]{24})?", commit):
        raise ValueError("Expected a full Git commit ID")
    if not all(re.fullmatch(r"[1-9][0-9]*", n) for n in (run, attempt)):
        raise ValueError("Expected a workflow run and attempt")
    if set(SCOPE) != set(DEPENDENCIES) - {INVARIANTS}:
        raise ValueError("Review candidate coverage when changing the package set")
    if any(not item.is_file() or item.is_symlink() for item in feed.iterdir()):
        raise ValueError("Expected regular package files")
    hashes = inspect_feed(feed, digest, commit)
    source = f"{REPOSITORY}/actions/runs/{run}/attempts/{attempt}"
    outputs = {}
    links = []
    for name, scope in SCOPE.items():
        stem = f"{name}.{VERSION}"
        package = feed / (stem + ".nupkg")
        with ZipFile(package) as archive:
            names = archive.namelist()
            if (len(set(names)) != len(names)
                    or [n for n in names if n.endswith(".nuspec")] != [name + ".nuspec"]):
                raise ValueError("Duplicate files or ambiguous nuspec")
            spec = ET.fromstring(archive.read(name + ".nuspec"))
            deps = {d.attrib["id"]: d.attrib["version"] for d in spec.findall(".//{*}dependency")}
            runtime = runtime_path(name)
            dll_size = archive.getinfo(runtime + ".dll").file_size
            tools = {n: archive.getinfo(n).file_size for n in names
                     if n.startswith("analyzers/") and n.endswith(".dll")}
        targets = [t + ("-windows" if name.endswith((".WinForms", ".Wpf")) else "") for t in TARGETS]
        data = dict(stage="unpublished-candidate", package=name, version=VERSION,
                    commit=commit, matrix_result=result, run=source, scope=scope, targets=targets,
                    set_sha256=digest, package_sha256=hashes[package.name], package_bytes=package.stat().st_size,
                    runtime=runtime, runtime_dll_bytes=dll_size, analyzer_bytes=tools,
                    direct_dependencies=deps, limitations=LIMITS)
        outputs[stem + ".json"] = json.dumps(data, sort_keys=True, ensure_ascii=False, indent=2) + "\n"
        fields = [
            ("Candidate matrix / 一括検証", f"apps + desktop + website · {result}"),
            ("Package checks / 検査範囲", scope),
            ("Consumer targets / 利用側の対象", ", ".join(targets)),
            ("Runtime DLL / 実行時 DLL", f"{runtime}.dll · {dll_size:,} B"),
            ("Generator / 生成器", ", ".join(f"{n} · {size:,} B" for n, size in tools.items()) or "—"),
            ("Direct dependencies / 直接依存", ", ".join(f"{k} {v}" for k, v in deps.items()) or "—"),
            ("Original nupkg / 検証したファイル", f"{package.name} · {data['package_bytes']:,} B"),
            ("SHA-256", hashes[package.name]), ("Set SHA-256 / 一覧のハッシュ", digest), ("Commit", commit),
        ]
        details = "".join(f"<dt>{key}</dt><dd>{escape(value)}</dd>" for key, value in fields)
        outputs[stem + ".html"] = page(f"{name} {VERSION}",
            f'<p><a href="{source}">Actions</a> · <a href="{stem}.json">JSON</a> · '
            f'<a href="{REPOSITORY}/blob/{commit}/products/StructuralView/eng/candidate-quality.md">Verify / 照合方法</a></p>'
            f'<dl>{details}</dl>')
        links.append(f'<li><a href="{stem}.html">{name} {VERSION}</a></li>')
    outputs["index.html"] = page("StructuralView · Candidate checks / 開発候補の検証",
                                 "<ul>" + "".join(links) + "</ul>")
    verify_hashes(feed, hashes)
    return outputs


def report(action, feed, directory, **inputs):
    outputs = records(feed, **inputs)
    if action == "build":
        directory.mkdir(exist_ok=False, parents=True)
        for name, content in outputs.items():
            (directory / name).write_bytes(content.encode())
    if directory.is_symlink() or {p.name for p in directory.iterdir()} != set(outputs):
        raise ValueError("Incomplete or unexpected candidate reports")
    for name, content in outputs.items():
        path = directory / name
        if path.is_symlink() or not path.is_file() or path.read_bytes() != content.encode():
            raise ValueError(f"Changed candidate report: {name}")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("action", choices=("build", "verify"))
    parser.add_argument("feed", type=Path)
    parser.add_argument("directory", type=Path)
    parser.add_argument("--sha256", dest="digest", required=True)
    for option in ("commit", "result", "run", "attempt"):
        parser.add_argument("--" + option, required=True)
    report(**vars(parser.parse_args()))
