using System.Collections.Immutable;
using System.Runtime.CompilerServices;

namespace Immutive.SemanticsAnalysis;

internal sealed partial class DecisionDiagram
{
    // The memo belongs to one immutable vector of replacements. Substitute
    // simultaneously. Replacement bits still refer to the old slot values.
    internal int Substitute(int root, int arity, Func<int, int, int> replacement, Dictionary<int, int> memo)
    {
        return Visit(root);

        int Visit(int id)
        {
            Charge();
            if (id < 2) return id;
            if (memo.TryGetValue(id, out int result)) return result;
            if (!RuntimeHelpers.TryEnsureSufficientExecutionStack()) throw new Unsupported("Substitution depth");
            var n = nodes[id];
            int bit = replacement(n.Variable % arity, Order(n.Variable / arity));
            if (bit < 2) result = Visit(bit == 0 ? n.Low : n.High);
            else
            {
                int low = Visit(n.Low);
                int high = Visit(n.High);
                result = IfBit(bit, low, high);
            }
            memo.Add(id, result);
            return result;
        }
    }

    // Both substitution and importing a decision can change the variable
    // order. Only use Make for an ordered variable test. Otherwise rebuild ITE.
    private int IfBit(int bit, int low, int high)
    {
        if (low == high) return low;
        var v = nodes[bit];
        if (v.Low == 0 && v.High == 1 && v.Variable < nodes[low].Variable &&
            v.Variable < nodes[high].Variable)
            return Make(v.Variable, low, high);
        return Or(And(bit, high), And(Not(bit), low));
    }

    // Export emits children before parents, with the original bit index.
    // Terminal IDs are shared across managers, internal IDs are local.
    internal int ImportUnary(int root, ImmutableArray<WordDecision> tests)
    {
        Charge(tests.Length + 1);
        if (root < 2) return root;
        var local = new int[tests.Length + 2];
        local[1] = 1;
        for (int i = 0; i < tests.Length; i++)
        {
            Charge();
            var test = tests[i];
            local[i + 2] = IfBit(Input(0, test.Bit, 1), local[test.Zero], local[test.One]);
        }
        return local[root];
    }
}
