"""Shared C# 7.3-compatible analyzer probes for actual package consumers."""

from __future__ import annotations

from pathlib import Path
import re


VALID_CASES = """using System;
using System.Collections;
using System.Collections.Generic;
using Immutive.ValueCollections;

internal readonly struct ExternalNumberCollection : IValueCollection<int>
{
    public ExternalNumberCollection(int item) { Item = item; }
    public int Item { get; }
    public int Count { get { return 1; } }
    public IEnumerator<int> GetEnumerator()
        => ((IEnumerable<int>)new[] { Item }).GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

internal static class AnalyzerValidCases
{
    internal static void ValidInitializers()
    {
        var values = new ValueList<int>(new[] { 1, 2 });
        values = values.SetItem(0, 3);
        _ = values.SetItem(0, 4);
        var nested = new List<ValueList<int>> { values.Add(5) };
        var built = new ValueListBuilder<int> { 1, 2 }.Build();
        if (values.Count != 2 || values[0] != 3 || values[1] != 2 ||
            nested[0].Count != 3 || nested[0][2] != 5 || built.Count != 2 || built[1] != 2)
            throw new InvalidOperationException("Initializer or immutable update lost an item.");
    }
    internal static void ValidUpdates(IValueList<int> value, ValueListBuilder<int> builder)
    {
        value = value.Add(1);
        _ = value.Add(2);
        builder.Add(1);
        _ = builder.Build();
        var snapshot = builder.Build();
        _ = snapshot.ToValueArray();
        var copyBuilder = snapshot.ToBuilder();
        copyBuilder.Add(2);
    }
    internal static bool ExplicitEquality(IValueList<int> left, IValueList<int> right)
        => object.Equals(left, right) || object.ReferenceEquals(left, right);
    internal static bool NullComparison(IValueList<int> value) => value == null;
    internal static bool ConcreteOperator(ValueArray<int> left, ValueArray<int> right) => left == right;
    internal static bool OrdinaryBoxing(int left, int right) => (object)left == (object)right;
    internal static bool TupleValueEquality((IValueList<int> Values, int Id) left,
                                           (IValueList<int> Values, int Id) right)
        => object.Equals(left, right);
    internal static bool TupleConcreteOperator((ValueArray<int> Values, int Id) left,
                                              (ValueArray<int> Values, int Id) right)
        => left == right;
    internal static bool ConstructedTupleNullComparison(IValueList<int> value)
        => new ValueTuple<IValueList<int>, int> { Item2 = 1 } == (value, 1);
    // C# 7.3 cannot annotate object?; boxing default(Nullable<T>) intentionally yields null.
#pragma warning disable CS8600
    internal static bool NullableNullComparison(ExternalNumberCollection? value)
        => (object)value == (object)default(ExternalNumberCollection?);
#pragma warning restore CS8600
    // Nullable numeric conversion preserves null before boxing. Keep C# 7.3 object syntax.
#pragma warning disable CS8600, CS8619
    internal static bool ConvertedNullableNullComparison(IValueList<int> value)
        => (object)value == (object)(long?)default(int?);
    internal static bool TupleConvertedNullableNullComparison((IValueList<int> Values, int Id) value)
        => ((object, int))value == ((object, int))((long?, int))default((int?, int));
#pragma warning restore CS8600, CS8619
}
"""

GROUP_CASES = """
internal static class AnalyzerGroupCases
{
    internal static void ValidGroups(int[] items, ValueLookupBuilder<int, int> lookup, ValueMultiSetBuilder<int> bag)
    {
        lookup.AddRange(0, items);
        bag.AddRange(items);
        _ = lookup.Build();
        _ = bag.Build();
        _ = items.ToValueLookup(x => x);
        _ = items.ToValueMultiSet();
        _ = items.SelectToValueArray(x => x);
        _ = ValueMultiSet.Create<int>(items);
        _ = items?.ToValueMultiSet()?.Add(1);
        items?.ToValueMultiSet()?.Add(1)?.Contains(1);
    }
}
"""

# Keep the weekly signed 1.0.2 check on its published diagnostic contract.
MISUSES_1_0_2 = {
    "IgnoredCreationBuilder.cs": """using Immutive.ValueCollections;
internal static class IgnoredCreationBuilder
{
    internal static void Create(ValueListBuilder<int> value) { value.Build(); }
}
""",
    "IgnoredCreationConversion.cs": """using Immutive.ValueCollections;
internal static class IgnoredCreationConversion
{
    internal static void Create(int[] value) { value.ToValueArray(); }
}
""",
    "IgnoredCreationToBuilder.cs": """using Immutive.ValueCollections;
internal static class IgnoredCreationToBuilder
{
    internal static void Create(IValueList<int> value) { value.ToBuilder(); }
}
""",
    "IgnoredCreationFactory.cs": """using Immutive.ValueCollections;
internal static class IgnoredCreationFactory
{
    internal static void Create(int[] value) { ValueCollectionFactories.CreateValueArray<int>(value); }
}
""",
    "IgnoredCreationConditional.cs": """using Immutive.ValueCollections;
internal static class IgnoredCreationConditional
{
    internal static void Create(ValueListBuilder<int> value) { value?.Build(); }
}
""",
    "IgnoredUpdateExtension.cs": """using Immutive.ValueCollections;
internal static class IgnoredUpdateExtension
{
    internal static void Update(IValueList<int> value) { value.Remove(1); }
}
""",
    "IgnoredUpdateConditional.cs": """using Immutive.ValueCollections;
internal static class IgnoredUpdateConditional
{
    internal static void Update(IValueList<int> value) { value?.Add(1); }
}
""",
    "IgnoredUpdate.cs": """using Immutive.ValueCollections;
internal static class IgnoredUpdate
{
    internal static void Update(IValueList<int> value) { value.Add(1); }
}
""",
    "InterfaceComparison.cs": """using Immutive.ValueCollections;
internal static class InterfaceComparison
{
    internal static bool Compare(IValueList<int> left, IValueList<int> right) => left == right;
}
""",
    "BoxedComparison.cs": """internal static class BoxedComparison
{
    internal static bool Compare(ExternalNumberCollection left, ExternalNumberCollection right)
        => (object)left == (object)right;
}
""",
    "TupleComparison.cs": """using Immutive.ValueCollections;
internal static class TupleComparison
{
    internal static bool Compare((IValueList<int> Values, int Id) left,
                                 (IValueList<int> Values, int Id) right)
        => left == right;
}
""",
    "NullableBoxingComparison.cs": """// C# 7.3-compatible boxing syntax; either boxed operand may be null.
#pragma warning disable CS8600
internal static class NullableBoxingComparison
{
    internal static bool Compare(ExternalNumberCollection? left, ExternalNumberCollection? right)
        => (object)left == (object)right;
}
#pragma warning restore CS8600
""",
    "TupleConversionComparison.cs": """using Immutive.ValueCollections;
internal static class TupleConversionComparison
{
    internal static bool Compare((IValueList<int> Values, int Id) left,
                                 (IValueList<int> Values, int Id) right)
        => ((object, int))left == ((object, int))right;
}
""",
}

MISUSES = {
    **MISUSES_1_0_2,
    "IgnoredCreationLookup.cs": """using Immutive.ValueCollections;
internal static class IgnoredCreationLookup
{
    internal static void Create(int[] items) { items.ToValueLookup(x => x); }
}
""",
    "IgnoredCreationMultiSet.cs": """using Immutive.ValueCollections;
internal static class IgnoredCreationMultiSet
{
    internal static void Create(int[] items) { items.ToValueMultiSet(); }
}
""",
    "IgnoredCreationProjection.cs": """using Immutive.ValueCollections;
internal static class IgnoredCreationProjection
{
    internal static void Create(int[] items) { items.SelectToValueArray(x => x); }
}
""",
    "IgnoredCreationMultiSetFactory.cs": """using Immutive.ValueCollections;
internal static class IgnoredCreationMultiSetFactory
{
    internal static void Create(int[] items) { ValueMultiSet.Create<int>(items); }
}
""",
    "IgnoredCreationLookupBuilder.cs": """using Immutive.ValueCollections;
internal static class IgnoredCreationLookupBuilder
{
    internal static void Create(ValueLookupBuilder<int, int> builder) { builder.Build(); }
}
""",
    "IgnoredCreationMultiSetBuilder.cs": """using Immutive.ValueCollections;
internal static class IgnoredCreationMultiSetBuilder
{
    internal static void Create(ValueMultiSetBuilder<int> builder) { builder.Build(); }
}
""",
    "IgnoredUpdateChained.cs": """using Immutive.ValueCollections;
internal static class IgnoredUpdateChained
{
    internal static void Update(ValueLookup<int, int>[] groups) { groups?[0]?.RemoveKey(1); }
}
""",
    "IgnoredCreationChained.cs": """using Immutive.ValueCollections;
internal static class IgnoredCreationChained
{
    internal static void Create(ValueMultiSetBuilder<int>[] builders) { builders?[0]?.Build(); }
}
""",
    "IgnoredUpdateInitializer.cs": """using Immutive.ValueCollections;
internal static class IgnoredUpdateInitializer
{
    internal static ValueList<int> Create() => new ValueList<int>(new[] { 1 }) { 2 };
}
""",
    "IgnoredUpdateMemberInitializer.cs": """using Immutive.ValueCollections;
internal sealed class IgnoredUpdateMemberInitializer
{
    internal IValueList<int> Items { get; } = ValueList<int>.Empty;
    internal static IgnoredUpdateMemberInitializer Create() => new IgnoredUpdateMemberInitializer { Items = { 2 } };
}
""",
}


def write_valid_cases(work: Path, *, version: str | None = None) -> None:
    cases = VALID_CASES if version == "1.0.2" else VALID_CASES + GROUP_CASES
    (work / "AnalyzerValidCases.cs").write_text(cases, encoding="utf-8")
    (work / ".editorconfig").write_text("root = true\n", encoding="utf-8")


def write_misuses(work: Path, *, version: str | None = None) -> set[str]:
    cases = MISUSES_1_0_2 if version == "1.0.2" else MISUSES
    for name, source in cases.items():
        (work / name).write_text(source, encoding="utf-8")
    return set(cases)


def verify_rejected_misuses(output: str, returncode: int, expected_files: set[str]) -> None:
    """Require exactly the expected diagnostic in every probe and no unrelated errors."""
    expected = {(name, "VC003" if name.startswith("IgnoredCreation") else "VC002" if name.startswith("IgnoredUpdate") else "VC001") for name in expected_files}
    errors = set(re.findall(r"\berror ([A-Z]+\d+)\b", output))
    locations = {
        (location.strip().replace("\\", "/").rsplit("/", 1)[-1], rule)
        for location, rule in re.findall(r"(?m)^(.+?)\(\d+,\d+\):\s*error (VC00[123])\b", output)
    }
    if returncode == 0 or errors != {rule for _, rule in expected} or locations != expected:
        raise ValueError(
            "Packed analyzer must reject every misuse with its expected diagnostic only; "
            f"exit={returncode}, errors={sorted(errors)}, "
            f"files={sorted(locations)}, expected={sorted(expected)}."
        )
