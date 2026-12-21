using System.Collections.Immutable;
using Immutive.StructuralView.Engine;

internal static class IntegerKeys
{
    internal static void Run()
    {
        int[] keys = [int.MinValue, -10, -2, 0, 12, 15, int.MaxValue];
        var reads = new int[keys.Length];
        var first = KeyedIndex<int>.Create(keys.Length, i =>
        {
            Check.Equal(1, ++reads[i]);
            return keys[i];
        }, EqualityComparer<int>.Default);
        var second = new KeyedIndex<int>([.. keys], EqualityComparer<int>.Default);
        Check.True(first.AlignSlots(second).IsIdentity);
        Check.Sequence(Enumerable.Repeat(1, keys.Length), reads);

        // 初回の検索と同じ並び、異なる並びに対する照合を並行させる。
        var reverse = new KeyedIndex<int>([.. keys.Reverse()], EqualityComparer<int>.Default);
        Parallel.For(0, 64, i =>
        {
            var index = (i & 1) == 0 ? first : second;
            if (i % 3 == 0)
            {
                Check.True(index.AlignSlots(first).IsIdentity);
                var pairs = index.AlignSlots(reverse);
                Check.True(pairs.Reordered);
                for (int j = 0; j < keys.Length; j++) Check.Equal((keys.Length - 1 - j, j), pairs[j]);
            }
            foreach (int key in keys.Append(int.MinValue + 1).Append(-1).Append(int.MaxValue - 1))
            {
                int slot = Array.IndexOf(keys, key);
                Check.Equal(slot >= 0, index.TryGetValue(key, out int position));
                if (slot >= 0) Check.Equal(slot, position);
            }
        });
        Check.Sequence(Enumerable.Repeat(1, keys.Length), reads);

        // 非連続な昇順の後で最初のキーが再登場する。重複以降の取得関数は呼ばない。
        Duplicate([1, 7, 10, 1], EqualityComparer<int>.Default);
        Duplicate([1, 7, 10, 10], EqualityComparer<int>.Default);
        Duplicate([1, 7, 10, 11], new LastDigit());
        var custom = new KeyedIndex<int>([1, 7, 10], new LastDigit());
        Check.True(custom.TryGetValue(17, out int original));
        Check.Equal(1, original);
    }

    private static void Duplicate(ImmutableArray<int> keys, IEqualityComparer<int> comparer)
    {
        int read = 0;
        Check.Throws<ArgumentException>(() => KeyedIndex<int>.Create(keys.Length + 1, i =>
        {
            Check.Equal(read++, i);
            return keys[i];
        }, comparer));
        Check.Equal(keys.Length, read);
        Check.Throws<ArgumentException>(() => new KeyedIndex<int>(keys, comparer));
    }

    private sealed class LastDigit : IEqualityComparer<int>
    {
        public bool Equals(int x, int y) => x % 10 == y % 10;
        public int GetHashCode(int value) => value % 10;
    }
}
