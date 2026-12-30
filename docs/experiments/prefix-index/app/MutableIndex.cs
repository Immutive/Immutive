using System.Numerics;

// Benchmark baseline: update a flat segment tree in place. No snapshots.
internal sealed class MutableIndex
{
    private const int BlockSize = 32;
    private readonly long[] values;
    private readonly Summary[] tree;

    private readonly record struct Summary(Int128 Sum, Int128 Min, Int128 Max);

    internal MutableIndex(long[] source)
    {
        values = (long[])source.Clone();
        int blocks = (values.Length + BlockSize - 1) / BlockSize;
        int leaves = (int)BitOperations.RoundUpToPowerOf2((uint)blocks);
        tree = new Summary[2 * leaves];
        for (int block = 0; block < blocks; block++)
            RebuildBlock(block);
        for (int node = leaves - 1; node > 0; node--)
            Combine(node);
    }

    internal MutableIndex Set(int index, long value)
    {
        values[index] = value;
        int block = index / BlockSize;
        RebuildBlock(block);
        for (int node = (tree.Length / 2 + block) / 2; node > 0; node /= 2)
            Combine(node);
        return this;
    }

    internal int Find(Int128 min, Int128 max)
    {
        if (tree[1].Min >= min && tree[1].Max <= max)
            return -1;

        Int128 sum = 0;
        int node = 1;
        while (node < tree.Length / 2)
        {
            node *= 2;
            ref readonly var left = ref tree[node];
            if (sum + left.Min >= min && sum + left.Max <= max)
            {
                sum += left.Sum;
                node++;
            }
        }
        for (int i = (node - tree.Length / 2) * BlockSize; i < values.Length; i++)
        {
            sum += values[i];
            if (sum < min || sum > max)
                return i;
        }
        throw new InvalidOperationException();
    }

    private void RebuildBlock(int block)
    {
        int start = block * BlockSize;
        int end = Math.Min(start + BlockSize, values.Length);
        Int128 sum = values[start], min = sum, max = sum;
        for (int i = start + 1; i < end; i++)
        {
            sum += values[i];
            min = Int128.Min(min, sum);
            max = Int128.Max(max, sum);
        }
        tree[tree.Length / 2 + block] = new Summary(sum, min, max);
    }

    private void Combine(int node)
    {
        ref readonly var a = ref tree[node * 2];
        ref readonly var b = ref tree[node * 2 + 1];
        tree[node] = new Summary(a.Sum + b.Sum, Int128.Min(a.Min, a.Sum + b.Min), Int128.Max(a.Max, a.Sum + b.Max));
    }
}
