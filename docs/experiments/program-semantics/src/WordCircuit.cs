using System.Collections.Immutable;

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
            case WordOp.Equal or WordOp.LessSigned or WordOp.LessUnsigned:
                int flag = n.Operation == WordOp.Equal ? 1 : 0;
                for (int i = 0; i < a.Length; i++)
                {
                    if (a[i] == b[i]) continue;
                    int different = d.Xor(a[i], b[i]);
                    flag = d.And(flag, d.Not(different));
                    if (n.Operation != WordOp.Equal)
                    {
                        // The most significant differing bit wins. A one
                        // in the sign position denotes the smaller operand.
                        int smaller = n.Operation == WordOp.LessSigned && i == a.Length - 1 ? a[i] : b[i];
                        flag = d.Or(flag, d.And(different, smaller));
                    }
                }
                result[0] = flag;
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
