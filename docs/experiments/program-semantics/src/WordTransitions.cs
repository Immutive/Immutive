using System.Collections.Immutable;

namespace Immutive.SemanticsAnalysis;

// Each path ends with a finite outcome or a jump to an earlier program
// point. The latter carries the simultaneous update of all private slots.
internal sealed record Transition(int Target, ImmutableArray<WordTest> Guard,
    ImmutableArray<int> Update);

internal sealed partial class WordInterpreter
{
    internal const int Return = -1;
    internal const int Overflow = -2;
    private List<Transition>? transitions;

    private bool Jump(Frame s, Instruction op)
    {
        int target = op.Operand;
        if ((uint)target >= body.Code.Length)
            throw new Unsupported($"{op.Location}: invalid target");
        if (target >= s.Pc)
        {
            s.Pc = target;
            return true;
        }
        if (transitions == null) throw new Unsupported($"{op.Location}: backward branch");
        if (s.Stack.Count != 0) throw new Unsupported($"{op.Location}: live stack at backward branch");
        charge(s.Cost);
        transitions.Add(new(target, [.. s.Guard], [.. s.Slots]));
        return false;
    }

    // Reuse the acyclic interpreter. Unlike a method invocation, a cut
    // starts with arbitrary local values. Entry initialization is imposed
    // only once, after computing the fixed point.
    internal (ImmutableArray<WordNode> Nodes, Dictionary<int, List<Transition>> Paths) Segments()
    {
        if (body.ByRef is not [false] || body.Kind != WordKind.Int32 || body.Locals > 256 ||
            body.RequiredInitialization != null) throw new Unsupported("Expected an unconditional int(int) method");
        var paths = new Dictionary<int, List<Transition>>();
        var pendingStarts = new Queue<int>();
        pendingStarts.Enqueue(0);
        while (pendingStarts.TryDequeue(out int start))
        {
            charge(1);
            if (paths.ContainsKey(start)) continue;
            charge(1 + body.Locals);
            var slots = new int[1 + body.Locals];
            for (int i = 0; i < slots.Length; i++) slots[i] = Input(i);
            transitions = [];
            pending.Push(new([-1], slots) { Pc = start });
            while (pending.TryPop(out var frame)) Walk(frame);
            paths.Add(start, transitions);
            foreach (var t in transitions)
                if (t.Target >= 0) pendingStarts.Enqueue(t.Target);
        }
        return ([.. nodes], paths);
    }
}
