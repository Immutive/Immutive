"""Shared C# 7.3 floating-point comparer probes for actual package consumers."""

from pathlib import Path


FLOATING_POINT_CHECKS = 8
SOURCE = r'''using System;
using System.Collections.Generic;
using Immutive.ValueCollections;

internal static class FloatingPointConsumer
{
    internal static void Verify(Action<bool> check)
    {
        double doubleA = BitConverter.Int64BitsToDouble(0x7ff8000000000001L);
        double doubleB = BitConverter.Int64BitsToDouble(0x7ff8000000000002L);
        var doubles = FloatingPointComparers.Double;
        check(doubles.Equals(doubleA, doubleB) &&
            doubles.GetHashCode(doubleA) == doubles.GetHashCode(doubleB) &&
            doubles.Equals(0d, -0d) && doubles.GetHashCode(0d) == doubles.GetHashCode(-0d));
        var doubleSource = new HashSet<double>(doubles) { doubleA };
        var doubleSet = ValueHashSet<double>.UnsafeMoveFrom(ref doubleSource);
        IValueSet<double> doublePeer = new ValueSet<double>(new[] { doubleB }, doubles);
        check(doubleSource.Count == 0 && object.ReferenceEquals(doubleSet.ElementComparer, doubles) &&
            object.ReferenceEquals(doubleSource.Comparer, doubles) && doubleSet.Contains(doubleB) &&
            doubleSet.Equals(doublePeer) && doubleSet.GetHashCode() == doublePeer.GetHashCode());

        float singleA = BitConverter.ToSingle(BitConverter.GetBytes(0x7fc00001), 0);
        float singleB = BitConverter.ToSingle(BitConverter.GetBytes(0x7fc00002), 0);
        var singles = FloatingPointComparers.Single;
        check(singles.Equals(singleA, singleB) &&
            singles.GetHashCode(singleA) == singles.GetHashCode(singleB) &&
            singles.Equals(0f, -0f) && singles.GetHashCode(0f) == singles.GetHashCode(-0f));
        var singleSource = new Dictionary<float, float>(singles) { { singleA, singleA } };
        var singleMap = ValueHashDictionary<float, float>.UnsafeMoveFrom(ref singleSource, singles);
        IValueDictionary<float, float> singlePeer = new ValueDictionary<float, float>(
            new[] { new KeyValuePair<float, float>(singleB, singleB) }, singles, singles);
        check(singleSource.Count == 0 && object.ReferenceEquals(singleSource.Comparer, singles) &&
            object.ReferenceEquals(singleMap.KeyComparer, singles) &&
            object.ReferenceEquals(singleMap.ValueComparer, singles) && singleMap.ContainsKey(singleB) &&
            singleMap.Equals(singlePeer) && singleMap.GetHashCode() == singlePeer.GetHashCode());

        var nullableDoubles = FloatingPointComparers.NullableDouble;
        check(nullableDoubles.Equals(null, null) && !nullableDoubles.Equals(null, doubleA) &&
            nullableDoubles.Equals(doubleA, doubleB) &&
            nullableDoubles.GetHashCode(doubleA) == nullableDoubles.GetHashCode(doubleB));
        var doubleArray = new double?[] { null, doubleA, 0d }.ToValueArray(nullableDoubles);
        IValueList<double?> doubleList = new ValueList<double?>(new double?[] { null, doubleB, -0d }, nullableDoubles);
        check(object.ReferenceEquals(doubleArray.ElementComparer, nullableDoubles) &&
            doubleArray.Equals(doubleList) && doubleArray.GetHashCode() == doubleList.GetHashCode());

        var nullableSingles = FloatingPointComparers.NullableSingle;
        check(nullableSingles.Equals(null, null) && !nullableSingles.Equals(singleA, null) &&
            nullableSingles.Equals(singleA, singleB) &&
            nullableSingles.GetHashCode(singleA) == nullableSingles.GetHashCode(singleB));
        float?[] nullableSource = new float?[] { singleA, null, -0f };
        var singleArray = ValueArray<float?>.UnsafeMoveFrom(ref nullableSource, nullableSingles);
        IValueList<float?> singleList = new ValueList<float?>(new float?[] { singleB, null, 0f }, nullableSingles);
        check(nullableSource.Length == 0 && object.ReferenceEquals(singleArray.ElementComparer, nullableSingles) &&
            singleArray.Equals(singleList) && singleArray.GetHashCode() == singleList.GetHashCode());
    }
}
'''


def write_floating_point_cases(directory: Path) -> None:
    (directory / "FloatingPointConsumer.cs").write_text(SOURCE, encoding="utf-8")
