using Immutive.ValueCollections;

internal static class Recipes
{
    internal static void Verify()
    {
        SortedTraversal();
        BuilderTransfer();
        ExternalTransfer();
        FloatingPointTransfer();
        Console.WriteLine("Immutive.ValueCollections recipes passed.");
    }

    private static void SortedTraversal()
    {
        // Sorted traversal shares the unordered dictionary equality domain.
        // ソート順に列挙する辞書も、順序なし辞書と等価比較できる。
        var policy = StringComparer.OrdinalIgnoreCase;
        IValueSortedDictionary<string, int> sorted = new ValueSortedArrayDictionary<string, int>(
            [new("B", 2), new("A", 1)], policy, policy);
        IValueDictionary<string, int> hash = sorted.ToValueHashDictionary();
        Check(sorted.Keys.SequenceEqual(["A", "B"]) && sorted.Equals(hash) &&
            hash.Equals(sorted) && sorted.GetHashCode() == hash.GetHashCode());
        IValueSortedDictionary<string, int> next = sorted.SetItem("C", 3);
        Check(sorted.Count == 2 && next.Count == 3 && ReferenceEquals(policy, next.OrderingComparer));
    }

    private static void BuilderTransfer()
    {
        // Build permits further edits; MoveToImmutable empties the builder.
        // Build後も編集できる。MoveToImmutableはBuilderを空にする。
        var builder = new ValueDictionaryBuilder<string, int>(
            ValueDictionaryStorage.Hash, StringComparer.OrdinalIgnoreCase);
        builder.Add("Peak", 1);
        var old = builder.Build();
        builder["peak"] = 2;
        var moved = builder.MoveToImmutable();
        builder.Add("new", 3);
        Check(old["peak"] == 1 && moved["PEAK"] == 2 &&
            moved.Count == 1 && builder.Count == 1 && !moved.ContainsKey("new"));
    }

    private static void ExternalTransfer()
    {
        // Transfer only exclusively owned storage; do not keep writable aliases.
        // 独占所有するストレージのみ移管し、変更可能な別参照を残さない。
        var source = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            ["A"] = 1
        };
        var snapshot = ValueHashDictionary<string, int>.UnsafeMoveFrom(ref source);
        source.Add("later", 2);
        Check(snapshot.Count == 1 && snapshot["a"] == 1 && !snapshot.ContainsKey("later"));
        Check(ReferenceEquals(snapshot.KeyComparer, source.Comparer));
    }

    private static void FloatingPointTransfer()
    {
        // Choose the NaN-compatible policy at initial construction.
        // NaNに対応する比較方針は最初の構築時に選ぶ。
        var policy = FloatingPointComparers.Double;
        var source = new HashSet<double>(policy) { double.NaN, 0d };
        var values = ValueHashSet<double>.UnsafeMoveFrom(ref source);
        Check(values.Contains(double.NaN) && values.Contains(-0d) &&
            source.Count == 0 && ReferenceEquals(policy, source.Comparer) &&
            ReferenceEquals(policy, values.ElementComparer));
    }

    private static void Check(bool condition)
    {
        if (!condition) throw new InvalidOperationException("Value collection recipe failed.");
    }
}
