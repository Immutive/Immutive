using System.Numerics;

namespace Immutive.RollingStatistics;

// Only the block containing the new sample and its ancestors can change.
// All leaves beyond Count have an empty range. A NaN occupies a position,
// but is tracked separately so that finite extrema recover on eviction.
internal sealed class WindowBuffer<T> where T : struct, INumber<T>
{
    private const int BlockSize = 16;
    private readonly T[] samples;
    private readonly (T Min, T Max)[] tree;
    private int next;

    public WindowBuffer(int capacity, T low, T high)
    {
        if (capacity is < 2 or > 65536)
            throw new ArgumentOutOfRangeException(nameof(capacity));

        samples = new T[capacity];
        int blocks = (capacity + BlockSize - 1) / BlockSize;
        tree = new (T, T)[2 * BitOperations.RoundUpToPowerOf2((uint)blocks)];
        // Index zero is unused by the tree. Keep the identity range there.
        Array.Fill(tree, (high, low));
    }

    public int Count { get; private set; }
    public int Capacity => samples.Length;
    public (T Min, T Max) Range => tree[1];

    // An unused slot contains zero, the identity for both moments.
    public T Replace(T value)
    {
        T old = samples[next];
        samples[next] = value;
        if (Count < Capacity) Count++;

        int block = next / BlockSize;
        int first = block * BlockSize;
        int end = Math.Min(first + BlockSize, Count);
        var (min, max) = tree[0];
        for (int i = first; i < end; i++)
        {
            T x = samples[i];
            if (x < min) min = x;
            if (x > max) max = x;
        }

        int node = tree.Length / 2 + block;
        while (tree[node].Min != min || tree[node].Max != max)
        {
            tree[node] = (min, max);
            if (node == 1) break;
            var sibling = tree[node ^ 1];
            min = T.Min(min, sibling.Min);
            max = T.Max(max, sibling.Max);
            node >>= 1;
        }

        if (++next == Capacity) next = 0;
        return old;
    }
}
