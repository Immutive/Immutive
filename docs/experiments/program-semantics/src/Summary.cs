using System.Collections.Immutable;

namespace Immutive.SemanticsAnalysis;

public enum Verdict { Unknown, Proved, Refuted }
public enum Frequency { Unknown, Never, May, Must }
public enum Property { NoOverflow, NoExternalWrite, NoExternalRead, ReturnsInRange, ReturnsInputPlus }
[Flags]
public enum Observe { Return = 1, Exception = 2, ExternalState = 4, Accesses = 8, All = 15 }

public sealed record Witness(ImmutableArray<int> Inputs, ImmutableArray<int> Cells);
public sealed record Finding(Verdict Verdict, Witness? Counterexample = null, string? Reason = null);
public sealed record Sample(int? ReturnValue, bool Overflow, ImmutableArray<int> After,
    ImmutableArray<int> Writes, ImmutableArray<int> Reads);
public sealed record Access(int Parameter, bool Write, string Location);
public sealed record Precondition(int Parameter, int Minimum, int Maximum);
public enum EvidenceKind { Source, IL, TrustedContract, AssumedInitialization, ImplementationType }
/// <summary>For ImplementationType the key is the full metadata type name.</summary>
public sealed record Dependency(string Method, string Version, EvidenceKind Kind);

/// <summary>One nonempty exit. Cells are canonical byref representatives, or -1 for private copies.</summary>
public sealed class Exit
{
    internal Zone Region { get; }
    public IEnumerable<Bound> Guard => Region.Constraints();
    public ImmutableArray<int> Cells { get; }
    public Term? ReturnValue { get; }
    public bool Overflow => ReturnValue == null;
    public ImmutableArray<Term> After { get; }
    public ImmutableArray<Access> Accesses { get; }
    public ImmutableArray<string> Trace { get; }
    public (int Min, int Max)? ReturnRange => ReturnValue is { } t ? Region.Range(t) : null;
    public Witness Example => new(Region.Witness(), Cells);

    internal Exit(Zone region, int[] cells, Term? value, IEnumerable<Term> after,
        IEnumerable<Access> accesses, IEnumerable<string> trace)
    {
        Region = region;
        Cells = [.. cells];
        ReturnValue = value;
        After = [.. after];
        Accesses = [.. accesses];
        Trace = [.. trace];
    }
}

/// <summary>A disjoint, exhaustive set of exits under the stated model, or no claim at all.</summary>
public sealed class Summary : ISemanticSummary
{
    public const string Assumptions = "Well-formed C# / compiler-produced IL, loadable types, fixed accessible implementations, " +
        "valid identical or byte-disjoint Int32 cells, no interference, sufficient runtime resources. " +
        "No instrumentation, interception, binding changes or asynchronous faults.";
    public string Method { get; }
    public ImmutableArray<bool> ByRef { get; }
    public ImmutableArray<Exit> Exits { get; }
    public ImmutableArray<Dependency> Dependencies { get; }
    public string? Reason { get; }
    public bool Complete => Reason == null;
    public Frequency ExternalWrites => FrequencyOf(e => e.Accesses.Any(a => a.Write));
    public Frequency ExternalReads => FrequencyOf(e => e.Accesses.Any(a => !a.Write));
    public Frequency Throws => FrequencyOf(e => e.Overflow);
    public int? MaximumSteps => Complete ? Exits.Max(e => e.Trace.Length) : null;

    internal Summary(string method, string reason)
    {
        Method = method;
        Reason = reason;
        ByRef = [];
        Exits = [];
        Dependencies = [];
    }

    internal Summary(Body body, List<Exit> exits, IEnumerable<Dependency> dependencies)
    {
        if (exits.Count == 0) throw new Unsupported("No reachable exit");
        Method = body.Key;
        ByRef = [.. body.ByRef];
        Exits = [.. exits];
        Dependencies = [.. dependencies];
    }

    public Frequency FrequencyOf(Func<Exit, bool> eventOnWholePath)
    {
        if (!Complete) return Frequency.Unknown;
        int count = Exits.Count(eventOnWholePath);
        return count == 0 ? Frequency.Never : count == Exits.Length ? Frequency.Must : Frequency.May;
    }

    /// <summary>Evaluate a derived relation without invoking the subject. Cell IDs matter only for refs.</summary>
    public Sample Evaluate(int[] inputs, int[]? cells = null)
    {
        if (!Complete) throw new InvalidOperationException(Reason);
        if (inputs.Length != ByRef.Length || (cells != null && cells.Length != inputs.Length) ||
            (cells == null && ByRef.Count(r => r) > 1))
            throw new ArgumentException("Supply entry values and explicit cell identities for multiple references.");
        var aliases = Canonical(ByRef, cells);
        if (aliases.Where((cell, i) => cell >= 0 && inputs[i] != inputs[cell]).Any())
            throw new ArgumentException("One cell cannot have two initial values.");
        var e = Exits.Single(x => x.Cells.SequenceEqual(aliases) && x.Region.Contains(inputs));
        return new(checked((int?)e.ReturnValue?.At(inputs)), e.Overflow,
            [.. e.After.Select(t => checked((int)t.At(inputs)))],
            [.. e.Accesses.Where(a => a.Write).Select(a => a.Parameter)],
            [.. e.Accesses.Where(a => !a.Write).Select(a => a.Parameter)]);
    }

    internal static int[] Canonical(IReadOnlyList<bool> byRef, int[]? ids)
    {
        var result = new int[byRef.Count];
        var first = new Dictionary<int, int>();
        for (int i = 0; i < result.Length; i++)
        {
            if (!byRef[i]) { result[i] = -1; continue; }
            int id = ids?[i] ?? i;
            first.TryAdd(id, i);
            result[i] = first[id];
        }
        return result;
    }

    /// <summary>Return predicates require normal termination. Preconditions restrict initial values.</summary>
    public Finding Verify(Property property, Precondition? when = null, int minimum = int.MinValue,
        int maximum = int.MaxValue, int parameter = 0, int offset = 0, int[]? cells = null)
    {
        if (!Complete) return new(Verdict.Unknown, Reason: Reason);
        if (when != null && (when.Parameter < 0 || when.Parameter >= ByRef.Length) ||
            property == Property.ReturnsInputPlus && (parameter < 0 || parameter >= ByRef.Length) ||
            cells != null && cells.Length != ByRef.Length)
            throw new ArgumentException("Parameter or cell count outside signature");
        var aliases = cells == null ? null : Canonical(ByRef, cells);
        bool feasible = false;
        foreach (var e in Exits)
        {
            if (aliases != null && !e.Cells.SequenceEqual(aliases)) continue;
            Zone? z = e.Region;
            if (when != null)
                z = z.Limit(Term.Constant(when.Minimum), new(when.Parameter))
                    ?.Limit(new(when.Parameter), Term.Constant(when.Maximum));
            if (z == null) continue;
            feasible = true;
            Zone? bad = property switch
            {
                Property.NoOverflow => e.Overflow ? z : null,
                Property.NoExternalWrite => e.Accesses.Any(a => a.Write) ? z : null,
                Property.NoExternalRead => e.Accesses.Any(a => !a.Write) ? z : null,
                Property.ReturnsInRange => e.ReturnValue is { } t
                    ? z.Limit(t, Term.Constant(minimum), -1) ?? z.Limit(Term.Constant(maximum), t, -1) : z,
                Property.ReturnsInputPlus => e.ReturnValue is { } v ? Different(z, v, new(parameter, offset)) : z,
                _ => throw new ArgumentOutOfRangeException(nameof(property))
            };
            if (bad != null) return new(Verdict.Refuted, new(bad.Witness(), e.Cells));
        }
        return feasible ? new(Verdict.Proved) : new(Verdict.Unknown, Reason: "Empty precondition");
    }

    private static Zone? Different(Zone z, Term a, Term b) => z.Limit(a, b, -1) ?? z.Limit(b, a, -1);

    public Finding Compare(Summary other, Observe observations = Observe.All, CancellationToken token = default)
    {
        if (observations == 0 || (observations & ~Observe.All) != 0)
            throw new ArgumentOutOfRangeException(nameof(observations));
        if (!Complete || !other.Complete || !ByRef.SequenceEqual(other.ByRef))
            return new(Verdict.Unknown, Reason: Reason ?? other.Reason ?? "Different signatures");
        foreach (var a in Exits)
        foreach (var b in other.Exits)
        {
            token.ThrowIfCancellationRequested();
            if (!a.Cells.SequenceEqual(b.Cells) || a.Region.Intersect(b.Region) is not { } z) continue;
            Zone? bad = null;
            if ((observations & (Observe.Return | Observe.Exception)) != 0 && a.Overflow != b.Overflow)
                bad = z;
            if (observations.HasFlag(Observe.Return) && a.ReturnValue is { } x && b.ReturnValue is { } y)
                bad ??= Different(z, x, y);
            if (observations.HasFlag(Observe.ExternalState))
                for (int i = 0; i < ByRef.Length; i++)
                    if (ByRef[i]) bad ??= Different(z, a.After[i], b.After[i]);
            if (observations.HasFlag(Observe.Accesses) &&
                !a.Accesses.Select(k => (k.Parameter, k.Write)).SequenceEqual(b.Accesses.Select(k => (k.Parameter, k.Write))))
                bad = z;
            if (bad != null) return new(Verdict.Refuted, new(bad.Witness(), a.Cells));
        }
        return new(Verdict.Proved);
    }
}
