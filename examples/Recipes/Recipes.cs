using Immutive.ValueCollections;

internal static class Recipes
{
    internal static void Verify()
    {
        SortedTraversal();
        BuilderTransfer();
        ExternalTransfer();
        FloatingPointTransfer();
        AnalysisWorkflow();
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

    // Fictional chromatography data, not actual laboratory measurements.
    // 実測値ではなく、架空のクロマトグラフィーデータを使用する。
    private sealed record Peak(string Id, decimal RetentionTime, decimal Area);
    private sealed record AnalysisMethod(string Name, IValueList<Peak> Peaks);

    private static void AnalysisWorkflow()
    {
        Peak[] initial = [new("A", 1.25m, 120m), new("B", 2.5m, 250m)];
        var before = new AnalysisMethod("Method 1", new ValueArray<Peak>(initial));
        var equivalent = new AnalysisMethod("Method 1", new ValueList<Peak>(initial));
        var cache = new Dictionary<AnalysisMethod, decimal> { [before] = 370m };
        Check(before.Equals(equivalent) && before.GetHashCode() == equivalent.GetHashCode()
            && cache.TryGetValue(equivalent, out var total) && total == 370m);

        var revisions = new ValueDictionaryBuilder<string, Peak>(
            ValueDictionaryStorage.Hash, StringComparer.OrdinalIgnoreCase);
        foreach (var peak in initial)
            revisions.Add(peak.Id, peak);
        var undo = revisions.Build();
        revisions["a"] = initial[0] with { Area = 135m };
        var edited = revisions.Build();
        revisions["B"] = initial[1] with { Area = 270m };
        var redo = revisions.MoveToImmutable();
        Check(undo["a"].Area == 120m && undo["b"].Area == 250m
            && edited["A"].Area == 135m && edited["B"].Area == 250m
            && redo["a"].Area == 135m && redo["b"].Area == 270m
            && revisions.Count == 0);
        Check(ReferenceEquals(undo.KeyComparer, redo.KeyComparer));

        // Transfer a newly allocated signal buffer; no writable alias survives.
        // 新規確保した信号バッファを移管し、書き込み可能な別参照を残さない。
        var signal = new double[4096];
        signal[0] = 1.5;
        signal[^1] = 2.5;
        var trace = ValueArray<double>.UnsafeMoveFrom(ref signal);
        Check(signal.Length == 0 && trace.Count == 4096
            && trace[0] == 1.5 && trace[4095] == 2.5);
        signal = [9.0];
        Check(trace[0] == 1.5 && cache[before] == 370m);
    }

    private static void Check(bool condition)
    {
        if (!condition) throw new InvalidOperationException("Value collection recipe failed.");
    }
}
