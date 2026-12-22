using System.Runtime.CompilerServices;
using Immutive.StructuralView.Engine;

internal static class DeferredStorage
{
    private const int Page = 64;
    private const int Block = Page * 256;
    private const int DirectLimit = 16 * Block;

    internal static void Check()
    {
        var empty = new DeferredInspectionList<int>(0, i => i);
        Require(empty.Count == 0 && !empty.HoldsFactory);
        Throws<IndexOutOfRangeException>(() => _ = empty[0]);
        DistantIndices();
        foreach (bool fail in new[] { false, true })
        {
            Single(fail);
            Nested(fail);
        }
        foreach (int length in new[] { 2, 63, 64, 65, 129 }) CompleteFromInside(length);
        foreach (int length in new[] { 65, 129, DirectLimit - 1, DirectLimit, DirectLimit + 1, DirectLimit + Block + 65 })
            Concurrent(length);
    }

    private static void DistantIndices()
    {
        var calls = new List<int>();
        var list = new DeferredInspectionList<int>(int.MaxValue, i => { calls.Add(i); return i; });
        int[] positions = [int.MaxValue - 1, Block, 0, DirectLimit, Block - 1, 2 * Block - 1, int.MaxValue - 2];
        foreach (int i in positions.Concat(positions.Reverse())) Require(list[i] == i);
        Throws<IndexOutOfRangeException>(() => _ = list[-1]);
        Throws<IndexOutOfRangeException>(() => _ = list[int.MaxValue]);
        Require(calls.SequenceEqual(positions) && list.HoldsFactory);
    }

    private static void Single(bool fail)
    {
        int calls = 0;
        var error = new FormatException();
        DeferredInspectionList<int?>? list = null;
        list = new(1, i =>
        {
            Interlocked.Increment(ref calls);
            Throws<InvalidOperationException>(() => _ = list![i]);
            return fail ? throw error : null;
        });
        Throws<IndexOutOfRangeException>(() => _ = list[-1]);
        Throws<IndexOutOfRangeException>(() => _ = list[1]);
        Require(list.HoldsFactory);
        Parallel.For(0, 32, reader =>
        {
            if (fail) Require(ReferenceEquals(error, Throws<FormatException>(() => _ = list[0])));
            else Require(list[0] is null);
        });
        Require(calls == 1 && !list.HoldsFactory);
    }

    private static void Nested(bool fail)
    {
        int calls = 0;
        var outer = new ArgumentException();
        var inner = new FormatException();
        DeferredInspectionList<int>? list = null;
        list = new(Page, i =>
        {
            calls++;
            if (i == 32) throw inner;
            if (i != 31) return i;
            Require(list![63] == 63);
            Require(ReferenceEquals(inner, Throws<FormatException>(() => _ = list[32])));
            Throws<InvalidOperationException>(() => _ = list[31]);
            return fail ? throw outer : i;
        });

        for (int pass = 0; pass < 2; pass++)
        {
            if (fail) Require(ReferenceEquals(outer, Throws<ArgumentException>(() => _ = list[31])));
            else Require(list[31] == 31);
            Require(list[63] == 63 && ReferenceEquals(inner, Throws<FormatException>(() => _ = list[32])));
        }
        Require(calls == 3 && list.HoldsFactory);
    }

    private static void CompleteFromInside(int length)
    {
        var calls = new int[length];
        var error = new FormatException();
        DeferredInspectionList<int>? list = null;
        list = new(length, i =>
        {
            calls[i]++;
            if (i != 0) return i;
            for (int j = length - 1; j > 0; j--) Require(list![j] == j);
            Require(list!.HoldsFactory);
            throw error;
        });
        Require(ReferenceEquals(error, Throws<FormatException>(() => _ = list[0])));
        Require(!list.HoldsFactory);
        Require(ReferenceEquals(error, Throws<FormatException>(() => _ = list[0])));
        Require(calls.All(n => n == 1));
    }

    private static void Concurrent(int length)
    {
        var calls = new int[length];
        var errors = new[] { 31, 32, 63, 64, 128, length - 1 }.Where(i => i < length)
            .Distinct().ToDictionary(i => i, _ => new FormatException());
        var list = new DeferredInspectionList<int?>(length, i =>
        {
            Interlocked.Increment(ref calls[i]);
            return errors.TryGetValue(i, out var error) ? throw error : i is 0 or Block ? null : i;
        });
        Parallel.For(0, length <= 129 ? 12 : 4, reader =>
        {
            int start = reader * (length <= 129 ? Page : Block);
            for (int offset = 0; offset < length; offset++)
            {
                int i = (start + offset) % length;
                if (errors.ContainsKey(i)) CheckError(i);
                else if (list[i] != (i is 0 or Block ? (int?)null : i))
                    throw new InvalidOperationException($"位置 {i} の値が異なります。");
            }
        });
        Require(!list.HoldsFactory);
        foreach (var i in errors.Keys) CheckError(i);
        Require(calls.All(c => c == 1));

        void CheckError(int index) => Require(ReferenceEquals(errors[index],
            Throws<FormatException>(() => _ = list[index])));
    }

    private static T Throws<T>(Action read) where T : Exception
    {
        try { read(); }
        catch (T error) { return error; }
        throw new InvalidOperationException($"{typeof(T)} が発生しませんでした。");
    }

    private static void Require(bool condition, [CallerArgumentExpression(nameof(condition))] string? expression = null)
    {
        if (!condition) throw new InvalidOperationException(expression);
    }
}
