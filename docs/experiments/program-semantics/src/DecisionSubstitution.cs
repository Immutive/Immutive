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
                var v = nodes[bit];
                // A substitution can change the variable order. Only use
                // Make for an ordered variable test. Otherwise rebuild ITE.
                if (low == high) result = low;
                else if (v.Low == 0 && v.High == 1 && v.Variable < nodes[low].Variable &&
                    v.Variable < nodes[high].Variable)
                    result = Make(v.Variable, low, high);
                else result = Or(And(bit, high), And(Not(bit), low));
            }
            memo.Add(id, result);
            return result;
        }
    }
}
