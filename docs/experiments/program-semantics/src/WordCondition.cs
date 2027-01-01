using System.Collections.Immutable;
using System.Numerics;

namespace Immutive.SemanticsAnalysis;

/// <summary>Test Bit of the selected input, numbered from the least significant bit.
/// Children are 0 for reject, 1 for accept, or the index of an earlier test plus 2.</summary>
public readonly record struct WordDecision(int Bit, int Zero, int One);

internal static class DecisionReader
{
    internal static bool Contains(int id, ImmutableArray<WordDecision> nodes, ulong bits)
    {
        while (id > 1)
        {
            var test = nodes[id - 2];
            id = ((bits >> test.Bit) & 1) == 0 ? test.Zero : test.One;
        }
        return id == 1;
    }

    internal static bool TryExample(int id, ImmutableArray<WordDecision> nodes, out ulong bits)
    {
        bits = 0;
        while (id > 1)
        {
            var test = nodes[id - 2];
            if (test.Zero != 0) id = test.Zero;
            else
            {
                bits |= 1UL << test.Bit;
                id = test.One;
            }
        }
        return id == 1;
    }
}

/// <summary>The exact set of values of one parameter for which the observations
/// agree for all other arguments and valid reference sharing, subject to
/// Evidence.RequiredInitializations and WordSummary.Assumptions.</summary>
public sealed class WordCondition
{
    public int Parameter { get; }
    public Observe Observations { get; }
    public WordEvidence Evidence { get; }
    public bool Complete => Reason == null;
    public string? Reason { get; }
    public int? Root { get; }
    public ImmutableArray<WordDecision> Nodes { get; } = [];
    public UInt128? Count { get; }

    internal WordCondition(int parameter, Observe observations, WordEvidence evidence, string reason) =>
        (Parameter, Observations, Evidence, Reason) = (parameter, observations, evidence, reason);

    internal WordCondition(int parameter, Observe observations, WordEvidence evidence, int root,
        ImmutableArray<WordDecision> nodes, UInt128 count) =>
        (Parameter, Observations, Evidence, Root, Nodes, Count) = (parameter, observations, evidence, root, nodes, count);

    public bool Accepts<T>(T value) where T : unmanaged, IBinaryInteger<T>
    {
        if (Root is not int id) throw new InvalidOperationException(Reason);
        if (!Evidence.Subject.MatchesType<T>()) throw new ArgumentException("Unexpected word type", nameof(value));
        return DecisionReader.Contains(id, Nodes, ulong.CreateTruncating(value));
    }
}

public sealed partial class WordSummary
{
    /// <summary>Synthesize the weakest sufficient condition using only one parameter.
    /// Requires WordSummary.Assumptions and every entry premise in Evidence.RequiredInitializations.</summary>
    public WordCondition SubstitutionCondition(WordSummary other, int parameter, Observe observations = Observe.All,
        AnalysisOptions? options = null, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(other);
        if (observations == 0 || (observations & ~Observe.All) != 0)
            throw new ArgumentOutOfRangeException(nameof(observations));
        var query = new WordQuery(this, other, new([]), options ?? AnalysisOptions.Offline, token);
        try { return query.Synthesize(observations, parameter); }
        catch (Unsupported e) { return new(parameter, observations, query.Evidence, e.Message); }
    }
}
