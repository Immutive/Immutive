using System.Collections.Immutable;
using System.Runtime.CompilerServices;

namespace Immutive.SemanticsAnalysis;

internal sealed partial class DecisionDiagram
{
    // Existentially eliminate all other inputs and rename the surviving
    // representative to a common unary variable space across alias partitions.
    internal int Project(int root, int keep, int arity)
    {
        var memo = new Dictionary<int, int>();
        return Visit(root);

        int Visit(int id)
        {
            Charge();
            if (id < 2) return id;
            if (memo.TryGetValue(id, out int result)) return result;
            if (!RuntimeHelpers.TryEnsureSufficientExecutionStack()) throw new Unsupported("Projection depth");
            var node = nodes[id];
            int low = Visit(node.Low);
            int high = Visit(node.High);
            result = node.Variable % arity == keep
                ? Make(node.Variable / arity, low, high)
                : Or(low, high);
            memo.Add(id, result);
            return result;
        }
    }

    // Copy only reachable tests. At most 64 variables remain. Count valid
    // bit patterns, including skipped variables above and below each test.
    internal (int Root, ImmutableArray<WordDecision> Nodes, UInt128 Count) Export(int root, int width)
    {
        var tests = new List<WordDecision>();
        var memo = new Dictionary<int, (int Id, UInt128 Count)>();
        var output = Visit(root, width);
        Charge(tests.Count);
        return (output.Id, [.. tests], output.Count);

        (int Id, UInt128 Count) Visit(int id, int remaining)
        {
            Charge();
            if (id < 2) return (id, id == 0 ? 0 : UInt128.One << remaining);
            var node = nodes[id];
            int bit = Order(node.Variable);
            // Count skipped levels in the chosen order, retaining the
            // physical bit index in the public decision.
            int below = lowFirst ? width - 1 - bit : bit;
            if (below < 0 || below >= remaining) throw new Unsupported("Invalid projected variable order");
            if (!memo.TryGetValue(id, out var local))
            {
                var zero = Visit(node.Low, below);
                var one = Visit(node.High, below);
                local = (tests.Count + 2, zero.Count + one.Count);
                tests.Add(new(bit, zero.Id, one.Id));
                memo.Add(id, local);
            }
            return (local.Id, local.Count << (remaining - below - 1));
        }
    }
}
