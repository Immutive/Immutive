"""Verify the packed analyzer in clean, offline SDK consumers (standard library only)."""

import argparse
import hashlib
import json
import os
from pathlib import Path
import re
import subprocess
import tempfile
import xml.etree.ElementTree as ET
from zipfile import ZipFile

ID = "Immutive.Immutability"
PRODUCT = Path(__file__).resolve().parents[1]
VERSION = ET.parse(PRODUCT / "Directory.Build.props").findtext("PropertyGroup/Version")
PACKAGE = f"{ID}.{VERSION}.nupkg"
SKILL = "skills/immutive-immutability/SKILL.md"
READMES = ("README.md", "README.ja.md")
DLL = f"analyzers/dotnet/cs/{ID}.Analyzers.dll"
REPOSITORY = "https://github.com/Immutive/Immutive"
PROJECT_URL = REPOSITORY + "/tree/main/products/Immutability"
SDKS = (("10.0.405", "net10.0"), ("11.0.101", "net11.0"))
MUTABLE, UNKNOWN = "IMM001", "IMM002"
HISTORY_OUTPUT = "13 13 7\n13 7\n"
MESSAGES = {
    MUTABLE: "contains mutable state",
    UNKNOWN: "contains state whose immutability is unknown",
}

# Rebuild the same isolated consumer with the two new declarations enabled.
DEFAULT_EXAMPLE = """using System.Collections.Immutable;
using Model = Immutive.Immutability.ModelContracts;

[assembly: Model.ByDefault]

sealed record Line(int[] Quantities);                     // IMM001
[Model.Mutable] sealed record Draft(int[] Quantities);     // skipped
sealed record History(Draft Editor);                      // IMM001
sealed record Snapshot(ImmutableArray<int> Quantities);   // OK
sealed record Saved(Snapshot Value);                      // OK
"""

# Remove Immutive's assembly opt-in again, retaining a user's own attributes.
# The alias and generic collection must not hide an explicitly mutable element.
QUALIFIED_MARKERS = """using System.Collections.Immutable;
using Immutive.Immutability;
using OldApp;
using Edit = Draft<int>;

[assembly: OldApp.ImmutableByDefault]
[assembly: AssumeImmutable(typeof(Draft<>))]

[OldApp.Mutable] sealed record UserDraft(int[] Items);
[global::Immutive.Immutability.ModelContracts.MutableAttribute] sealed record Draft<T>(T Value);
[Immutable] sealed record Archive(ImmutableArray<Edit> Values);
[Immutable] sealed record Clean(ImmutableArray<int> Values);
[Immutable] sealed record Preview(UserDraft Value);

namespace OldApp {
    sealed class MutableAttribute : System.Attribute {}
    sealed class ImmutableByDefaultAttribute : System.Attribute {}
}
"""

# One declaration per line so that both diagnostic name and source location are checked.
HEADER = """using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using Immutive.Immutability;
[assembly: AssumeImmutable(typeof(Version))]
[assembly: AssumeImmutable(typeof(KeyValuePair<,>))]
[assembly: AssumeImmutable(typeof(Other.Box<string>))]
[assembly: AssumeImmutable(typeof(List<>))]
[assembly: AssumeImmutable(typeof(byte[]))]
namespace Other {
    sealed class ImmutableAttribute : Attribute {}
    sealed class AssumeImmutableAttribute : Attribute {}
    sealed class Box<T> {}
    interface IImmutableList<T> {}
    sealed class List<T> {}
    sealed class ImmutableArray<T> {}
    sealed class Guid {}
}
enum Color { Blue }
class Parent {}
"""
CASES = {
    "Unmarked": (None, "sealed record Unmarked(int[] Items);"),
    "OtherMarker": (None, "[Other.Immutable] sealed record OtherMarker(int[] Items);"),
    "OptedIn": (MUTABLE, "[Immutable] sealed record OptedIn(int[] Items);"),
    "Empty": (None, "[Immutable] sealed class Empty {}"),
    "Scalars": (None, "[Immutable] sealed record Scalars(int Id, long N, double X, string Name, bool B, decimal Price, Color C);"),
    "MoreScalars": (None, "[Immutable] sealed record MoreScalars(sbyte A, byte B, short C, ushort D, uint E, ulong F, char G, float H);"),
    "Payload": (MUTABLE, "[Immutable] sealed record Payload(byte[] Data);"),
    "FrozenPayload": (None, "[Immutable] sealed record FrozenPayload(ImmutableArray<byte> Data);"),
    "Payloads": (MUTABLE, "[Immutable] sealed record Payloads(ImmutableArray<byte[]> Data);"),
    "PayloadViews": (UNKNOWN, "[Immutable] sealed record PayloadViews(ImmutableArray<IReadOnlyList<byte>> Data);"),
    "Dates": (None, "[Immutable] sealed record Dates(Guid Id, DateOnly D, TimeOnly T, DateTime U, DateTimeOffset V, TimeSpan S);"),
    "NullableCase": (None, "[Immutable] sealed record NullableCase(int? Id, DateOnly? D, Guid? Key);"),
    "QueueCase": (MUTABLE, "[Immutable] sealed record QueueCase(Queue<int> Items);"),
    "StackCase": (MUTABLE, "[Immutable] sealed record StackCase(Stack<int> Items);"),
    "ListCase": (MUTABLE, "[Immutable] sealed record ListCase(List<int> Items);"),
    "MapCase": (MUTABLE, "[Immutable] sealed record MapCase(Dictionary<string, int> Items);"),
    "SetCase": (MUTABLE, "[Immutable] sealed record SetCase(HashSet<int> Items);"),
    "View": (UNKNOWN, "[Immutable] sealed record View(IReadOnlyList<int> Items);"),
    "Snapshot": (None, "[Immutable] sealed record Snapshot(ImmutableArray<int> Items);"),
    "SafeArray": (None, "[Immutable] sealed record SafeArray(ImmutableArray<Scalars> Items);"),
    "SafeList": (None, "[Immutable] sealed record SafeList(ImmutableList<Dates> Items);"),
    "ArrayOfLists": (MUTABLE, "[Immutable] sealed record ArrayOfLists(ImmutableArray<List<int>> Items);"),
    "ListOfArrays": (MUTABLE, "[Immutable] sealed record ListOfArrays(ImmutableList<int[]> Items);"),
    "NestedView": (UNKNOWN, "[Immutable] sealed record NestedView(ImmutableList<ImmutableArray<View>> Items);"),
    "Transit": (MUTABLE, "[Immutable] sealed record Transit(ListCase Value);"),
    "ValueLike": (None, "sealed record ValueLike(int Id);"),
    "Unverified": (UNKNOWN, "[Immutable] sealed record Unverified(ValueLike Value);"),
    "Setter": (MUTABLE, "[Immutable] sealed class Setter { public int X { get; set; } }"),
    "Cache": (MUTABLE, "[Immutable] sealed class Cache { private int n; public int Next() => ++n; }"),
    "Signal": (MUTABLE, "[Immutable] sealed class Signal { public event Action? Changed; public void Notify() => Changed?.Invoke(); }"),
    "SignalOwner": (MUTABLE, "[Immutable] sealed record SignalOwner(Signal Value);"),
    "StaticSignal": (None, "[Immutable] sealed class StaticSignal { public static event Action? Changed; public static void Notify() => Changed?.Invoke(); }"),
    "CustomSignal": (None, "[Immutable] sealed class CustomSignal { public event Action Changed { add {} remove {} } }"),
    "PartialSignal": (None, "[Immutable] sealed partial class PartialSignal { public partial event Action Changed; public partial event Action Changed { add {} remove {} } }"),
    "PartialState": (MUTABLE, "[Immutable] sealed partial class PartialState { public int[] Items { get; } = []; }"),
    "Mixed": (MUTABLE, "[Immutable] sealed record Mixed(ValueLike Unverified, List<int> Items);"),
    "Point": (None, "[Immutable] readonly struct Point { public readonly int X; public Point(int x) => X = x; }"),
    "Alias": (MUTABLE, "[Immutable] readonly ref struct Alias { public readonly ref int Value; public Alias(ref int x) { Value = ref x; } }"),
    "Rebindable": (MUTABLE, "[Immutable] ref struct Rebindable { public ref readonly int Value; public Rebindable(ref int x) { Value = ref x; } }"),
    "ReadAlias": (UNKNOWN, "[Immutable] readonly ref struct ReadAlias { public readonly ref readonly int Value; public ReadAlias(ref int x) { Value = ref x; } }"),
    "Counter": (MUTABLE, "[Immutable] struct Counter { public int N; public Counter(int n) => N = n; }"),
    "Open": (UNKNOWN, "[Immutable] class Open {}"),
    "Derived": (UNKNOWN, "[Immutable] sealed class Derived : Parent {}"),
    "FakeGuid": (UNKNOWN, "[Immutable] sealed record FakeGuid(Other.Guid Id);"),
    "FakeArray": (UNKNOWN, "[Immutable] sealed record FakeArray(Other.ImmutableArray<int> Items);"),
    "FakeList": (UNKNOWN, "[Immutable] sealed record FakeList(Other.List<int> Items);"),
    "Generic": (UNKNOWN, "[Immutable] sealed record Generic<T>(T Value);"),
    "Link": (None, "[Immutable] sealed record Link(Link? Next, int Id);"),
    "Keyword": (MUTABLE, "[Immutable] sealed record Keyword(int[] @class);"),
    "BadLink": (MUTABLE, "[Immutable] sealed record BadLink(BadLink? Next, int[] Items);"),
    "PartId": (None, "[AssumeImmutable] sealed record PartId(string Text);"),
    "Catalog": (None, "[Immutable] sealed record Catalog(IImmutableList<PartId> Parts, Version Revision);"),
    "Entry": (None, "[Immutable] sealed record Entry(KeyValuePair<PartId, int> Pair);"),
    "BufferEntry": (MUTABLE, "[Immutable] sealed record BufferEntry(KeyValuePair<PartId, byte[]> Pair);"),
    "OpenCatalog": (UNKNOWN, "[Immutable] sealed record OpenCatalog(IReadOnlyList<PartId> Parts);"),
    "Draft": (MUTABLE, "[Immutable] sealed record Draft(ImmutableList<PartId>.Builder Parts);"),
    "ClosedMatch": (None, "[Immutable] sealed record ClosedMatch(Other.Box<string> Item);"),
    "ClosedMismatch": (UNKNOWN, "[Immutable] sealed record ClosedMismatch(Other.Box<int> Item);"),
    "InterfaceContract": (None, "[AssumeImmutable] interface InterfaceContract { int Id { get; } }"),
    "TrustedView": (None, "[Immutable] sealed record TrustedView(InterfaceContract Value);"),
    "Foreign": (None, "[Other.AssumeImmutable] sealed record Foreign(int Id);"),
    "ForeignOwner": (UNKNOWN, "[Immutable] sealed record ForeignOwner(Foreign Value);"),
    "Pretender": (UNKNOWN, "[Immutable] sealed record Pretender(Other.IImmutableList<int> Items);"),
    "Conflict": (MUTABLE, "[Immutable, AssumeImmutable] sealed record Conflict(byte[] Data);"),
    "ConflictOwner": (MUTABLE, "[Immutable] sealed record ConflictOwner(Conflict Value);"),
    "TrustedBox": (None, "[AssumeImmutable] sealed record TrustedBox<T>(T Item);"),
    "TrustedOwner": (MUTABLE, "[Immutable] sealed record TrustedOwner(TrustedBox<ImmutableList<int[]>> Value);"),
    "UnverifiedOwner": (UNKNOWN, "[Immutable] sealed record UnverifiedOwner(TrustedBox<Other.Guid> Value);"),
    "DictionaryKey": (MUTABLE, "[Immutable] sealed record DictionaryKey(IImmutableDictionary<byte[], int> Map);"),
    "DictionaryValue": (MUTABLE, "[Immutable] sealed record DictionaryValue(ImmutableDictionary<Other.Guid, byte[]> Map);"),
    "DictionaryUnknown": (UNKNOWN, "[Immutable] sealed record DictionaryUnknown(ImmutableSortedDictionary<int, Other.Guid> Map);"),
    "RecursiveMap": (MUTABLE, "[Immutable] sealed record RecursiveMap(IImmutableDictionary<int, RecursiveMap> Next, int[] State);"),
    # Paired consumer models: one change at the leaf must change every marked owner.
    "Team": (MUTABLE, "[Immutable] sealed record Team(double Load, double[] Capacity);"),
    "ResourceReport": (MUTABLE, "[Immutable] sealed record ResourceReport(string OfficeName, ImmutableArray<Team> Teams);"),
    "Batch": (MUTABLE, "[Immutable] sealed record Batch(ImmutableDictionary<string, ResourceReport> Results);"),
    "FrozenTeam": (None, "[Immutable] sealed record FrozenTeam(double Load, ImmutableArray<double> Capacity);"),
    "FrozenResult": (None, "[Immutable] sealed record FrozenResult(string OfficeName, ImmutableArray<FrozenTeam> Teams);"),
    "FrozenBatch": (None, "[Immutable] sealed record FrozenBatch(ImmutableDictionary<string, FrozenResult> Results);"),
    "StaffRoster": (UNKNOWN, "[Immutable] sealed record StaffRoster(IReadOnlyList<double> Availability);"),
    "ScheduleTemplate": (UNKNOWN, "[Immutable] sealed record ScheduleTemplate(StaffRoster Staff);"),
    "ReadmeDictionary": (MUTABLE, "[Immutable] sealed record ReadmeDictionary(IImmutableDictionary<int, byte[]> Map);"),
}
# Expected member paths and reasons are a consumer contract, independent of the traversal.
CAUSES = {
    "OptedIn": ".Items (array int[])",
    "Payload": ".Data (array byte[])",
    "Payloads": ".Data<T> (array byte[])",
    "PayloadViews": ".Data<T> (unverified type IReadOnlyList<byte>)",
    "QueueCase": ".Items (mutable collection Queue<int>)",
    "StackCase": ".Items (mutable collection Stack<int>)",
    "ListCase": ".Items (mutable collection List<int>)",
    "MapCase": ".Items (mutable collection Dictionary<string, int>)",
    "SetCase": ".Items (mutable collection HashSet<int>)",
    "View": ".Items (unverified type IReadOnlyList<int>)",
    "ArrayOfLists": ".Items<T> (mutable collection List<int>)",
    "ListOfArrays": ".Items<T> (array int[])",
    "NestedView": ".Items<T><T>.Items (unverified type IReadOnlyList<int>)",
    "Transit": ".Value.Items (mutable collection List<int>)",
    "Unverified": ".Value (unverified type ValueLike)",
    "Setter": ".X (settable property)",
    "Cache": ".n (writable field)",
    "Signal": ".Changed (field-like event)",
    "SignalOwner": ".Value.Changed (field-like event)",
    "PartialState": ".Items (array int[])",
    "Mixed": ".Items (mutable collection List<int>)",
    "Alias": ".Value (writable ref)",
    "Rebindable": ".Value (rebindable ref readonly)",
    "ReadAlias": ".Value (readonly reference)",
    "Counter": ".N (writable field)",
    "Open": " (unsealed class)",
    "Derived": " (non-object base class)",
    "FakeGuid": ".Id (unverified type Other.Guid)",
    "FakeArray": ".Items (unverified type Other.ImmutableArray<int>)",
    "FakeList": ".Items (unverified type Other.List<int>)",
    "Generic": ".Value (unbound type parameter T)",
    "Keyword": ".@class (array int[])",
    "BadLink": ".Items (array int[])",
    "BufferEntry": ".Pair<TValue> (array byte[])",
    "OpenCatalog": ".Parts (unverified type IReadOnlyList<PartId>)",
    "Draft": ".Parts (mutable collection ImmutableList<PartId>.Builder)",
    "ClosedMismatch": ".Item (unverified type Other.Box<int>)",
    "ForeignOwner": ".Value (unverified type Foreign)",
    "Pretender": ".Items (unverified type Other.IImmutableList<int>)",
    "Conflict": ".Data (array byte[])",
    "ConflictOwner": ".Value.Data (array byte[])",
    "TrustedOwner": ".Value<T><T> (array int[])",
    "UnverifiedOwner": ".Value<T> (unverified type Other.Guid)",
    "DictionaryKey": ".Map<TKey> (array byte[])",
    "DictionaryValue": ".Map<TValue> (array byte[])",
    "DictionaryUnknown": ".Map<TValue> (unverified type Other.Guid)",
    "RecursiveMap": ".State (array int[])",
    "ReadmeDictionary": ".Map<TValue> (array byte[])",
    "Team": ".Capacity (array double[])",
    "ResourceReport": ".Teams<T>.Capacity (array double[])",
    "Batch": ".Results<TValue>.Teams<T>.Capacity (array double[])",
    "StaffRoster": ".Availability (unverified type IReadOnlyList<double>)",
    "ScheduleTemplate": ".Staff.Availability (unverified type IReadOnlyList<double>)",
}
# The standalone package has no dependency on Immutive.ValueCollections.
# eng/packages.py additionally verifies both real packages in one consumer.
for collection in ("IImmutableList", "IImmutableSet", "IImmutableQueue", "IImmutableStack",
                   "ImmutableQueue", "ImmutableStack", "ImmutableHashSet", "ImmutableSortedSet",
                   "IImmutableDictionary", "ImmutableDictionary", "ImmutableSortedDictionary"):
    for suffix, argument, expected in (("Good", "int", None), ("Bad", "byte[]", MUTABLE),
                                       ("Unknown", "Other.Guid", UNKNOWN)):
        args = ("string, " if collection.endswith("Dictionary") else "") + argument
        name = collection + suffix
        if expected:
            param = "TValue" if collection.endswith("Dictionary") else "T"
            reason = "array byte[]" if expected == MUTABLE else "unverified type Other.Guid"
            CAUSES[name] = f".Items<{param}> ({reason})"
        CASES[name] = (expected, f"[Immutable] sealed record {name}({collection}<{args}> Items);")
# The diagnostic must not expand arbitrarily large types to a string.
for depth, display in ((63, "Other.Box<" * 63 + "int" + ">" * 63), (64, "(type name omitted)")):
    name = f"Large{depth}"
    argument = "Other.Box<" * depth + "int" + ">" * depth
    # The outer box is untrusted, so its type name budget is independent of the traversal limit.
    CASES[name] = (UNKNOWN, f"[Immutable] sealed record {name}({argument} Item);")
    CAUSES[name] = f".Item (unverified type {display})"
# Shared subgraphs would take exponential time if every incoming edge were expanded.
for n in range(26):
    child = f"Layer{n - 1}" if n else "int"
    CASES[f"Layer{n}"] = (None, f"[Immutable] sealed record Layer{n}({child} Left, {child} Right);")
SOURCE = HEADER + "".join(line + "\n" for _, line in CASES.values())
LINES = dict(enumerate(CASES, len(HEADER.splitlines()) + 1))
EXPECTED = {name: code for name, (code, _) in CASES.items()}


def check(condition, message):
    if not condition:
        raise ValueError(message)


def inspect_package(feed, commit):
    check(re.fullmatch("[0-9a-f]{40}(?:[0-9a-f]{24})?", commit), "Expected a full Git commit SHA")
    package = feed / PACKAGE
    check(list(feed.iterdir()) == [package] and package.is_file() and not package.is_symlink(),
          f"Feed must contain only {PACKAGE}")
    with ZipFile(package) as archive:
        names = archive.namelist()
        check(len(names) == len(set(n.casefold() for n in names)), "Duplicate package entries")
        spec = ID + ".nuspec"
        check(DLL in names and spec in names, "Missing analyzer or nuspec")
        for name in names:
            check(name in (DLL, spec, "_rels/.rels", "[Content_Types].xml", "LICENSE", "LICENSE.txt",
                           *READMES, SKILL, "icon.png")
                  or re.fullmatch(r"package/services/metadata/core-properties/(?:nuget|[a-fA-F0-9]+)\.psmdcp", name),
                  f"Unexpected asset {name}")
        check(archive.testzip() is None and archive.read(DLL).startswith(b"MZ"), "Invalid package or DLL")
        root = ET.fromstring(archive.read(spec))
        metadata, = root.findall("{*}metadata")
        for field, expected in (("id", ID), ("version", VERSION), ("projectUrl", PROJECT_URL),
                                ("license", "MIT"), ("readme", "README.md"), ("developmentDependency", "true")):
            value, = metadata.findall("{*}" + field)
            check(value.text == expected, f"Unexpected {field}")
        for name in (*READMES, SKILL, "LICENSE"):
            check(name in names and archive.read(name) == (PRODUCT / name).read_bytes(), f"Wrong {name}")
        repo, = metadata.findall("{*}repository")
        check(repo.get("url") == REPOSITORY and repo.get("commit") == commit, "Repository mismatch")
        check(not root.findall(".//{*}dependency"), "Analyzer must have no package dependencies")
    return hashlib.sha256(package.read_bytes()).hexdigest()


def counts(actual):
    return {
        "cases": len(EXPECTED),
        "expected": sum(bool(x) for x in EXPECTED.values()),
        "actual": sum(bool(x) for x in actual.values()),
        "false_positives": sum(not x and bool(actual[k]) for k, x in EXPECTED.items()),
        "false_negatives": sum(bool(x) and not actual[k] for k, x in EXPECTED.items()),
        "wrong_rule": sum(bool(x and actual[k] and actual[k] != x) for k, x in EXPECTED.items()),
    }


def expected_message(name, code):
    return f"{name} {MESSAGES[code]} at {name}{CAUSES[name]}"


def parse_sarif(report):
    # Console loggers can repeat warnings in the final build summary. Use compiler events.
    actual = dict.fromkeys(CASES)
    run, = report["runs"]
    for item in run["results"]:
        if item.get("level") in ("note", "none"):
            continue
        code = item["ruleId"]
        check(code in MESSAGES and item.get("level") == "warning", f"Unexpected diagnostic: {item}")
        loc, = item["locations"]
        location = loc["physicalLocation"]
        check(location["artifactLocation"]["uri"].split("/")[-1] == "Models.cs", str(item))
        region = location["region"]
        name = LINES.get(region["startLine"])
        check(name in CAUSES and item["message"]["text"] == expected_message(name, code), str(item))
        start = re.search(r"\b" + name + r"\b", CASES[name][1]).start() + 1
        check(region["startColumn"] == start and region["endColumn"] == start + len(name)
              and region["endLine"] == region["startLine"], f"Expected the identifier of {name}: {region}")
        check(actual[name] is None, f"Duplicate compiler event: {item}")
        actual[name] = code
    return actual


def readme_example(markdown):
    """Keep the advertised diagnostics tied to the compiled cases and their source order."""
    # Compare every fenced block, including commands, formulas and unlabelled output.
    fenced = re.findall(r"^ {0,3}(```+|~~~+)([^\n]*)\n(.*?)^ {0,3}\1[ \t]*$", markdown, re.M | re.S)
    check(len(fenced) * 2 == len(re.findall(r"^ {0,3}(?:```|~~~)", markdown, re.M)), "Unpaired README fence")
    blocks = [(lang, body) for _, lang, body in fenced]
    check([lang for lang, _ in blocks[:3]] == ["xml", "csharp", "sh"], "Missing README setup or build steps")
    check(f'<PackageReference Include="{ID}" Version="{VERSION}" PrivateAssets="all" />' in blocks[0][1],
          "README must reference this exact analyzer package")
    examples = [code for lang, code in blocks if lang == "csharp"]
    check(("text", HISTORY_OUTPUT) in blocks,
          "Missing or stale history example output")
    groups = (("OptedIn", "View", "Snapshot"), ("Catalog", "Entry", "BufferEntry", "OpenCatalog", "Draft"))
    check(len(examples) == 4 and examples[-1] == DEFAULT_EXAMPLE, "Missing or stale README example")
    models, program, trust, _ = examples
    for code, names in zip((models, trust), groups, strict=True):
        rows = [line.split("//") for line in code.splitlines() if line.startswith("[Immutable]")]
        actual = [(source.rstrip(), comment.strip()) for source, comment in rows]
        expected = [(CASES[name][1], CASES[name][0] or "OK") for name in names]
        check(actual == expected, "README must show the compiled declarations and their diagnostics")
    for declaration in (CASES["PartId"][1], "[assembly: AssumeImmutable(typeof(Version))]",
                        "[assembly: AssumeImmutable(typeof(KeyValuePair<,>))]"):
        check(declaration in trust.splitlines(), "Missing trust declaration in README")
    for name in ("OptedIn", "View"):
        check(expected_message(name, EXPECTED[name]) in markdown, f"Stale README diagnostic for {name}")
    return blocks, (models, program)


def check_readmes(english, japanese):
    blocks, history = readme_example(english)
    check(blocks == readme_example(japanese)[0], "English and Japanese README examples differ")
    for filename, guide in zip(READMES, (english, japanese), strict=True):
        path = f"products/Immutability/quality/{filename}"
        anchor = "v" + VERSION.replace(".", "")
        check(f"]({REPOSITORY}/blob/main/{path}#{anchor})" in guide, "Missing versioned quality link")
        headings = (PRODUCT / "quality" / filename).read_text(encoding="utf-8").splitlines()
        check(headings.count("## v" + VERSION) == 1, "Missing or duplicate version in quality report")
    return history


def self_tests():
    """Mutate synthetic packages and logs. Never change the supplied feed."""
    sha = "1" * 40
    xml = (f'<package><metadata><id>{ID}</id><version>{VERSION}</version>'
           f'<projectUrl>{PROJECT_URL}</projectUrl><license>MIT</license>'
           '<readme>README.md</readme><developmentDependency>true</developmentDependency>'
           f'<repository url="{REPOSITORY}" commit="{sha}"/></metadata></package>')
    rejected = 0

    def reject(fn):
        nonlocal rejected
        try:
            fn()
        except ValueError:
            rejected += 1
        else:
            raise AssertionError("Invalid fixture passed verification")

    with tempfile.TemporaryDirectory() as tmp:
        feed = Path(tmp)

        def fixture(spec=xml, dll=DLL, extra=None, omit=None):
            with ZipFile(feed / PACKAGE, "w") as archive:
                archive.writestr(ID + ".nuspec", spec)
                archive.writestr(dll, b"MZ")
                for name in (*READMES, SKILL, "LICENSE"):
                    if name != omit:
                        archive.write(PRODUCT / name, name)
                if extra:
                    archive.writestr(extra, b"MZ")
            inspect_package(feed, sha)

        fixture()
        reject(lambda: fixture(omit="README.ja.md"))
        fixture(extra="package/services/metadata/core-properties/nuget.psmdcp")
        reject(lambda: fixture(extra="package/services/metadata/core-properties/surprise.psmdcp"))
        reject(lambda: inspect_package(feed, "2" * 40))
        (feed / "extra.nupkg").touch()
        reject(fixture)
        (feed / "extra.nupkg").unlink()
        reject(lambda: fixture(xml.replace(ID, "Other")))
        reject(lambda: fixture(xml.replace(VERSION, "0.0.0-invalid")))
        reject(lambda: fixture(xml.replace(PROJECT_URL, REPOSITORY)))
        reject(lambda: fixture(xml.replace(REPOSITORY, "https://example.invalid")))
        reject(lambda: fixture(xml.replace("</metadata>", '<dependencies><dependency id="X"/></dependencies></metadata>')))
        reject(lambda: fixture(dll="other.dll"))
        reject(lambda: fixture(extra="lib/net10.0/runtime.dll"))
        reject(lambda: fixture(extra="analyzers/dotnet/cs/Unexpected.dll"))

    def event(row, name, code):
        start = re.search(r"\b" + name + r"\b", CASES[name][1]).start() + 1
        return {"level": "warning", "ruleId": code, "message": {"text": expected_message(name, code)},
                "locations": [{"physicalLocation": {"artifactLocation": {"uri": "Models.cs"},
                    "region": {"startLine": row, "endLine": row,
                               "startColumn": start, "endColumn": start + len(name)}}}]}

    def parse(items):
        return parse_sarif({"runs": [{"results": items}]})

    check(set(CAUSES) == {name for name, code in EXPECTED.items() if code}, "Missing or stale cause")
    sample = [event(row, name, EXPECTED[name]) for row, name in LINES.items() if EXPECTED[name]]
    check(parse(sample) == EXPECTED, "Compiler report parser failed")
    for fault in ("Batch.Results<TKey>.Teams<T>.Capacity (array double[])",
                  "Batch.Results<TValue>.Teams<T>.Capacity (writable field)", "Batch"):
        damaged = event(next(k for k, v in LINES.items() if v == "Batch"), "Batch", MUTABLE)
        damaged["message"]["text"] = f"Batch {MESSAGES[MUTABLE]} at {fault}"
        reject(lambda: parse([damaged]))
    reject(lambda: parse(sample + sample))
    reject(lambda: parse([{"level": "warning", "ruleId": "AD0001"}]))
    reject(lambda: parse([event(min(LINES), "OptedIn", MUTABLE)]))
    sample[0]["locations"][0]["physicalLocation"]["region"]["startColumn"] = 1
    reject(lambda: parse(sample))
    check(counts(parse([]))["false_negatives"] > 0, "Missing analyzer went undetected")
    guide = (PRODUCT / "README.md").read_text(encoding="utf-8")
    reject(lambda: readme_example(guide.replace("[assembly: Model.ByDefault]", "")))
    reject(lambda: readme_example(guide.replace("OptedIn.Items (array int[])", "OptedIn")))
    reject(lambda: readme_example(guide.replace("// IMM001", "// OK")))
    reject(lambda: readme_example(guide.replace(HISTORY_OUTPUT, "13 13 7\n13 13\n")))
    reject(lambda: readme_example(guide.replace("[assembly: AssumeImmutable(typeof(Version))]", "")))
    reject(lambda: readme_example(guide.replace("IImmutableList<PartId>", "IReadOnlyList<PartId>")))
    japanese = (PRODUCT / "README.ja.md").read_text(encoding="utf-8")
    anchor = "#v" + VERSION.replace(".", "")
    reject(lambda: check_readmes(guide, japanese.replace(anchor + ")", anchor + "-rc1)")))
    reject(lambda: check_readmes(guide, japanese.replace("```sh\n", "```sh\n# changed\n")))
    reject(lambda: check_readmes(guide, japanese + "\n```\nextra output\n```\n"))
    return rejected + 3


def consume(feed, sha256, sdk, tfm, *, verify_defaults=True, history=None):
    with tempfile.TemporaryDirectory() as tmp:
        root = Path(tmp)
        cache = root / "packages"
        env = dict(os.environ, DOTNET_CLI_HOME=tmp, NUGET_PACKAGES=str(cache),
                   NUGET_HTTP_CACHE_PATH=str(root / "http"), DOTNET_CLI_UI_LANGUAGE="en-US",
                   DOTNET_CLI_TELEMETRY_OPTOUT="1", DOTNET_NOLOGO="1", DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE="1")
        (root / "global.json").write_text(json.dumps({"sdk": {"version": sdk, "rollForward": "disable"}}))
        config = ET.Element("configuration")
        sources = ET.SubElement(config, "packageSources")
        ET.SubElement(sources, "clear")
        ET.SubElement(sources, "add", key="local", value=str(feed))
        ET.ElementTree(config).write(root / "NuGet.Config")
        # Generated declarations can precede the annotated declaration in the user's file.
        (root / "A.Generated.cs").write_text("// <auto-generated/>\nsealed partial class PartialState {}\n")
        (root / "Models.cs").write_text(SOURCE)
        (root / "Consumer.csproj").write_text(f"""<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>{tfm}</TargetFramework>
    <LangVersion>14.0</LangVersion>
    <Nullable>enable</Nullable>
    <NuGetAudit>false</NuGetAudit>
    <DisableImplicitNuGetFallbackFolder>true</DisableImplicitNuGetFallbackFolder>
    <UseSharedCompilation>false</UseSharedCompilation>
    <ErrorLog>$(MSBuildProjectDirectory)/compiler.sarif,version=2.1</ErrorLog>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="{ID}" Version="[{VERSION}]" PrivateAssets="all" />
  </ItemGroup>
</Project>""")

        def run(*args):
            proc = subprocess.run(["dotnet", *args], cwd=root, env=env, timeout=120, text=True,
                                  stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
            check(proc.returncode == 0, proc.stdout)
            return proc.stdout

        check(run("--version").strip() == sdk, f"Wrong SDK for {tfm}")
        restore = run("restore", "--configfile", "NuGet.Config", "--no-http-cache", "--source", str(feed),
                      "-tl:off", "-clp:NoSummary", "-v:minimal")
        check(not re.search(r"\b(?:warning|error)\b", restore, re.I), restore)
        cached = cache / ID.lower() / VERSION / PACKAGE.lower()
        check(hashlib.sha256(cached.read_bytes()).hexdigest() == sha256, "Restored package differs")
        run("build", "--no-restore", "-c", "Release", "-tl:off", "-v:minimal")
        actual = parse_sarif(json.loads((root / "compiler.sarif").read_text(encoding="utf-8-sig")))

        def rebuild(label, source, expected, *args):
            (root / "Models.cs").write_text(source)
            run("build", "--no-restore", "--no-incremental", "-c", "Release", "-tl:off", "-v:minimal", *args)
            build, = json.loads((root / "compiler.sarif").read_text(encoding="utf-8-sig"))["runs"]
            messages = sorted((item["level"], item["ruleId"], item["message"]["text"]) for item in build["results"]
                              if item.get("level") not in ("note", "none"))
            check(messages == expected, f"{label} on {tfm}: {messages}")

        if verify_defaults:
            rebuild("Assembly defaults", DEFAULT_EXAMPLE, [
                ("warning", MUTABLE, "History contains mutable state at History.Editor (declared mutable Draft)"),
                ("warning", MUTABLE, "Line contains mutable state at Line.Quantities (array int[])"),
            ])
            print(f"PASS immutable defaults on {tfm} (5 types, 2 warnings)")
            rebuild("Qualified attributes", QUALIFIED_MARKERS, [
                ("warning", MUTABLE, "Archive contains mutable state at Archive.Values<T> (declared mutable Draft<int>)"),
                ("warning", UNKNOWN, "Preview contains state whose immutability is unknown at Preview.Value (unverified type UserDraft)"),
            ])
            print(f"PASS qualified attributes on {tfm} (2 warnings)")
        if history:
            models, program = history
            (root / "Program.cs").write_text(program)
            rebuild("Input reuse", models, [
                ("warning", MUTABLE, expected_message("OptedIn", MUTABLE)),
                ("warning", MUTABLE, "ShallowRows contains mutable state at ShallowRows.Rows<T> (array int[])"),
                ("warning", UNKNOWN, expected_message("View", UNKNOWN)),
            ], "-p:OutputType=Exe")
            output = run(f"bin/Release/{tfm}/Consumer.dll")
            check(output == HISTORY_OUTPUT, f"Unexpected history on {tfm}: {output!r}")
            print(f"PASS input reuse on {tfm} (5 types, 3 warnings)")
        return dict(sdk=sdk, tfm=tfm, expected=EXPECTED, actual=actual, counts=counts(actual))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("feed", type=Path)
    parser.add_argument("commit")
    parser.add_argument("output", type=Path)
    args = parser.parse_args()
    check(args.feed.is_absolute(), "Expected absolute feed path")
    history = check_readmes(*((PRODUCT / name).read_text(encoding="utf-8") for name in READMES))
    tests = self_tests()
    digest = inspect_package(args.feed, args.commit)
    sdks = [consume(args.feed, digest, *target, history=history) for target in SDKS]
    totals = {key: sum(run["counts"][key] for run in sdks) for key in sdks[0]["counts"]}
    passed = all(run["expected"] == run["actual"] for run in sdks)
    result = dict(id=ID, version=VERSION, sha256=digest, repository=REPOSITORY, commit=args.commit,
                  self_tests=tests, sdks=sdks, totals=totals, passed=passed)
    args.output.parent.mkdir(parents=True, exist_ok=True)
    args.output.write_text(json.dumps(result, indent=2) + "\n")
    print(json.dumps(totals))
    check(passed, f"Unexpected diagnostics: {result}")


if __name__ == "__main__":
    main()
