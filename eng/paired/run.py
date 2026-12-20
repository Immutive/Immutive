"""候補パッケージを計測する。比較元も指定した場合は二つを交互に計測する。"""
import argparse
from hashlib import sha256
from pathlib import Path
import json
import platform
import re
import shutil
import statistics
import subprocess
import tempfile
from xml.etree import ElementTree as ET
from zipfile import ZipFile

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[1]
PACKAGE = "Immutive.StructuralView"
BUILTIN = ("Generated", "Reflection", "Selected")


def build(source, dest, external):
    with ZipFile(source) as archive:
        meta = ET.fromstring(archive.read(PACKAGE + ".nuspec"))
        version = meta.findtext(".//{*}version")
        if meta.findtext(".//{*}id") != PACKAGE or not re.fullmatch("[0-9A-Za-z.+-]+", version or ""):
            raise ValueError(source)
    feed = dest / "feed"
    feed.mkdir(parents=True)
    shutil.copyfile(source, feed / f"{PACKAGE}.{version}.nupkg")
    for file in ("Directory.Build.props", "global.json"):
        shutil.copyfile(ROOT / file, dest / file)
    for file in ("Paired.csproj", "Program.cs", "External.cs"):
        shutil.copyfile(HERE / file, dest / file)
    sources = ('<add key="public" value="https://api.nuget.org/v3/index.json" />' if external else "")
    mapping = '<packageSource key="public"><package pattern="*" /></packageSource>' if external else ""
    (dest / "NuGet.Config").write_text(f"""<configuration><packageSources><clear/>
      <add key="local" value="feed" />{sources}</packageSources><packageSourceMapping>
      <packageSource key="local"><package pattern="{PACKAGE}" /></packageSource>
      {mapping}</packageSourceMapping></configuration>""", encoding="utf-8")
    subprocess.run(["dotnet", "build", "Paired.csproj", "-c", "Release", "-warnaserror",
                    "-p:RestorePackagesPath=" + str(dest / "packages"), "-p:ConsumerVersion=" + version,
                    "-p:External=" + str(external).lower()], cwd=dest, check=True)
    restored = dest / f"packages/{PACKAGE.lower()}/{version}/{PACKAGE.lower()}.{version}.nupkg"
    if source.read_bytes() != restored.read_bytes():
        raise RuntimeError(f"パッケージの内容が異なります {source}")
    return {"version": version, "sha256": sha256(source.read_bytes()).hexdigest()}


def read(text, sizes):
    result = {}
    for line in text.splitlines():
        if line.startswith("#"):
            continue
        size, pattern, method, operation, value, us, allocated = line.split("\t")
        if method in BUILTIN:
            key = (size, pattern, method, operation)
            if key in result or not (0 < float(us) < float("inf") and int(allocated) >= 0):
                raise ValueError(line)
            result[key] = (int(value), float(us), int(allocated))
    expected = {(str(n), p, m, op) for n in sizes for p in ("none", "first", "last", "sparse", "all")
                for m in BUILTIN for op in ("count", "first")}
    if set(result) != expected:
        raise RuntimeError(f"計測条件が一致しません {expected ^ set(result)}")
    return result


def review(rows):
    if len(rows) < 2 or len(rows) % 2:
        raise ValueError("基準・候補の測定を対にしてください。")
    for key in rows[0]:
        samples = [row[key] for row in rows]
        if len({x[0] for x in samples}) != 1:
            raise ValueError(f"結果が異なります {key}")
        base, head = samples[::2], samples[1::2]
        times = [y[1] / x[1] for x, y in zip(base, head)]
        yield [*key, str(samples[0][0]), *(str(statistics.median(row[i] for row in group))
              for i in (1, 2) for group in (base, head)), f"{statistics.median(times):.3f}"]


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("baseline", type=Path, nargs="?", help="手動計測で比較に使うパッケージ")
    parser.add_argument("candidate", type=Path)
    parser.add_argument("--quick", action="store_true", help="32 件だけを実行。比較時は開始順を逆にした 2 組")
    parser.add_argument("--external", action="store_true", help="別プロセスで比較用の 4 パッケージを復元し、差分の内容を照合")
    args = parser.parse_args()
    home = ROOT / "artifacts/paired"
    home.mkdir(exist_ok=True, parents=True)
    out = Path(tempfile.mkdtemp(dir=home))
    print(out, flush=True)
    sizes = [32] if args.quick else [128, 1024, 4096]
    with tempfile.TemporaryDirectory() as folder:
        root = Path(folder)
        versions = {label: build(package, root / label, False)
                    for label, package in (("base", args.baseline), ("head", args.candidate)) if package}
        if args.external:
            build(args.candidate, root / "external", True)
        (out / "inputs.json").write_text(json.dumps({"packages": versions, "sizes": sizes,
            "platform": platform.platform(), "dotnet": subprocess.check_output(["dotnet", "--info"], text=True)},
            indent=2), encoding="utf-8")
        for target in ("net10.0", "net11.0"):
            def execute(label, batch):
                result = subprocess.check_output(["dotnet", "--roll-forward", "LatestPatch",
                    f"bin/Release/{target}/Paired.dll", *(["--quick"] if args.quick else [])],
                    cwd=root / label, text=True)
                (out / f"{target}-{batch}-{label}.tsv").write_text(result, encoding="utf-8")
                return read(result, sizes)

            if args.baseline:
                rows = []
                for i in range(2 if args.quick else 6):
                    labels = ("base", "head") if i % 2 == 0 else ("head", "base")
                    pair = {label: execute(label, i) for label in labels}
                    rows.extend((pair["base"], pair["head"]))
                with (out / f"{target}-summary.tsv").open("w", encoding="utf-8") as stream:
                    print("size\tpattern\tmethod\toperation\tresult\tbase_us\thead_us\tbase_B\thead_B\ttime_ratio", file=stream)
                    for row in review(rows):
                        print("\t".join(row), file=stream)
            else:
                execute("head", 0)
            if args.external:
                execute("external", "probes")


if __name__ == "__main__":
    main()
