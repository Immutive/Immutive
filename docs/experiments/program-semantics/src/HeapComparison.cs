using System.Collections.Immutable;

namespace Immutive.SemanticsAnalysis;

/// <summary>Agreement at one supplied input, under the two summaries'
/// assumptions and a common type and field schema. A refutation retains
/// both complete point results. It is not a universal comparison.</summary>
public sealed class HeapComparison
{
    public HeapSummary Subject { get; }
    public HeapSummary Other { get; }
    public HeapState Before { get; }
    public ImmutableArray<HeapValue> Arguments { get; }
    public Observe Observations { get; }
    public bool CompareAllocations { get; }
    public HeapResult? Left { get; }
    public HeapResult? Right { get; }
    public Verdict Verdict { get; }
    public bool Complete => Verdict != Verdict.Unknown;
    public string? Reason { get; }
    public string? Difference { get; }
    public long Work { get; }
    /// <summary>Left-to-right correspondence forced by the selected observations.
    /// Only available on agreement. Entry identities and null map to themselves.</summary>
    public ImmutableDictionary<int, int> FreshMapping { get; } = ImmutableDictionary<int, int>.Empty;

    internal HeapComparison(HeapSummary subject, HeapSummary other, HeapState before, HeapValue[] arguments,
        Observe observe, bool allocations, AnalysisOptions options, CancellationToken token)
    {
        (Subject, Other, Before, Arguments, Observations, CompareAllocations) =
            (subject, other, before, [.. arguments], observe, allocations);
        var d = new DecisionDiagram(options, token);
        try
        {
            d.Charge();
            d.Charge(arguments.Length);
            d.Charge(subject.Parameters.Length);
            if (!subject.Parameters.SequenceEqual(other.Parameters) || subject.ResultType != other.ResultType)
                throw new Unsupported("Different heap signatures");
            var left = new HeapMachine(subject, before, Arguments, d);
            var right = new HeapMachine(other, before, Arguments, d);
            Left = left.Evaluate();
            if (!Left.Complete) throw new Unsupported(Left.Reason!);
            Right = right.Evaluate();
            if (!Right.Complete) throw new Unsupported(Right.Reason!);
            if (Left.Diverges || Right.Diverges) throw new Unsupported("Comparison requires finite exits");
            var answer = left.CompareExit(Left, right, Right, observe, allocations);
            d.Charge(0);
            Difference = answer.Difference;
            Verdict = Difference == null ? Verdict.Proved : Verdict.Refuted;
            FreshMapping = answer.Mapping;
        }
        catch (Unsupported e) { Reason = e.Message; }
        Work = d.Work;
    }
}

public sealed partial class HeapSummary
{
    /// <summary>Compare two implementations on one common input.
    /// Include fresh objects reachable from the selected roots, fixing
    /// entry identities. Optionally match all allocations in model order.
    /// An empty mask with compareAllocations selects only the allocation history.</summary>
    public HeapComparison CompareAt(HeapSummary other, HeapState state, HeapValue[] arguments,
        Observe observations = Observe.All, bool compareAllocations = false, AnalysisOptions? options = null,
        CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(other);
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(arguments);
        if (observations == 0 && !compareAllocations || (observations & ~Observe.All) != 0)
            throw new ArgumentOutOfRangeException(nameof(observations));
        return new(this, other, state, arguments, observations, compareAllocations, options ?? Options, token);
    }
}

internal sealed partial class HeapMachine
{
    private DecisionDiagram Budget => budget;
    private bool NeedsExplanation => !variable.HasValue;

    private Exit ConcreteExit(HeapResult result) => new(1,
        result.ReturnValue is { } value ? new Slot(value, []) : null, result.Exception, effects.Count, writes);

    internal (string? Difference, ImmutableDictionary<int, int> Mapping) CompareExit(HeapResult a, HeapMachine right,
        HeapResult b, Observe observe, bool allocations)
    {
        var relation = new ExitMatch(this, ConcreteExit(a), right, right.ConcreteExit(b), 1);
        if (relation.Compare(observe, allocations) == 0)
            return (relation.Difference, ImmutableDictionary<int, int>.Empty);
        return (null, relation.Mapping());
    }

    // One partial bijection per feasible pair of exits. Every pair is
    // forced by the roots, labelled edges, or trace index. No guessing.
    // Pairing a trace receiver does not by itself observe its contents.
    private sealed class ExitMatch(HeapMachine left, Exit a, HeapMachine right, Exit b, int guard)
    {
        private readonly DecisionDiagram d = left.Budget;
        // An allocation-free comparison needs none of the graph structures.
        private sealed class Correspondence
        {
            internal readonly Dictionary<int, (int Target, string Origin)> Forward = [];
            internal readonly Dictionary<int, int> Reverse = [];
            internal readonly HashSet<int> Scheduled = [];
            internal readonly Queue<(int Left, int Right)> Pending = [];
        }
        private Correspondence? fresh;

        internal ImmutableDictionary<int, int> Mapping()
        {
            if (fresh == null) return ImmutableDictionary<int, int>.Empty;
            d.Charge(fresh.Forward.Count);
            return fresh.Forward.ToImmutableDictionary(x => x.Key, x => x.Value.Target);
        }

        internal string? Difference { get; private set; }

        private int Reject(string reason)
        {
            Difference ??= reason;
            return guard = 0;
        }

        internal int Compare(Observe observe, bool allocations)
        {
            d.Charge();
            if (observe.HasFlag(Observe.Exception) && a.Error != b.Error) return Reject("Different exception types");
            if (allocations)
            {
                if (left.allocated.Count != right.allocated.Count) return Reject("Different allocation counts");
                for (int i = 0; i < left.allocated.Count && guard != 0; i++)
                    Pair(left.allocated[i], right.allocated[i], false, $"allocation {i}");
            }
            if (observe.HasFlag(Observe.Accesses))
            {
                if (a.Count != b.Count) return Reject("Different access counts");
                for (int i = 0; i < a.Count && guard != 0; i++)
                {
                    var x = left.effects[i];
                    var y = right.effects[i];
                    var p = x.Location;
                    var q = y.Location;
                    if (x.Write != y.Write || p.Kind != q.Kind || p.Name != q.Name || p.Index != q.Index)
                        return Reject($"Different location or operation at access {i}");
                    Pair(p.ObjectId, q.ObjectId, false, left.NeedsExplanation ? $"access {i}" : "");
                }
            }
            if (observe.HasFlag(Observe.Return) && guard != 0)
            {
                if ((a.Error == null) != (b.Error == null)) return Reject("Different return status");
                if (a.Return != null && b.Return != null) Equal(a.Return, b.Return, "return");
            }
            if (observe.HasFlag(Observe.ExternalState) && guard != 0)
            {
                // The untouched part is the same entry heap on both sides.
                d.Charge(a.Store.Count + b.Store.Count);
                foreach (var place in a.Store.Keys.Union(b.Store.Keys))
                {
                    if (guard == 0) break;
                    if (left.External(place.ObjectId)) CompareSlot(place, place);
                }
            }
            if (guard == 0 || fresh == null || fresh.Pending.Count == 0) return guard;
            var xs = Index(a);
            var ys = Index(b);
            while (guard != 0 && fresh.Pending.TryDequeue(out var pair))
            {
                d.Charge();
                // Establish the common index domain before treating an
                // unwritten sparse element as zero.
                if (left.state.Types[pair.Left] == "int[]")
                {
                    CompareSlot(HeapLocation.Length(pair.Left), HeapLocation.Length(pair.Right));
                    if (guard == 0) return 0;
                }
                if (xs.TryGetValue(pair.Left, out var from))
                    foreach (var p in from)
                    {
                        CompareSlot(p, At(p, pair.Right));
                        if (guard == 0) return 0;
                    }
                if (ys.TryGetValue(pair.Right, out var to))
                    foreach (var q in to)
                    {
                        var p = At(q, pair.Left);
                        if (!a.Store.ContainsKey(p)) CompareSlot(p, q);
                        if (guard == 0) return 0;
                    }
            }
            return guard;
        }

        // Store keys are locations actually written up to this exit and
        // lengths of fresh arrays. Do not consult a later exit's values.
        private Dictionary<int, List<HeapLocation>> Index(Exit exit)
        {
            var fields = new Dictionary<int, List<HeapLocation>>();
            foreach (var p in exit.Store.Keys)
            {
                d.Charge();
                if (left.External(p.ObjectId) || p.Kind == HeapLocationKind.Length) continue;
                if (!fields.TryGetValue(p.ObjectId, out var list)) fields.Add(p.ObjectId, list = []);
                list.Add(p);
            }
            return fields;
        }

        private static HeapLocation At(HeapLocation slot, int owner) => slot.Kind switch
        {
            HeapLocationKind.Field => HeapLocation.Field(owner, slot.Name!),
            HeapLocationKind.Element => HeapLocation.Element(owner, slot.Index),
            _ => throw new Unsupported("Invalid fresh location")
        };

        private void CompareSlot(HeapLocation p, HeapLocation q)
        {
            d.Charge();
            a.Store.TryGetValue(p, out var x);
            b.Store.TryGetValue(q, out var y);
            x ??= Unwritten(left, p, y!);
            y ??= Unwritten(right, q, x);
            Equal(x, y, left.NeedsExplanation ? $"{p} vs {q}" : "");
        }

        private static Slot Unwritten(HeapMachine side, HeapLocation p, Slot opposite)
        {
            if (side.entry.Data.TryGetValue(p, out var old)) return side.Input(p, old);
            // Entry arrays have sparse zero defaults. A fresh field has the
            // default of the matching declaration, including on a previous
            // result passed as the new entry heap. Other omissions are unknown.
            if (p.Kind == HeapLocationKind.Element) return side.Input(p, HeapValue.Int(0));
            if (p.Kind == HeapLocationKind.Field &&
                (!side.External(p.ObjectId) || side.entry.Defaults.Contains(p.ObjectId)))
                return new(opposite.Value.IsInteger ? HeapValue.Int(0) : HeapValue.Null, []);
            throw new Unsupported($"Missing entry value for {p}");
        }

        private void Pair(int x, int y, bool observeContents, string path)
        {
            d.Charge();
            if (left.External(x) || right.External(y))
            {
                if (x != y) Reject($"Different entry or null references at {path}");
                return;
            }
            // Runtime types and identities never change. Only inspect identities
            // mentioned in this exit, even when a later suffix allocated more.
            if (left.state.Types[x] != right.state.Types[y])
            {
                Reject($"Different fresh types at {path}");
                return;
            }
            fresh ??= new();
            if (fresh.Forward.TryGetValue(x, out var paired))
            {
                if (paired.Target != y) Reject($"Different sharing at {paired.Origin} and {path}");
            }
            else if (fresh.Reverse.TryGetValue(y, out int prior))
                Reject($"Different sharing at {fresh.Forward[prior].Origin} and {path}");
            else
            {
                fresh.Forward.Add(x, (y, path));
                fresh.Reverse.Add(y, x);
            }
            if (guard != 0 && observeContents && fresh.Scheduled.Add(x)) fresh.Pending.Enqueue((x, y));
        }

        private void Equal(Slot x, Slot y, string path)
        {
            if (x.Value.IsInteger != y.Value.IsInteger) throw new Unsupported($"Different field types at {path}");
            if (!x.Value.IsInteger)
            {
                Pair(x.Value.ObjectId, y.Value.ObjectId, true, path);
                return;
            }
            if (!x.Expression.HasValue && !y.Expression.HasValue)
            {
                if (x.Value != y.Value) Reject($"Different integers at {path}");
                return;
            }
            var xs = x.Expression is int u ? left.Circuit.Value(u) : null;
            var ys = y.Expression is int v ? right.Circuit.Value(v) : null;
            for (int i = 0; i < 32 && guard != 0; i++)
            {
                int leftBit = xs?[i] ?? (x.Value.Integer >> i & 1);
                int rightBit = ys?[i] ?? (y.Value.Integer >> i & 1);
                guard = d.And(guard, d.Not(d.Xor(leftBit, rightBit)));
            }
        }
    }
}
