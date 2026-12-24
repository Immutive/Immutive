using Sorted = ValueSortedSequence<int>;

// A. 要素型で非負を保証する。default で得られる 0 も有効。
internal readonly record struct NonNegativeInt : IComparable<NonNegativeInt>
{
    public int Value { get; }

    public NonNegativeInt(int value)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(value);
        Value = value;
    }

    public int CompareTo(NonNegativeInt other) => Value.CompareTo(other.Value);
}

// B. 既存の整列済み int 列を検査し、同じスナップショットに保証を結び付ける。
// この実験で使う比較器は安定した全順序を与える。任意の外部実装は信頼しない。
internal sealed class NonNegativeValues
{
    public Sorted Values { get; }
    private NonNegativeValues(Sorted sorted) => Values = sorted;

    public static NonNegativeValues Check(Sorted sorted)
    {
        bool natural = ReferenceEquals(sorted.OrderingComparer, Comparer<int>.Default);
        if (sorted.Count > 0 && (natural ? sorted[0] < 0 : sorted.Any(i => i < 0)))
            throw new ArgumentOutOfRangeException(nameof(sorted));
        return new(sorted);
    }

    public NonNegativeValues Slice(int start, int count) => new(Values.Slice(start, count));

    public NonNegativeValues SetItem(int index, int value)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(value);
        return new(Values.SetItem(index, value));
    }
}

internal static class Composition
{
    private static int tests;
    private static readonly int[] Candidates = [-1, 0, 1, 2];

    static void Assert(bool valid, [System.Runtime.CompilerServices.CallerArgumentExpression("valid")] string? expr = null)
    {
        if (!valid) throw new InvalidOperationException(expr);
        tests++;
    }

    static bool Accept(Action attempt)
    {
        try { attempt(); return true; }
        catch (ArgumentException) { return false; }
    }

    static bool Expected(int[] input, IComparer<int> order)
        => input.SequenceEqual(input.Order(order)) && input.All(value => value >= 0);

    static void CheckInput(int[] input, IComparer<int> order)
    {
        bool expected = Expected(input, order);
        var elementOrder = Comparer<NonNegativeInt>.Create((x, y) => order.Compare(x.Value, y.Value));
        bool element = Accept(() => ValueSortedSequence<NonNegativeInt>.FromSorted(
            input.Select(v => new NonNegativeInt(v)), elementOrder));
        bool snapshot = Accept(() => NonNegativeValues.Check(Sorted.FromSorted(input, order)));
        Assert(element == expected && snapshot == expected);
        if (!snapshot) return;

        var check = NonNegativeValues.Check(Sorted.FromSorted(input, order));
        for (int start = 0; start <= input.Length; start++)
        {
            for (int length = 0; length <= input.Length - start; length++)
            {
                var slice = check.Slice(start, length);
                Assert(slice.Values.SequenceEqual(input.Skip(start).Take(length))
                    && ReferenceEquals(slice.Values.OrderingComparer, order));
            }
        }
        for (int i = 0; i < input.Length; i++)
        {
            foreach (int value in Candidates)
            {
                var copy = (int[])input.Clone();
                copy[i] = value;
                NonNegativeValues? updated = null;
                bool allowed = Accept(() => updated = check.SetItem(i, value));
                Assert(allowed == Expected(copy, order) && check.Values.SequenceEqual(input));
                if (allowed) Assert(updated!.Values.SequenceEqual(copy)
                    && ReferenceEquals(updated.Values.OrderingComparer, order));
            }
        }
    }

    private static void CheckThresholds(int[] source)
    {
        static bool Valid(int[] a) => a.All(x => x >= 0) && a.SequenceEqual(a.Distinct().Order());
        var input = (int[])source.Clone();
        bool expected = Valid(source);
        Assert(Accept(() => Thresholds.From(Sorted.FromSorted(input))) == expected);
        Assert(Accept(() => Thresholds.FromInput(input)) == expected);
        foreach (var build in ThresholdBench.Baselines)
            Assert(Accept(() => build(input)) == expected);
        if (!expected) return;

        var snapshot = Thresholds.From(Sorted.FromSorted(input));
        var limits = Thresholds.FromInput(input);
        var others = ThresholdBench.Baselines.Select(build => build(input)).ToArray();
        Array.Fill(input, -1);
        Assert(limits.Values.SequenceEqual(source) && snapshot.Values.SequenceEqual(source));
        foreach (int key in source.Concat([int.MinValue, -1, 0, 1, 2, 4, int.MaxValue]))
        {
            int index = source.Count(x => x < key);
            Assert(limits.Values.LowerBound(key) == index && snapshot.Values.LowerBound(key) == index
                && others.All(a => a.LowerBound(key) == index));
        }

        for (int i = 0; i < source.Length; i++)
        foreach (int value in Candidates.Concat([int.MaxValue]))
        {
            var copy = (int[])source.Clone();
            copy[i] = value;
            Thresholds? updated = null;
            Assert(Accept(() => updated = limits.SetItem(i, value)) == Valid(copy));
            Assert(limits.Values.SequenceEqual(source) && snapshot.Values.SequenceEqual(source));
            if (updated is not null)
                Assert(updated.Values.SequenceEqual(copy) && updated.Values.LowerBound(value) == i);
        }
    }

    public static void Run()
    {
        var ascending = Comparer<int>.Default;
        var descending = Comparer<int>.Create((a, b) => b.CompareTo(a));
        var magnitude = Comparer<int>.Create((a, b) =>
        {
            int c = Math.Abs((long)a).CompareTo(Math.Abs((long)b));
            return c == 0 ? a.CompareTo(b) : c;
        });

        // 絶対値順では両端が非負でも途中に負数が入り得る。
        var example = Sorted.FromSorted([0, -1, 2], magnitude);
        Assert(!Accept(() => Thresholds.From(Sorted.FromSorted([1, 2], magnitude))));
        Assert(example[0] >= 0 && example[2] >= 0 && !Accept(() => NonNegativeValues.Check(example)));

        // 同じ位置更新が保存する性質と失う性質。
        var steps = ValueSortedSequence.Progression(0, 2, 3);
        Assert(steps.SetItem(0, -1).SequenceEqual(new[] { -1, 2, 4 }));
        var amounts = NonNegativeValues.Check(steps);
        Assert(!Accept(() => amounts.SetItem(0, -1)) && !Accept(() => amounts.SetItem(1, 5)));
        Assert(amounts.SetItem(1, 3).Values.SequenceEqual(new[] { 0, 3, 4 }));

        // 既知の昇順なら、生成列のすべての要素を列挙する必要はない。
        var huge = NonNegativeValues.Check(ValueSortedSequence.Progression(0, 1, int.MaxValue));
        Assert(huge.Values.Count == int.MaxValue && huge.Values[int.MaxValue - 1] == int.MaxValue - 1);

        var limits = Thresholds.FromInput([0, 2, 4]);
        var changed = limits.SetItem(1, 3);
        Assert(limits.Values.LowerBound(3) == 2 && changed.Values.LowerBound(3) == 1);
        Assert(!Accept(() => limits.SetItem(1, 4)) && !Accept(() => limits.SetItem(0, -1)));

        CheckThresholds([0, 1, int.MaxValue]);
        CheckThresholds([0, int.MaxValue]);
        CheckThresholds([0, int.MaxValue, -2]); // 32 ビットの差分なら一定に見える
        CheckThresholds([0, 1, 2, int.MaxValue]);
        CheckThresholds([0, 1, int.MinValue + 1, 3]);
        CheckThresholds([1, 3, 5, 8]); // 最後の 1 項だけで等間隔性を失う
        CheckThresholds([0, 2, 3, 6]); // 両端から推測すると中央の違いを見落とす
        CheckThresholds([0, 2, 4, 4]);
        CheckThresholds([0, 4, 2, 6]);
        CheckThresholds([int.MinValue, 0, int.MaxValue]);
        int combinations = 0;
        foreach (var order in new[] { ascending, descending, magnitude })
        {
            for (int n = 0, size = 1; n <= 4; n++, size *= 4)
            {
                for (int code = 0; code < size; code++)
                {
                    int[] input = Enumerable.Range(0, n).Select(k => Candidates[(code >> (k * 2)) & 3]).ToArray();
                    CheckInput(input, order);
                    if (order == ascending) CheckThresholds(input);
                    combinations++;
                }
            }
        }
        Console.WriteLine($"Composition: {combinations} inputs, {tests} checks");
#if MISUSE
        var list = ValueSortedSequence<NonNegativeInt>.FromSorted([new(0), new(2), new(4)]);
        list.SetItem(0, -1); // CS1503
        NonNegativeValues unvalidated = amounts.Values.SetItem(0, -1); // CS0029
#endif
    }
}
