"""配布パッケージに埋め込んだ Portable PDB と Git のソースを照合する。"""
import argparse
from concurrent.futures import ThreadPoolExecutor
from hashlib import sha256
from io import BytesIO
import json
from pathlib import Path
import re
import subprocess
import tarfile
from tempfile import TemporaryDirectory
import time
from urllib.request import urlopen
from zipfile import ZipFile

ROOT = Path(__file__).resolve().parents[1]
RAW = "https://raw.githubusercontent.com/Immutive/StructuralView/"
MONOREPO_RAW = "https://raw.githubusercontent.com/Immutive/Immutive/"
PRODUCT = "products/StructuralView/"
MODULES = {
    "lib/net10.0/Immutive.StructuralView.dll": "src/StructuralView/",
    "analyzers/dotnet/cs/Immutive.StructuralView.Generator.dll": "src/StructuralView.Generator/",
}


def is_monorepo(source):
    return source.resolve().parts[-2:] == ("products", "StructuralView")


def git_sources(source, commit):
    # Use Git's bytes even when the checkout contains edited files.
    data = subprocess.check_output(["git", "-c", "core.autocrlf=false", "archive", "--format=tar", commit, "src"],
                                   cwd=source)
    with tarfile.open(fileobj=BytesIO(data)) as archive:
        return {entry.name: sha256(archive.extractfile(entry).read()).hexdigest()
                for entry in archive if entry.isfile() and entry.name.endswith((".cs", ".razor"))}


def check_documents(modules, expected, commit, projects=MODULES, *, isolated=False, monorepo=False):
    prefix = "/_/" + (PRODUCT if monorepo else "")
    raw = MONOREPO_RAW if monorepo else RAW
    if sorted(m["name"] for m in modules) != sorted(projects):
        raise RuntimeError("Source Link の検証対象 DLL を確認してください。")
    generated = 0
    for module in modules:
        name = module["name"]
        project = projects[name]
        if module["map"] != {"documents": {"/_/*": f"{raw}{commit}/*"}}:
            raise RuntimeError(f"Source Link のリポジトリまたはコミットが異なります。{name}")
        # --artifacts-path maps the separate temporary build tree to /_1/. Only
        # embedded generated C# may use this root, and only for this project.
        generated_root = (f"/_1/obj/{Path(project).name}/release/" if isolated
                          else f"{prefix}{project}obj/Release/")
        seen = set()
        for doc in module["documents"]:
            path = doc["path"]
            rel = path.removeprefix(prefix)
            is_generated = path.startswith(generated_root) and path.endswith(".cs")
            if (not (is_generated or path.startswith(prefix + "src/") and rel.endswith((".cs", ".razor")))
                    or re.search(r"[\\:]", path) or {"", ".", ".."}.intersection(path[1:].split("/")) or rel in seen):
                raise RuntimeError(f"PDB 内のパスが正規化されていないか重複しています。{path}")
            seen.add(rel)
            if is_generated:
                # The metadata reader verifies the checksum of every embedded source.
                if not doc["embedded"]:
                    raise RuntimeError(f"生成ファイルが埋め込まれていません。{path}")
                generated += 1
            elif rel not in expected or expected[rel] != doc["hash"]:
                raise RuntimeError(f"PDB のソースが Git と一致しません。{path}")
        missing = {p for p in expected if p.startswith(project)} - seen
        if missing or not seen:
            raise RuntimeError(f"PDB にソースがありません。{name} {sorted(missing)}")
    return generated


def download_source(url):
    for attempt in range(3):
        try:
            with urlopen(url, timeout=20) as response:
                return response.read()
        except OSError:
            if attempt == 2:
                raise
            time.sleep(2 ** attempt)


def check_remote(expected, commit, *, monorepo=False):
    base = f"{MONOREPO_RAW}{commit}/{PRODUCT}" if monorepo else f"{RAW}{commit}/"
    # Construct URLs only from Git paths and the verified commit, never from arbitrary PDB data.
    def compare(path):
        data = download_source(base + path)
        if sha256(data).hexdigest() != expected[path]:
            raise RuntimeError(f"GitHub のソースが PDB と一致しません。{path}")

    with ThreadPoolExecutor(max_workers=3) as pool:
        list(pool.map(compare, sorted(expected)))
    print(f"Source Link から {len(expected)} ファイルを取得して照合しました。", flush=True)


def verify_source_link(package, source, commit, *, online=False):
    verify_modules([package], source, commit, MODULES, online=online)


def compiled_sources(packages, projects, expected):
    # Invariants ships this file-based app as text. Check it against the same
    # Git revision, then reject it as a source document of any compiled DLL.
    module = "lib/net10.0/Immutive.Invariants.dll"
    tool = "tools/CompareInvariants.cs"
    source = "src/Immutive.Invariants/" + tool
    if module not in projects or source not in expected:
        return expected
    payload = tool + ".txt"
    found = False
    for package in packages:
        with ZipFile(package) as archive:
            names = archive.namelist()
            owns_tool = module in names
            if tool in names or names.count(payload) != int(owns_tool):
                raise RuntimeError(f"比較ツールの同梱先または件数が異なります。{package}")
            if owns_tool:
                if found or sha256(archive.read(payload)).hexdigest() != expected[source]:
                    raise RuntimeError(f"比較ツールの重複または Git との不一致があります。{package}")
                found = True
    if not found:
        raise RuntimeError("比較ツールを含む Invariants パッケージがありません。")
    return {path: digest for path, digest in expected.items() if path != source}


def verify_modules(packages, source, commit, projects, *, online=False, isolated=False):
    with TemporaryDirectory() as folder:
        report = Path(folder) / "modules.json"
        subprocess.run(["dotnet", "run", "--project", ROOT / "eng/SourceLink", "-c", "Release",
                        "--no-launch-profile", "--", *(p.resolve() for p in packages), report], cwd=ROOT, check=True)
        modules = json.loads(report.read_text(encoding="utf-8"))
    expected = compiled_sources(packages, projects, git_sources(source, commit))
    monorepo = is_monorepo(source)
    prefix = "/_/" + (PRODUCT if monorepo else "")
    generated = check_documents(modules, expected, commit, projects, isolated=isolated, monorepo=monorepo)
    tracked = {d["path"].removeprefix(prefix) for m in modules for d in m["documents"]} & expected.keys()
    print(f"Source Link {commit} / DLL {len(modules)} 件、Git {len(tracked)} 件、埋め込み生成ファイル {generated} 件を照合しました。",
          flush=True)
    if online:
        check_remote({p: expected[p] for p in tracked}, commit, monorepo=monorepo)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("package", type=Path)
    parser.add_argument("--online", action="store_true", help="GitHub からソースを取得して照合する")
    args = parser.parse_args()
    revision = subprocess.check_output(["git", "rev-parse", "HEAD"], cwd=ROOT, text=True).strip()
    verify_source_link(args.package, ROOT, revision, online=args.online)
