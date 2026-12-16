"""Shared C# 7.3 ownership-transfer probes for actual package consumers."""

from pathlib import Path


OWNERSHIP_CHECKS = 12
SOURCE = r'''using System;
using System.Collections.Generic;
using System.Linq;
using Immutive.ValueCollections;

internal static class OwnershipConsumer
{
    internal static void Verify(Action<bool> check)
    {
        var policy = StringComparer.OrdinalIgnoreCase;
        string[] sourceArray = new[] { "A", "b" };
        var array = ValueArray<string>.UnsafeMoveFrom(ref sourceArray, policy);
        check(sourceArray.Length == 0 && array.SequenceEqual(new[] { "A", "b" }) &&
            object.ReferenceEquals(array.ElementComparer, policy));
        sourceArray = new[] { "replacement" };
        check(array.SetItem(0, "next")[0] == "next" && array[0] == "A");

        var sourceSet = new HashSet<string>(new[] { "A", "b" }, policy);
        var set = ValueHashSet<string>.UnsafeMoveFrom(ref sourceSet);
        check(sourceSet.Count == 0 && object.ReferenceEquals(sourceSet.Comparer, policy) &&
            object.ReferenceEquals(set.ElementComparer, policy));
        sourceSet.Add("fresh");
        check(set.Contains("a") && !set.Contains("fresh") &&
            set.Equals(new ValueSet<string>(new[] { "a", "B" }, policy)));

        var sourceMap = new Dictionary<string, string>(policy) { { "A", "one" } };
        var map = ValueHashDictionary<string, string>.UnsafeMoveFrom(ref sourceMap, policy);
        check(sourceMap.Count == 0 && object.ReferenceEquals(sourceMap.Comparer, policy) &&
            object.ReferenceEquals(map.KeyComparer, policy) && object.ReferenceEquals(map.ValueComparer, policy));
        sourceMap.Add("A", "later");
        check(map["a"] == "one" && map.Equals(new ValueDictionary<string, string>(
            new[] { new KeyValuePair<string, string>("a", "ONE") }, policy, policy)));

        var listBuilder = new ValueListBuilder<int>(new[] { 1, 2 }, ValueListStorage.Array);
        var oldList = listBuilder.Build();
        listBuilder[0] = 3;
        var movedList = listBuilder.MoveToImmutable();
        check(listBuilder.Count == 0 && movedList is ValueArray<int> && movedList.SequenceEqual(new[] { 3, 2 }));
        listBuilder.Add(4);
        check(oldList.SequenceEqual(new[] { 1, 2 }) && movedList.SequenceEqual(new[] { 3, 2 }) && listBuilder[0] == 4);

        var setBuilder = new ValueSetBuilder<string>(new[] { "A" }, ValueSetStorage.Hash, policy);
        var oldSet = setBuilder.Build();
        setBuilder.Add("b");
        var movedSet = setBuilder.MoveToImmutable();
        check(setBuilder.Count == 0 && movedSet is ValueHashSet<string> &&
            object.ReferenceEquals(movedSet.ElementComparer, policy));
        setBuilder.Add("fresh");
        check(oldSet.Count == 1 && movedSet.Count == 2 && movedSet.Contains("B") && !movedSet.Contains("fresh"));

        var mapBuilder = new ValueDictionaryBuilder<string, int>(
            new[] { new KeyValuePair<string, int>("A", 1) }, ValueDictionaryStorage.Hash, policy);
        var oldMap = mapBuilder.Build();
        mapBuilder["a"] = 2;
        var movedMap = mapBuilder.MoveToImmutable();
        check(mapBuilder.Count == 0 && movedMap is ValueHashDictionary<string, int> &&
            object.ReferenceEquals(movedMap.KeyComparer, policy));
        mapBuilder.Add("fresh", 3);
        check(oldMap["a"] == 1 && movedMap["A"] == 2 && !movedMap.ContainsKey("fresh"));
    }
}
'''


def write_ownership_cases(directory: Path) -> None:
    (directory / "OwnershipConsumer.cs").write_text(SOURCE, encoding="utf-8")
