using System.Collections.Immutable;

namespace Immutive.SemanticsAnalysis;

internal sealed class WordQuery(WordSummary subject, WordSummary? other, WordDomain domain,
    AnalysisOptions options, CancellationToken token)
{
    private readonly DecisionDiagram d = new(options, token, subject.PreferLowBits || other?.PreferLowBits == true);
    private readonly int width = subject.Kind is WordKind.Int32 or WordKind.UInt32 ? 32 : 64;
    internal WordEvidence Evidence => new(subject, other, domain, d.Work, d.Count);
    internal WordWitness? Yes { get; private set; }
    internal WordWitness? No { get; private set; }

    private readonly record struct Partition(ImmutableArray<int> Cells)
    {
        public bool Equals(Partition other) => Cells.AsSpan().SequenceEqual(other.Cells.AsSpan());
        public override int GetHashCode()
        {
            var hash = new HashCode();
            foreach (int id in Cells) hash.Add(id);
            return hash.ToHashCode();
        }
    }

    private Dictionary<Partition, List<WordExit>> Group(WordSummary s, int[]? selected)
    {
        var groups = new Dictionary<Partition, List<WordExit>>();
        foreach (var e in s.Exits)
        {
            d.Charge();
            if (selected != null && !e.Cells.AsSpan().SequenceEqual(selected)) continue;
            var key = new Partition(e.Cells);
            if (!groups.TryGetValue(key, out var exits)) groups.Add(key, exits = []);
            exits.Add(e);
        }
        return groups;
    }

    private int excluded;

    internal WordCondition Synthesize(Observe observations, int parameter)
    {
        Run(observations, null, parameter);
        var result = d.Export(d.Not(excluded), width);
        d.Charge(0);
        return new(parameter, observations, Evidence, result.Root, result.Nodes, result.Count);
    }

    internal void Run(Observe observations, WordEvent? property, int? project = null)
    {
        d.Charge();
        if (!subject.Complete) throw new Unsupported(subject.Reason!);
        if (other != null)
        {
            if (!other.Complete) throw new Unsupported(other.Reason!);
            if (subject.Kind != other.Kind || !subject.ByRef.SequenceEqual(other.ByRef))
                throw new Unsupported("Different signatures");
        }
        if (project is int index && (uint)index >= subject.ByRef.Length)
            throw new ArgumentOutOfRangeException("parameter");
        int[]? selected = null;
        if (!domain.Cells.IsDefault)
        {
            if (domain.Cells.Length != subject.ByRef.Length) throw new ArgumentException("Wrong cell count");
            selected = Summary.Canonical(subject.ByRef, [.. domain.Cells]);
        }
        if (!domain.Masks.IsDefault)
            foreach (var m in domain.Masks)
            {
                d.Charge();
                if ((uint)m.Parameter >= subject.ByRef.Length || (width == 32 && m.Mask > uint.MaxValue) ||
                    (m.Bits & ~m.Mask) != 0) throw new ArgumentException("Invalid word mask");
            }
        var left = Group(subject, selected);
        var right = other == null ? null : Group(other, selected);
        if (right != null && right.Count != left.Count) throw new Unsupported("Different alias partitions");
        bool inhabited = false;
        foreach (var (partition, exits) in left)
        {
            var cells = partition.Cells;
            var initial = new ulong[cells.Length];
            var inputs = Inputs(cells, initial);
            if (inputs == null) continue;
            inhabited = true;
            d.Charge(subject.Nodes.Length);
            var a = new WordCircuit(d, subject.Nodes, inputs);
            var first = Reachable(a, exits);
            WordWitness Witness(int root)
            {
                var values = (ulong[])initial.Clone();
                d.Satisfy(root, values);
                for (int i = 0; i < values.Length; i++)
                    if (cells[i] >= 0) values[i] = values[cells[i]];
                return new(subject.Kind!.Value, [.. values], cells)
                    { RequiredInitializations = Evidence.RequiredInitializations };
            }

            if (property is { } p)
            {
                foreach (var (exit, guard) in first)
                {
                    d.Charge(exit.Accesses.Length + 1);
                    bool occurs = p switch
                    {
                        WordEvent.Overflow => exit.Result == null,
                        WordEvent.ExternalRead => exit.Accesses.Any(x => !x.Write),
                        WordEvent.ExternalWrite => exit.Accesses.Any(x => x.Write),
                        _ => throw new Unsupported("Unknown event")
                    };
                    if (occurs) Yes ??= Witness(guard);
                    else No ??= Witness(guard);
                }
                if (Yes != null && No != null) break;
            }
            else
            {
                if (!right!.TryGetValue(partition, out var matches)) throw new Unsupported("Missing alias partition");
                d.Charge(other!.Nodes.Length);
                var b = new WordCircuit(d, other.Nodes, inputs);
                var second = Reachable(b, matches);
                foreach (var (x, gx) in first)
                foreach (var (y, gy) in second)
                {
                    int joint = d.And(gx, gy);
                    if (joint == 0) continue;
                    int difference = Difference(observations, a, x, b, y, joint, project);
                    if (difference == 0) continue;
                    if (project is int parameter)
                    {
                        Exclude(difference, parameter, cells);
                        continue;
                    }
                    Yes = Witness(difference);
                    d.Charge(0);
                    return;
                }
            }
        }
        d.Charge(0);
        if (!inhabited) throw new Unsupported("Empty input domain");
    }

    private void Exclude(int cause, int parameter, ImmutableArray<int> cells)
    {
        int keep = cells[parameter] < 0 ? parameter : cells[parameter];
        excluded = d.Or(excluded, d.Project(cause, keep, cells.Length));
    }

    // Fix masked bits before constructing diagrams. Conflicting requirements
    // on aliases eliminate just that partition. Unconstrained bits are free.
    private int[][]? Inputs(ImmutableArray<int> cells, ulong[] initial)
    {
        int Slot(int i) => cells[i] < 0 ? i : cells[i];
        var fixedBits = new ulong[cells.Length];
        if (!domain.Masks.IsDefault)
            foreach (var m in domain.Masks)
            {
                d.Charge();
                int i = Slot(m.Parameter);
                if (((initial[i] ^ m.Bits) & fixedBits[i] & m.Mask) != 0) return null;
                initial[i] |= m.Bits;
                fixedBits[i] |= m.Mask;
            }
        var inputs = new int[cells.Length][];
        for (int i = 0; i < inputs.Length; i++)
        {
            if (Slot(i) != i) { inputs[i] = inputs[Slot(i)]; continue; }
            d.Charge(width);
            inputs[i] = new int[width];
            for (int j = 0; j < width; j++)
                inputs[i][j] = (fixedBits[i] & (1UL << j)) != 0
                    ? (int)(initial[i] >> j & 1) : d.Input(i, j, cells.Length);
        }
        return inputs;
    }

    private List<(WordExit Exit, int Guard)> Reachable(WordCircuit circuit, List<WordExit> exits)
    {
        int covered = 0;
        var paths = new List<(WordExit, int)>();
        foreach (var exit in exits)
        {
            int guard = circuit.Guard(exit.Guard);
            if (guard == 0) continue;
            if (d.And(covered, guard) != 0) throw new Unsupported("Overlapping guards");
            covered = d.Or(covered, guard);
            paths.Add((exit, guard));
        }
        if (covered != 1) throw new Unsupported("Incomplete guards");
        return paths;
    }

    // One difference suffices for a witness. Synthesis needs the union
    // of all differences across bits, observations, paths and aliases.
    private int Difference(Observe observations, WordCircuit a, WordExit x, WordCircuit b, WordExit y, int joint,
        int? project)
    {
        bool exhaustive = project.HasValue;
        if ((observations & (Observe.Return | Observe.Exception)) != 0 && x.Result.HasValue != y.Result.HasValue)
            return joint;
        if (observations.HasFlag(Observe.Accesses))
        {
            if (x.Accesses.Length != y.Accesses.Length) return joint;
            for (int i = 0; i < x.Accesses.Length; i++)
            {
                d.Charge();
                var l = x.Accesses[i];
                var r = y.Accesses[i];
                if (l.Parameter != r.Parameter || l.Write != r.Write) return joint;
            }
        }
        int different = 0;
        if (observations.HasFlag(Observe.Return) && x.Result is int lret && y.Result is int rret)
            Include(lret, rret);
        if (observations.HasFlag(Observe.ExternalState))
            for (int i = 0; i < x.Cells.Length && !Done(); i++)
                if (x.Cells[i] == i) Include(x.After[i], y.After[i]);
        return exhaustive ? d.And(joint, different) : different;

        bool Done() => exhaustive ? different == 1 : different != 0;

        void Include(int left, int right)
        {
            // a+b = (a|b) + (a&b) modulo 2^w. Compare operands by
            // canonical diagram roots, never by node IDs across summaries.
            var u = subject.Nodes[left];
            var v = other!.Nodes[right];
            if ((u.Operation, v.Operation) is (WordOp.Add, WordOp.Or) or (WordOp.Or, WordOp.Add))
            {
                d.Charge(4 * width);
                var p = a.Value(u.Left);
                var q = a.Value(u.Right);
                var s = b.Value(v.Left);
                var t = b.Value(v.Right);
                if ((p.AsSpan().SequenceEqual(s) && q.AsSpan().SequenceEqual(t)) ||
                    (p.AsSpan().SequenceEqual(t) && q.AsSpan().SequenceEqual(s)))
                {
                    for (int i = 0; i < width && !Done(); i++)
                    {
                        int common = d.And(p[i], q[i]);
                        if (common == 0) continue;
                        if (project is int parameter)
                        {
                            // Existential projection distributes over the
                            // union of causes. Keep each joint guard intact.
                            Exclude(d.And(joint, common), parameter, x.Cells);
                        }
                        else IncludeBit(common);
                    }
                    return;
                }
            }
            var l = a.Value(left);
            var r = b.Value(right);
            d.Charge(width);
            bool highFirst = exhaustive && d.HighFirst(l, r, x.Cells.Length);
            for (int j = 0; j < width; j++)
            {
                int i = highFirst ? width - 1 - j : j;
                if (l[i] == r[i]) continue;
                IncludeBit(d.Xor(l[i], r[i]));
                if (Done()) break;
            }
        }

        void IncludeBit(int bad)
        {
            if (!exhaustive) bad = d.And(joint, bad);
            if (bad != 0) different = different == 0 ? bad : d.Or(different, bad);
        }
    }
}
