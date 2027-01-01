using System.Collections.Immutable;
using System.Numerics;

namespace Immutive.SemanticsAnalysis;

public enum WordEvent { Overflow, ExternalRead, ExternalWrite }

/// <summary>Require (raw input bits &amp; Mask) == Bits, within the declared width.</summary>
public readonly record struct WordMask(int Parameter, ulong Mask, ulong Bits);

/// <summary>Conjunction of masks. Omit Cells for all possible alias partitions.
/// Otherwise supply one identity per parameter. Value parameters ignore their identity.</summary>
public sealed record WordDomain(ImmutableArray<WordMask> Masks, ImmutableArray<int> Cells = default);

public sealed record WordWitness(WordKind Kind, ImmutableArray<ulong> InputBits, ImmutableArray<int> Cells)
{
    /// <summary>Obligations for the comparison or event that produced this input.
    /// Replaying it on one summary only tests that body under its own premise.</summary>
    public ImmutableArray<TypeInitialization> RequiredInitializations { get; internal init; } = [];

    public WordSample<T> Replay<T>(WordSummary summary) where T : unmanaged, IBinaryInteger<T>
    {
        if (summary.Kind != Kind) throw new ArgumentException("Witness type mismatch", nameof(summary));
        if (InputBits.IsDefault || Cells.IsDefault || InputBits.Length != summary.ByRef.Length ||
            Cells.Length != InputBits.Length ||
            (Kind is WordKind.Int32 or WordKind.UInt32 && InputBits.Any(x => x > uint.MaxValue)))
            throw new ArgumentException("Invalid witness shape or input bits");
        return summary.Evaluate<T>([.. InputBits.Select(T.CreateTruncating)], [.. Cells]);
    }
}

/// <summary>Snapshots retain their body dependencies. Conclusions are relative to
/// WordSummary.Assumptions, RequiredInitializations and Domain. Nodes counts all nonterminal nodes built.</summary>
public sealed record WordEvidence(WordSummary Subject, WordSummary? Other, WordDomain Domain, long Work, int Nodes)
{
    /// <summary>Both sides must meet their entry assumptions, even for a reported witness.</summary>
    public ImmutableArray<TypeInitialization> RequiredInitializations
    {
        get
        {
            var a = Subject.RequiredInitialization;
            var b = Other?.RequiredInitialization;
            if (a == null) return b == null ? [] : [b];
            return b == null || a == b ? [a] : [a, b];
        }
    }
}
public sealed record WordFinding(Verdict Verdict, Observe Observations, WordEvidence Evidence,
    WordWitness? Counterexample = null, string? Reason = null);
public sealed record WordOccurrence(Frequency Frequency, WordEvent Property, WordEvidence Evidence,
    WordWitness? Example = null, WordWitness? NonExample = null, string? Reason = null);

public sealed partial class WordSummary
{
    /// <summary>Check the selected observations for every allowed input. Return
    /// includes whether a value is returned. Accesses compare cells and order, ignoring locations.</summary>
    public WordFinding Compare(WordSummary other, Observe observations = Observe.All,
        WordDomain? domain = null, AnalysisOptions? options = null, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(other);
        if (observations == 0 || (observations & ~Observe.All) != 0)
            throw new ArgumentOutOfRangeException(nameof(observations));
        var query = new WordQuery(this, other, domain ?? new([]), options ?? AnalysisOptions.Offline, token);
        try
        {
            query.Run(observations, null);
            return new(query.Yes == null ? Verdict.Proved : Verdict.Refuted, observations, query.Evidence, query.Yes);
        }
        catch (Unsupported e) { return new(Verdict.Unknown, observations, query.Evidence, Reason: e.Message); }
    }

    /// <summary>May requires examples in both directions. Empty domains give Unknown.</summary>
    public WordOccurrence Classify(WordEvent property, WordDomain? domain = null,
        AnalysisOptions? options = null, CancellationToken token = default)
    {
        if (!Enum.IsDefined(property)) throw new ArgumentOutOfRangeException(nameof(property));
        var query = new WordQuery(this, null, domain ?? new([]), options ?? AnalysisOptions.Offline, token);
        try
        {
            query.Run(0, property);
            var frequency = query.Yes == null ? Frequency.Never : query.No == null ? Frequency.Must : Frequency.May;
            return new(frequency, property, query.Evidence, query.Yes, query.No);
        }
        catch (Unsupported e) { return new(Frequency.Unknown, property, query.Evidence, Reason: e.Message); }
    }
}
