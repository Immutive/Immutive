using System.Collections.Immutable;
using System.Numerics;

namespace Immutive.SemanticsAnalysis;

// Bit i of each vector is a diagram root. Only construct the transitive
// operands of a guard or observation actually requested by the client.
internal sealed class WordCircuit(DecisionDiagram d, WordSummary summary, int[][] inputs)
{
    private readonly int[]?[] cache = new int[summary.Nodes.Length][];
    private readonly Stack<int> pending = new();

    internal int Guard(ImmutableArray<WordTest> tests)
    {
        int enabled = 1;
        foreach (var test in tests)
        {
            if (enabled == 0) break;
            int any = 0;
            var value = Value(test.Node);
            d.Charge(value.Length);
            foreach (int bit in value)
                if (bit != 0) any = d.Or(any, bit);
            enabled = d.And(enabled, test.Nonzero ? any : d.Not(any));
        }
        return enabled;
    }

    internal int[] Value(int index)
    {
        if (cache[index] is { } hit) return hit;
        pending.Push(index);
        while (pending.TryPeek(out int i))
        {
            d.Charge();
            var n = summary.Nodes[i];
            if (n.Left >= 0 && cache[n.Left] == null) { pending.Push(n.Left); continue; }
            if (n.Right >= 0 && cache[n.Right] == null) { pending.Push(n.Right); continue; }
            pending.Pop();
            cache[i] = Lower(n, n.Left < 0 ? [] : cache[n.Left]!, n.Right < 0 ? [] : cache[n.Right]!);
        }
        return cache[index]!;
    }

    private int[] Lower(WordNode n, int[] a, int[] b)
    {
        if (n.Operation == WordOp.Input) return inputs[(int)n.Bits];
        d.Charge(n.Width);
        var result = new int[n.Width];
        switch (n.Operation)
        {
            case WordOp.Constant:
                for (int i = 0; i < result.Length; i++) result[i] = (int)(n.Bits >> i & 1);
                break;
            case WordOp.SignExtend or WordOp.ZeroExtend:
                a.CopyTo(result, 0);
                if (n.Operation == WordOp.SignExtend) Array.Fill(result, a[^1], a.Length, result.Length - a.Length);
                break;
            case WordOp.ShiftLeft or WordOp.ShiftRightSigned or WordOp.ShiftRightUnsigned:
                Shift(n.Operation, a, b, result);
                break;
            case WordOp.Equal or WordOp.LessSigned or WordOp.LessUnsigned:
                result[0] = Compare(n.Operation, a, b);
                break;
            case WordOp.DivideSigned or WordOp.DivideUnsigned or WordOp.RemainderSigned or WordOp.RemainderUnsigned:
                Divide(n.Operation, a, BitOperations.TrailingZeroCount(summary.Nodes[n.Right].Bits), result);
                break;
            case WordOp.Add or WordOp.Subtract or WordOp.AddOverflowSigned or WordOp.SubtractOverflowSigned
                or WordOp.AddOverflowUnsigned or WordOp.SubtractOverflowUnsigned:
                Arithmetic(n.Operation, a, b, result);
                break;
            default:
                for (int i = 0; i < a.Length; i++)
                    result[i] = n.Operation switch
                    {
                        WordOp.And when b[i] < 2 => b[i] == 0 ? 0 : a[i],
                        WordOp.And => d.And(a[i], b[i]),
                        WordOp.Or => d.Or(a[i], b[i]),
                        WordOp.Xor => d.Xor(a[i], b[i]),
                        WordOp.Not => d.Not(a[i]),
                        _ => throw new Unsupported("Unknown operation")
                    };
                break;
        }
        return result;
    }

    // One conditional shift by 2^j per count bit. Visit destinations
    // opposite to the direction of movement so the source is still intact.
    private void Shift(WordOp op, int[] a, int[] count, int[] result)
    {
        a.CopyTo(result, 0);
        int fill = op == WordOp.ShiftRightSigned ? a[^1] : 0;
        bool left = op == WordOp.ShiftLeft;
        for (int j = 0; (1 << j) < a.Length; j++)
        {
            int select = count[j];
            if (select == 0) continue;
            d.Charge(a.Length);
            int keep = d.Not(select);
            for (int k = 0; k < a.Length; k++)
            {
                int i = left ? a.Length - 1 - k : k;
                int source = i + (left ? -(1 << j) : 1 << j);
                int moved = (uint)source < a.Length ? result[source] : fill;
                result[i] = select == 1 ? moved : d.Or(d.And(keep, result[i]), d.And(select, moved));
            }
        }
    }

    private int Compare(WordOp op, int[] a, int[] b)
    {
        bool highFirst = d.HighFirst(a, b, inputs.Length);
        int equal = 1, less = 0;
        for (int j = 0; j < a.Length; j++)
        {
            int i = highFirst ? a.Length - 1 - j : j;
            if (a[i] == b[i]) continue;
            int different = d.Xor(a[i], b[i]);
            if (op == WordOp.Equal)
            {
                equal = d.And(equal, d.Not(different));
                continue;
            }
            // A one at the sign position denotes the smaller operand.
            int smaller = op == WordOp.LessSigned && i == a.Length - 1 ? a[i] : b[i];
            int wins = d.And(different, smaller);
            if (highFirst)
            {
                // Only the first difference in a descending scan can decide.
                less = d.Or(less, d.And(equal, wins));
                equal = d.And(equal, d.Not(different));
                if (equal == 0) break;
            }
            else
            {
                // A later, more significant difference overrides earlier bits.
                less = d.Or(d.And(less, d.Not(different)), wins);
            }
        }
        return op == WordOp.Equal ? equal : less;
    }

    // For a negative x with discarded bits, floor(x / 2^k) is one
    // smaller than the CLI quotient. The remainder is then low(x) - 2^k.
    private void Divide(WordOp op, int[] x, int k, int[] output)
    {
        bool signed = op is WordOp.DivideSigned or WordOp.RemainderSigned;
        int sign = signed ? x[^1] : 0;
        int correction = 0;
        if (sign != 0 && k != 0)
        {
            int any = 0;
            for (int i = 0; i < k; i++) any = d.Or(any, x[i]);
            correction = d.And(sign, any);
        }
        if (op is WordOp.RemainderSigned or WordOp.RemainderUnsigned)
        {
            Array.Copy(x, output, k);
            Array.Fill(output, correction, k, output.Length - k);
            return;
        }
        for (int i = 0; i < x.Length; i++)
        {
            int bit = i + k < x.Length ? x[i + k] : sign;
            output[i] = correction == 0 ? bit : d.Xor(bit, correction);
            if (correction != 0) correction = d.And(bit, correction);
        }
    }

    private void Arithmetic(WordOp op, int[] a, int[] b, int[] output)
    {
        bool subtract = op is WordOp.Subtract or WordOp.SubtractOverflowSigned or WordOp.SubtractOverflowUnsigned;
        bool sum = op is WordOp.Add or WordOp.Subtract;
        int carry = subtract ? 1 : 0;
        for (int i = 0; i < a.Length; i++)
        {
            int left = a[i], right = subtract ? d.Not(b[i]) : b[i];
            if ((left | right | carry) < 2 && sum)
            {
                int total = left + right + carry;
                output[i] = total & 1;
                carry = total >> 1;
                continue;
            }
            if (left < 2) (right, left) = (left, right);
            int next;
            // A constant addend needs at most a half adder. Avoid building
            // dead intermediate functions when a mask fixes long runs of bits.
            if (right < 2)
            {
                if (sum)
                {
                    int bit = carry == 0 ? left : d.Xor(left, carry);
                    output[i] = right == 0 ? bit : d.Not(bit);
                }
                if (sum && i == a.Length - 1) break;
                next = right == carry ? right : right == 0 ? d.And(left, carry) : d.Or(left, carry);
            }
            else
            {
                int propagate = d.Xor(left, right);
                if (sum) output[i] = d.Xor(propagate, carry);
                if (sum && i == a.Length - 1) break;
                next = d.Or(d.And(left, right), d.And(propagate, carry));
            }
            if (!sum && i == a.Length - 1)
                output[0] = op switch
                {
                    WordOp.AddOverflowUnsigned => next,
                    WordOp.SubtractOverflowUnsigned => d.Not(next),
                    _ => d.Xor(carry, next)
                };
            carry = next;
        }
    }
}
