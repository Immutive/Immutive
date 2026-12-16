"""公開版または検証済み候補の実パッケージでLinux x64のtrim/AOTを試験する。"""

from pathlib import Path
import argparse
import hashlib
import json
import re
import subprocess
import tempfile
import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parents[1]
PACKAGE = "Immutive.ValueCollections"
VERSION = "1.0.0"
SHA256 = "345d801cd019ea0f0f3cfb39027eeb8f89fc8e66adac62e1281032a54bcf62e7"
RID = "linux-x64"


def run(*args, cwd):
    print("+", *args, flush=True)
    subprocess.run(args, cwd=cwd, check=True)


def package_identity(feed: Path, report: Path | None = None, commit: str | None = None):
    version, digest = VERSION, SHA256
    if report is not None:
        value = json.loads(report.read_text(encoding="utf-8"))
        if value.get("status") != "passed" or value.get("package") != PACKAGE or commit is None or value.get("commit") != commit:
            raise ValueError("候補パッケージの検証結果またはコミットが一致しません。")
        version, digest = value.get("version"), value.get("package_sha256")
        if not isinstance(version, str) or not re.fullmatch(r"[0-9]+\.[0-9]+\.[0-9]+(?:-[0-9A-Za-z.-]+)?", version):
            raise ValueError("候補パッケージのバージョンが不正です。")
        if not isinstance(digest, str) or not re.fullmatch(r"[0-9a-f]{64}", digest):
            raise ValueError("候補パッケージのSHA-256が不正です。")
    archive = feed / f"{PACKAGE}.{version}.nupkg"
    if hashlib.sha256(archive.read_bytes()).hexdigest() != digest:
        raise ValueError("パッケージのSHA-256が一致しません。")
    return version


def verify(feed: Path, report: Path | None = None):
    commit = subprocess.check_output(["git", "rev-parse", "HEAD"], cwd=ROOT, text=True).strip() if report else None
    version = package_identity(feed, report, commit)
    for mode in ("trim", "aot"):
        with tempfile.TemporaryDirectory(prefix=f"immutive-{mode}-") as temporary:
            work = Path(temporary)
            config = ET.Element("configuration")
            sources = ET.SubElement(config, "packageSources")
            ET.SubElement(sources, "clear")
            ET.SubElement(sources, "add", key="local", value=str(feed))
            ET.SubElement(sources, "add", key="nuget", value="https://api.nuget.org/v3/index.json")
            mapping = ET.SubElement(config, "packageSourceMapping")
            ET.SubElement(ET.SubElement(mapping, "packageSource", key="local"), "package", pattern=PACKAGE)
            ET.SubElement(ET.SubElement(mapping, "packageSource", key="nuget"), "package", pattern="*")
            ET.ElementTree(config).write(work / "nuget.config", encoding="utf-8", xml_declaration=True)
            project = work / "Consumer.csproj"
            prop = "<PublishAot>true</PublishAot>" if mode == "aot" else "<PublishTrimmed>true</PublishTrimmed>"
            project.write_text(
                '<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup>'
                '<TargetFramework>net10.0</TargetFramework><OutputType>Exe</OutputType>'
                '<ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable>'
                '<TreatWarningsAsErrors>true</TreatWarningsAsErrors>'
                '<ILLinkTreatWarningsAsErrors>true</ILLinkTreatWarningsAsErrors>'
                '<TrimmerSingleWarn>false</TrimmerSingleWarn>'
                f'<RuntimeIdentifier>{RID}</RuntimeIdentifier><SelfContained>true</SelfContained>'
                f'{prop}</PropertyGroup><ItemGroup>'
                f'<PackageReference Include="{PACKAGE}" Version="[{version}]" />'
                '</ItemGroup></Project>', encoding="utf-8")
            (work / "Program.cs").write_text(
                (ROOT / "examples/QuickStart/Program.cs").read_text(encoding="utf-8")
                + """
Recipes.Verify();
var deque = new ValueDeque<int>([2, 3]);
var extended = deque.AddFirst(1).AddLast(4);
if (!extended.SequenceEqual([1, 2, 3, 4]) || !deque.SequenceEqual([2, 3])
    || !extended.RemoveFirst().RemoveLast().Equals(deque))
    throw new InvalidOperationException("Deque contract failed.");
var groups = new ValueMultiMap<string, int>([new("A", 1)], StringComparer.OrdinalIgnoreCase);
var grouped = groups.Add("a", 2);
if (groups.PairCount != 1 || grouped.PairCount != 2
    || !grouped.TryGetValue("A", out var values) || !values.Contains(2)
    || !grouped.Remove("a", 2).Equals(groups))
    throw new InvalidOperationException("MultiMap contract failed.");
var queue = new ValuePriorityQueue<string, int>([("first", 1), ("late", 2)]);
var updated = queue.Enqueue("second", 1);
if (updated.Peek() != ("first", 1) || updated.Dequeue().Peek() != ("second", 1)
    || queue.Count != 2 || updated.Count != 3)
    throw new InvalidOperationException("PriorityQueue contract failed.");
Console.WriteLine("Specialized collection contracts passed.");
""", encoding="utf-8")
            (work / "Recipes.cs").write_bytes((ROOT / "examples/Recipes/Recipes.cs").read_bytes())
            run("dotnet", "restore", str(project), "--configfile", str(work / "nuget.config"),
                "--packages", str(work / "packages"), cwd=work)
            run("dotnet", "publish", str(project), "-c", "Release", "--no-restore",
                "-o", str(work / "published"), cwd=work)
            run(str(work / "published/Consumer"), cwd=work)
            print(f"{mode}: {version} / {RID} のpublishと実行に成功", flush=True)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("feed", type=Path)
    parser.add_argument("--candidate-report", type=Path)
    args = parser.parse_args()
    verify(args.feed.resolve(), args.candidate_report)
