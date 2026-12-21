"""公開版または検証済み候補の実パッケージでLinux/Windows x64のtrim/AOTを試験する。"""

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
RIDS = ("linux-x64", "win-x64")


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


def verify(feed: Path, report: Path | None = None, rid: str = "linux-x64"):
    commit = subprocess.check_output(["git", "rev-parse", "HEAD"], cwd=ROOT, text=True).strip() if report else None
    version = package_identity(feed, report, commit)
    for mode in ("trim", "aot"):
        with tempfile.TemporaryDirectory(prefix=f"immutive-{mode}-") as temporary:
            work = Path(temporary)
            (work / "global.json").write_bytes((ROOT / "global.json").read_bytes())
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
                f'<RuntimeIdentifier>{rid}</RuntimeIdentifier><SelfContained>true</SelfContained>'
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
var policy = StringComparer.OrdinalIgnoreCase;
IValueSet<string> persistentSet = new ValueSet<string>(["A", "b"], policy);
IValueSet<string> frozenSet = new ValueFrozenSet<string>(["B", "a"], policy);
IValueSet<string> sortedSet = new ValueSortedSet<string>(["b", "A"], policy, policy);
IValueSet<string> hashSet = new ValueHashSet<string>(["a", "B"], policy);
if (!persistentSet.Equals(frozenSet) || !sortedSet.Equals(hashSet)
    || persistentSet.GetHashCode() != frozenSet.GetHashCode()
    || !frozenSet.Add("C").Contains("c") || frozenSet.Count != 2)
    throw new InvalidOperationException("Set storage contract failed.");
KeyValuePair<string, int>[] pairs = [new("B", 2), new("A", 1)];
IValueDictionary<string, int> persistentMap = new ValueDictionary<string, int>(pairs, policy);
IValueDictionary<string, int> frozenMap = new ValueFrozenDictionary<string, int>(pairs, policy);
IValueDictionary<string, int> treeMap = new ValueSortedDictionary<string, int>(pairs, policy, policy);
var orderedMap = new ValueOrderedDictionary<string, int>(pairs, policy);
if (!persistentMap.Equals(frozenMap) || !treeMap.Equals(persistentMap)
    || persistentMap.GetHashCode() != frozenMap.GetHashCode()
    || frozenMap.SetItem("a", 3)["A"] != 3 || frozenMap["A"] != 1
    || !orderedMap.Keys.SequenceEqual(["B", "A"]))
    throw new InvalidOperationException("Dictionary storage contract failed.");
var stack = new ValueStack<int>([1, 2]);
var fifo = new ValueQueue<int>([1, 2]);
if (stack.Push(3).Peek() != 3 || stack.Count != 2 ||
    fifo.Enqueue(3).Dequeue().Peek() != 2 || fifo.Count != 2)
    throw new InvalidOperationException("Stack/queue contract failed.");
Console.WriteLine("All storage family representatives passed.");
""", encoding="utf-8")
            (work / "Recipes.cs").write_bytes((ROOT / "examples/Recipes/Recipes.cs").read_bytes())
            run("dotnet", "restore", str(project), "--configfile", str(work / "nuget.config"),
                "--packages", str(work / "packages"), cwd=work)
            run("dotnet", "publish", str(project), "-c", "Release", "--no-restore",
                "-o", str(work / "published"), cwd=work)
            executable = "Consumer.exe" if rid == "win-x64" else "Consumer"
            run(str(work / "published" / executable), cwd=work)
            print(f"{mode}: {version} / {rid} のpublishと実行に成功", flush=True)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("feed", type=Path)
    parser.add_argument("--candidate-report", type=Path)
    parser.add_argument("--rid", choices=RIDS, default="linux-x64")
    args = parser.parse_args()
    verify(args.feed.resolve(), args.candidate_report, args.rid)
