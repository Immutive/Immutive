using Immutive.ValueCollections;

internal static class Recipes
{
    internal static void Verify()
    {
        SortedTraversal();
        BuilderTransfer();
        ExternalTransfer();
        FloatingPointTransfer();
        SnapshotWorkflow();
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
        builder.Add("Item", 1);
        var old = builder.Build();
        builder["item"] = 2;
        var moved = builder.MoveToImmutable();
        builder.Add("new", 3);
        Check(old["item"] == 1 && moved["ITEM"] == 2 &&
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

    // Synthetic records for snapshot equality, caching and revisions.
    // スナップショットの等価性、キャッシュ、編集履歴を確認する架空レコード。
    private sealed record Item(string Id, decimal UnitPrice, decimal Amount);
    private sealed record Catalog(string Name, IValueList<Item> Items);

    private static void SnapshotWorkflow()
    {
        Item[] initial = [new("A", 1.25m, 120m), new("B", 2.5m, 250m)];
        var before = new Catalog("Catalog 1", new ValueArray<Item>(initial));
        var equivalent = new Catalog("Catalog 1", new ValueList<Item>(initial));
        var cache = new Dictionary<Catalog, decimal> { [before] = 370m };
        Check(before.Equals(equivalent) && before.GetHashCode() == equivalent.GetHashCode()
            && cache.TryGetValue(equivalent, out var total) && total == 370m);

        var revisions = new ValueDictionaryBuilder<string, Item>(
            ValueDictionaryStorage.Hash, StringComparer.OrdinalIgnoreCase);
        foreach (var item in initial)
            revisions.Add(item.Id, item);
        var undo = revisions.Build();
        revisions["a"] = initial[0] with { Amount = 135m };
        var edited = revisions.Build();
        revisions["B"] = initial[1] with { Amount = 270m };
        var redo = revisions.MoveToImmutable();
        Check(undo["a"].Amount == 120m && undo["b"].Amount == 250m
            && edited["A"].Amount == 135m && edited["B"].Amount == 250m
            && redo["a"].Amount == 135m && redo["b"].Amount == 270m
            && revisions.Count == 0);
        Check(ReferenceEquals(undo.KeyComparer, redo.KeyComparer));

        // Transfer a newly allocated array buffer; no writable alias survives.
        // 新規確保した配列バッファを移管し、書き込み可能な別参照を残さない。
        var buffer = new double[4096];
        buffer[0] = 1.5;
        buffer[^1] = 2.5;
        var snapshot = ValueArray<double>.UnsafeMoveFrom(ref buffer);
        Check(buffer.Length == 0 && snapshot.Count == 4096
            && snapshot[0] == 1.5 && snapshot[4095] == 2.5);
        buffer = [9.0];
        Check(snapshot[0] == 1.5 && cache[before] == 370m);
    }

    private static void Check(bool condition)
    {
        if (!condition) throw new InvalidOperationException("Value collection recipe failed.");
    }
}
