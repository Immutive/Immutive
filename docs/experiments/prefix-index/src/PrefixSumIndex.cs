namespace Immutive.PrefixSums;

/// <summary>
/// An immutable, fixed-length series of signed integers indexed by the running total
/// after each entry. Counts and indexes refer to entries, not distinct values.
/// </summary>
public sealed class PrefixSumIndex
{
    private const int BlockSize = 32;
    private readonly Node root;

    private PrefixSumIndex(Node root) => this.root = root;

    /// <summary>Copies the entries in order. Construction takes O(n) time and space.</summary>
    public static PrefixSumIndex Create(ReadOnlySpan<long> values) => new(Build(values));

    /// <summary>Gets the number of entries.</summary>
    public int Count => root.Count;

    /// <summary>Gets the exact total in O(1) time. The total of an empty series is zero.</summary>
    public Int128 Total => root.Sum;

    /// <summary>Gets the entry at a zero-based position in O(log n) time.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The position is outside the series.</exception>
    public long this[int index]
    {
        get
        {
            CheckIndex(index);
            Node node = root;
            while (node is Branch branch)
            {
                if (index < branch.Left.Count)
                    node = branch.Left;
                else
                {
                    index -= branch.Left.Count;
                    node = branch.Right;
                }
            }
            return ((Block)node).Values[index];
        }
    }

    /// <summary>
    /// Returns the series with one entry replaced in O(log n) time and extra space.
    /// The original series can still be read and edited independently.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The position is outside the series.</exception>
    public PrefixSumIndex SetItem(int index, long value)
    {
        CheckIndex(index);
        Node next = Replace(root, index, value);
        return next == root ? this : new PrefixSumIndex(next);
    }

    /// <summary>
    /// Gets the result of adding the entries in order, starting at zero,
    /// with signed 64-bit overflow checking. Takes O(1) time.
    /// </summary>
    /// <exception cref="OverflowException">
    /// A running total falls outside the signed 64-bit range, even if the final total fits.
    /// </exception>
    public long CheckedSum()
    {
        if (root.Min < long.MinValue || root.Max > long.MaxValue)
            throw new OverflowException();
        return (long)root.Sum;
    }

    /// <summary>
    /// Finds the first zero-based position whose running total is less than
    /// <paramref name="minimum"/> or greater than <paramref name="maximum"/>.
    /// Does not test the zero before the first entry.
    /// </summary>
    /// <returns>The position, or -1 if no entry violates the bounds. O(log n) on a hit, O(1) on a miss.</returns>
    /// <exception cref="ArgumentException">The minimum exceeds the maximum.</exception>
    public int IndexOfFirstOutside(Int128 minimum, Int128 maximum)
    {
        if (minimum > maximum)
            throw new ArgumentException("The maximum must be at least the minimum.", nameof(maximum));
        if (Count == 0 || (root.Min >= minimum && root.Max <= maximum))
            return -1;

        int start = 0;
        Int128 sum = 0;
        Node node = root;
        // One child contains a violation. Prefer the left child even if both do.
        while (node is Branch branch)
        {
            Node left = branch.Left;
            if (sum + left.Min < minimum || sum + left.Max > maximum)
                node = left;
            else
            {
                sum += left.Sum;
                start += left.Count;
                node = branch.Right;
            }
        }
        foreach (long value in ((Block)node).Values)
        {
            sum += value;
            if (sum < minimum || sum > maximum)
                return start;
            start++;
        }
        throw new InvalidOperationException("The block summary is inconsistent with its entries.");
    }

    private void CheckIndex(int index)
    {
        if ((uint)index >= (uint)Count)
            throw new ArgumentOutOfRangeException(nameof(index));
    }

    private static Node Build(ReadOnlySpan<long> values)
    {
        if (values.Length <= BlockSize)
            return new Block(values.ToArray());
        int blocks = 1 + (values.Length - 1) / BlockSize;
        int split = blocks / 2 * BlockSize;
        return new Branch(Build(values[..split]), Build(values[split..]));
    }

    private static Node Replace(Node node, int index, long value)
    {
        if (node is Block block)
        {
            if (block.Values[index] == value)
                return block;
            var copy = (long[])block.Values.Clone();
            copy[index] = value;
            return new Block(copy);
        }

        var branch = (Branch)node;
        if (index < branch.Left.Count)
        {
            Node left = Replace(branch.Left, index, value);
            return left == branch.Left ? branch : new Branch(left, branch.Right);
        }
        Node right = Replace(branch.Right, index - branch.Left.Count, value);
        return right == branch.Right ? branch : new Branch(branch.Left, right);
    }

    // Every partial sum contains at most Int32.MaxValue Int64s, hence has
    // magnitude below 2^94. Shift the summary, never subtract from caller bounds.
    private abstract class Node
    {
        public int Count { get; protected init; }
        public Int128 Sum { get; protected init; }
        public Int128 Min { get; protected init; }
        public Int128 Max { get; protected init; }
    }

    private sealed class Branch : Node
    {
        public Node Left { get; }
        public Node Right { get; }

        public Branch(Node left, Node right)
        {
            Left = left;
            Right = right;
            Count = left.Count + right.Count;
            Sum = left.Sum + right.Sum;
            Min = Int128.Min(left.Min, left.Sum + right.Min);
            Max = Int128.Max(left.Max, left.Sum + right.Max);
        }
    }

    private sealed class Block : Node
    {
        public long[] Values { get; }

        public Block(long[] ownedValues)
        {
            Values = ownedValues;
            Count = ownedValues.Length;
            if (Count == 0)
                return;
            Int128 sum = ownedValues[0], min = sum, max = sum;
            for (int i = 1; i < Count; i++)
            {
                sum += ownedValues[i];
                min = Int128.Min(min, sum);
                max = Int128.Max(max, sum);
            }
            Sum = sum;
            Min = min;
            Max = max;
        }
    }
}
