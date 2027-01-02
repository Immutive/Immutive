using System.Collections.Immutable;

namespace Immutive.SemanticsAnalysis;

/// <summary>Explicit operations on field, array or addressed storage in a managed
/// IL trace. Direct local/argument operations and implicit runtime work are
/// outside this observation. Indirect operations can also address locals.</summary>
[Flags]
public enum StorageAccess { None = 0, Read = 1, Write = 2 }

/// <summary>ExternalCall includes MemberRef and MethodSpec operands whose
/// definitions may turn out to be local. UnexpandedCall marks an explicit cut.</summary>
public enum StorageGapKind { VirtualCall, ExternalCall, IndirectCall, RuntimeBody, ConstrainedCall, UnexpandedCall }

/// <summary>Location of a possible transfer. The operand is an image-local metadata
/// token, not necessarily a MethodDef. One site can have different targets on each visit.</summary>
public readonly record struct StorageGap(string Version, int MethodToken, int Offset,
    StorageGapKind Kind, int Operand);

/// <summary>A possible event, not a witness of reachability.</summary>
public readonly record struct StorageSite(int MethodToken, int Offset, StorageAccess Access);

/// <summary>An upper bound on explicit IL storage operations over finite prefixes,
/// including exceptional and nonterminating executions. Complete means that the
/// known part was closed. Gaps still denote arbitrary effects.</summary>
public sealed class StorageEffectSummary : ISemanticSummary
{
    public StorageCodeModel CodeModel { get; }
    public string Method { get; }
    public int DefinitionToken { get; }
    /// <summary>Digest of the supplied primary image, even if rejected. Empty when absent.
    /// This identifies the input and does not establish support for its execution model.</summary>
    public string Version { get; }
    public bool Complete => Reason == null;
    public string? Reason { get; }
    public long Work { get; }
    public int ScannedBodies { get; }
    public int ReusedBodies { get; }
    public bool RequiresInitializedEnvironment => true;
    public string ExecutionAssumptions => Assumptions(CodeModel);
    internal static string Assumptions(StorageCodeModel model) =>
        (model == StorageCodeModel.StoredIL
            ? "Only the stored CIL bodies. No claim about native code or runtime code selection. " : "") +
        "Trusted, verifiable compiler IL with stable binding and control flow. Direct entry to the named body." +
        " All relevant types and modules are already initialized. Calls return, unwind or diverge." +
        " Sequential managed IL, no interception, intrinsic substitution or implicit callbacks." +
        " Only explicit field, array and indirect storage events are observed." +
        " No claim about implicit runtime work, allocation, termination or purity.";
    public ImmutableArray<Dependency> Dependencies { get; } = [];
    // Share the immutable bytes for exact comparisons between snapshots.
    // Do not retain the module's cache or the caller's mutable array.
    internal ImmutableArray<byte> Image { get; }
    internal StorageSnapshot? StorageIdentity { get; }
    private readonly ImmutableArray<StorageGap> gaps;
    private readonly ImmutableArray<StorageSite> sites;
    private readonly AnalysisOptions options = AnalysisOptions.Offline;
    internal AnalysisOptions SearchOptions => options;
    /// <summary>Unresolved transfers from the entire known closure. Available only when Complete.</summary>
    public ImmutableArray<StorageGap> Gaps => Complete ? gaps : throw new InvalidOperationException(Reason);
    /// <summary>Possible local effects throughout that closure. Available only when Complete.</summary>
    public ImmutableArray<StorageSite> PossibleSites => Complete ? sites : throw new InvalidOperationException(Reason);

    private readonly StorageAccess direct, prefix, known;
    private Verdict Absent(StorageAccess upper, StorageAccess access) =>
        Complete && (upper & access) == 0 ? Verdict.Proved : Verdict.Unknown;

    /// <summary>Only instructions in this body, excluding nested activations.</summary>
    public Verdict NoReadInBody => Absent(direct, StorageAccess.Read);
    public Verdict NoWriteInBody => Absent(direct, StorageAccess.Write);
    /// <summary>Until the first transfer at any reported gap, across known calls.
    /// Includes the whole execution when it never reaches such a transfer.</summary>
    public Verdict NoReadBeforeGap => Absent(prefix, StorageAccess.Read);
    public Verdict NoWriteBeforeGap => Absent(prefix, StorageAccess.Write);
    /// <summary>Sufficient assumption for all dynamic visits, including exceptional prefixes.
    /// No claim that the required contracts hold.</summary>
    public Verdict NoReadAssumingNoGapReads => Absent(known, StorageAccess.Read);
    public Verdict NoWriteAssumingNoGapWrites => Absent(known, StorageAccess.Write);
    public Verdict NoRead => Complete && gaps.IsEmpty ? NoReadAssumingNoGapReads : Verdict.Unknown;
    public Verdict NoWrite => Complete && gaps.IsEmpty ? NoWriteAssumingNoGapWrites : Verdict.Unknown;

    /// <summary>Try a concrete input for this direct IL entry. Only a successful
    /// explicit operation can refute absence. This separate search has its own
    /// budget and never changes this summary or a target assumption.
    /// Stable, verifiable binding includes valid parameter and return types.
    /// Checking signature shapes does not resolve external constraints.</summary>
    public StorageAccessCheck CheckFirstAccess(AnalysisOptions? options = null,
        CancellationToken cancellationToken = default) =>
        new(this, options ?? this.options, cancellationToken);

    /// <summary>Try the same input through direct calls and their actual returns.
    /// Can enter a body omitted by a local or demand-driven summary. Refutes
    /// only whole-execution absence. Check the method at each path position.</summary>
    public StorageTraceCheck CheckFirstAccessAcrossCalls(AnalysisOptions? options = null,
        CancellationToken cancellationToken = default) =>
        new(this, options ?? this.options, cancellationToken);

    /// <summary>If a body access requires a return, at least one of the listed
    /// first transfers must have returned. No callee is assumed to return.
    /// The flow graph is temporary and charged to a separate budget.</summary>
    public StorageBodyFlow AnalyzeBodyFlow(AnalysisOptions? options = null,
        CancellationToken cancellationToken = default) =>
        new(this, options ?? this.options, cancellationToken);

    /// <summary>Find a sufficient condition for the first explicit operation
    /// before any call, for every valid direct entry. The condition can have
    /// no instances. This query cannot refute either absence property.</summary>
    public StorageEntryCheck AnalyzeEntryAccess(AnalysisOptions? options = null,
        CancellationToken cancellationToken = default) =>
        new(this, options ?? this.options, cancellationToken);

    /// <summary>Look for one matching local declaration at an ExternalCall
    /// of this summary. A match is a candidate for conditional composition.
    /// Binding and coverage at every visit remain open.</summary>
    public StorageTargetLookup FindLocalTarget(StorageGap gap, AnalysisOptions? options = null,
        CancellationToken cancellationToken = default) =>
        new(this, gap, options ?? this.options, cancellationToken);

    internal static string Key(int token) => $"MethodDef 0x{token:X8}";

    internal StorageEffectSummary(int token, string version, string reason, long work, StorageCodeModel model) =>
        (Method, DefinitionToken, Version, Reason, Work, CodeModel) = (Key(token), token, version, reason, work, model);

    internal StorageEffectSummary(int token, string version, ImmutableArray<byte> image, StorageSnapshot snapshot,
        Dictionary<int, StorageBody> bodies,
        StorageTraversal traversal, int reused, AnalysisBudget budget, AnalysisOptions options, StorageCodeModel model)
    {
        CodeModel = model;
        this.options = options;
        Image = image;
        StorageIdentity = snapshot;
        Method = Key(token);
        DefinitionToken = token;
        Version = version;
        ReusedBodies = reused;
        ScannedBodies = bodies.Count - reused;
        direct = bodies[token].Access;
        var dependencies = ImmutableArray.CreateBuilder<Dependency>();
        var sites = ImmutableArray.CreateBuilder<StorageSite>();
        var gaps = ImmutableArray.CreateBuilder<StorageGap>();
        foreach (var (id, body) in bodies)
        {
            budget.Charge(1 + body.Sites.Length + body.Gaps.Length);
            dependencies.Add(new(Key(id), version, EvidenceKind.IL));
            known |= body.Access;
            sites.AddRange(body.Sites);
            gaps.AddRange(body.Gaps);
            if (body.DeferCalls(traversal))
            {
                // A deferred location costs one copy instead of a push and pop,
                // even when the ordinary traversal would revisit a known body.
                budget.Charge(body.Calls.Length);
                gaps.AddRange(body.Calls);
            }
        }

        // The prefix has its own reachability relation. A later call cannot
        // contribute an event before an earlier, unavoidable opaque transfer.
        var pending = new Stack<int>();
        var seen = new HashSet<int>();
        pending.Push(token);
        while (pending.TryPop(out int id))
        {
            budget.Charge();
            if (!seen.Add(id)) continue;
            var body = bodies[id];
            if (body.DeferCalls(traversal))
            {
                prefix |= body.BeforeFirstCall;
                continue;
            }
            prefix |= body.Prefix;
            budget.Charge(body.PrefixCalls);
            for (int i = 0; i < body.PrefixCalls; i++) pending.Push(body.Calls[i].Operand);
        }
        Dependencies = dependencies.ToImmutable();
        this.sites = sites.ToImmutable();
        this.gaps = gaps.ToImmutable();
        budget.Charge(0);
        Work = budget.Work;
    }

    /// <summary>Substitute a nonempty disjunction of target bodies for each gap.
    /// The result explicitly requires coverage at every dynamic visit. This operation
    /// neither resolves slots nor changes this summary's unconditional answers.</summary>
    public StorageCase AssumingTargets(
        IReadOnlyDictionary<StorageGap, ImmutableArray<StorageEffectSummary>> targets,
        AnalysisOptions? options = null, CancellationToken cancellationToken = default) =>
        new(this, targets, options ?? this.options, cancellationToken, compose: false);

    /// <summary>Follow a partial graph of alternatives, including recursive edges.
    /// Only mappings reached from this summary are consumed. An omitted transfer
    /// remains open. Use exact StorageGap equality. Supplying an empty set
    /// for a visited transfer is invalid.</summary>
    public StorageCase ComposeTargets(
        IReadOnlyDictionary<StorageGap, ImmutableArray<StorageEffectSummary>> targets,
        AnalysisOptions? options = null, CancellationToken cancellationToken = default) =>
        new(this, targets, options ?? this.options, cancellationToken, compose: true);
}

/// <summary>A sufficient condition on the actual callees. All alternatives must
/// satisfy the property. Coverage, correct binding, and each target's entry
/// assumptions are obligations of the consumer, not consequences of this join.</summary>
public sealed class StorageCase
{
    public StorageEffectSummary Subject { get; }
    private readonly ImmutableDictionary<StorageGap, ImmutableArray<StorageEffectSummary>>? required;
    private readonly ImmutableArray<StorageGap> remaining;
    /// <summary>Visited substitutions. UnexpandedCall links have a checked direct
    /// binding. All other links require a coverage assumption on every visit.</summary>
    public ImmutableDictionary<StorageGap, ImmutableArray<StorageEffectSummary>> RequiredTargets =>
        required ?? throw new InvalidOperationException(Reason);
    /// <summary>Positions still requiring a contract, in no particular order.</summary>
    public ImmutableArray<StorageGap> RemainingGaps =>
        Complete ? remaining : throw new InvalidOperationException(Reason);
    public bool Complete => Reason == null;
    public string? Reason { get; }
    public long Work { get; }
    /// <summary>No target assumptions beyond the subject's execution model.</summary>
    public Verdict NoRead { get; }
    public Verdict NoWrite { get; }
    /// <summary>Assumes coverage of the visited substitutions only.</summary>
    public Verdict NoReadWhenCovered { get; }
    public Verdict NoWriteWhenCovered { get; }
    /// <summary>Requires coverage of the visited substitutions and no reads
    /// at any remaining transfer, including exceptional and diverging traces.</summary>
    public Verdict NoReadAssumingNoRemainingReads { get; }
    /// <summary>Requires coverage of the visited substitutions and no writes
    /// at any remaining transfer, including exceptional and diverging traces.</summary>
    public Verdict NoWriteAssumingNoRemainingWrites { get; }

    internal StorageCase(StorageEffectSummary summary,
        IReadOnlyDictionary<StorageGap, ImmutableArray<StorageEffectSummary>> targets,
        AnalysisOptions options, CancellationToken token, bool compose)
    {
        Subject = summary;
        ArgumentNullException.ThrowIfNull(targets);
        var budget = new AnalysisBudget(options, token);
        try
        {
            budget.Charge();
            if (!summary.Complete) throw new Unsupported(summary.Reason!);
            if (!compose && targets.Count != summary.Gaps.Length)
                throw new Unsupported("Expected one condition per gap");
            var links = ImmutableDictionary.CreateBuilder<StorageGap, ImmutableArray<StorageEffectSummary>>();
            var open = new HashSet<StorageGap>();
            HashSet<ImmutableArray<byte>>? verified = null;
            // A local cut and a transitive summary may share a MethodDef but
            // name different obligations. Never identify them by token alone.
            var seen = new HashSet<StorageEffectSummary>();
            var pending = new Stack<(StorageEffectSummary Node, bool Expand)>();
            pending.Push((summary, true));
            if (compose) seen.Add(summary);
            bool noRead = true, noWrite = true, directOnly = true;
            while (pending.TryPop(out var item))
            {
                budget.Charge();
                noRead &= item.Node.NoReadAssumingNoGapReads == Verdict.Proved;
                noWrite &= item.Node.NoWriteAssumingNoGapWrites == Verdict.Proved;
                foreach (var gap in item.Node.Gaps)
                {
                    budget.Charge();
                    // AssumingTargets stops after the first level, even if the
                    // same position occurs again inside a supplied alternative.
                    if (!item.Expand) { open.Add(gap); continue; }
                    if (links.ContainsKey(gap) || open.Contains(gap)) continue;
                    if (!targets.TryGetValue(gap, out var choices))
                    {
                        if (!compose) throw new Unsupported("Missing target alternatives");
                        open.Add(gap);
                        continue;
                    }
                    if (choices.IsDefaultOrEmpty) throw new Unsupported("Empty target alternatives");
                    bool direct = gap.Kind == StorageGapKind.UnexpandedCall;
                    directOnly &= direct;
                    foreach (var choice in choices)
                    {
                        budget.Charge();
                        if (choice == null || choice.Version != summary.Version || !choice.Complete)
                            throw new Unsupported("Expected complete alternatives from this image");
                        if (choice.CodeModel != summary.CodeModel)
                            throw new Unsupported("Different storage code model");
                        if (choice.Image != summary.Image && (verified ??= []).Add(choice.Image))
                        {
                            budget.Charge(1 + choice.Image.Length / 4096);
                            if (!choice.Image.AsSpan().SequenceEqual(summary.Image.AsSpan()))
                                throw new Unsupported("Different implementation image");
                        }
                        if (direct && gap.Operand != choice.DefinitionToken)
                            throw new Unsupported("Wrong direct target at a local cut");
                        if (seen.Add(choice)) pending.Push((choice, compose));
                    }
                    links.Add(gap, choices);
                }
            }
            var snapshot = links.ToImmutable();
            var gaps = open.ToImmutableArray();
            budget.Charge(0);
            required = snapshot;
            remaining = gaps;
            NoReadAssumingNoRemainingReads = noRead ? Verdict.Proved : Verdict.Unknown;
            NoWriteAssumingNoRemainingWrites = noWrite ? Verdict.Proved : Verdict.Unknown;
            if (gaps.IsEmpty)
            {
                NoReadWhenCovered = NoReadAssumingNoRemainingReads;
                NoWriteWhenCovered = NoWriteAssumingNoRemainingWrites;
                if (directOnly) (NoRead, NoWrite) = (NoReadWhenCovered, NoWriteWhenCovered);
            }
        }
        catch (Exception e) when (e is Unsupported or OverflowException) { Reason = e.Message; }
        Work = budget.Work;
    }
}

internal sealed record StorageBody(StorageAccess Access, StorageAccess Prefix,
    ImmutableArray<StorageSite> Sites, ImmutableArray<StorageGap> Gaps,
    ImmutableArray<StorageGap> Calls, int PrefixCalls, StorageAccess BeforeFirstCall, int DecodeWork)
{
    // A local gap or candidates of both kinds already block both unconditional
    // proofs. Keep this decision query-local and identical in both traversals.
    internal bool DeferCalls(StorageTraversal traversal) =>
        !Calls.IsEmpty && (traversal == StorageTraversal.Local || traversal == StorageTraversal.Absence &&
            (!Gaps.IsEmpty || Access == (StorageAccess.Read | StorageAccess.Write)));
}

internal enum StorageTraversal { Local, Known, Absence }

public sealed partial class AnalysisSession
{
    /// <summary>Fully decoded local bodies retained by this image, including
    /// those shared with sessions updated with byte-identical primary IL.</summary>
    public int RetainedStorageBodies => module?.StorageBodyCount ?? 0;

    /// <summary>Prepare candidate direct-entry receivers once for the current
    /// implementation image. No method bodies or runtime targets are loaded.</summary>
    public StorageReceiverIndex PrepareStorageReceivers(AnalysisOptions? options = null,
        CancellationToken cancellationToken = default) =>
        new(StorageImage, options ?? this.options, cancellationToken);

    /// <summary>Ask for a sufficient condition for the first access before any
    /// transfer. Only the entry prefix is decoded. No claim that an admissible
    /// input exists or that the rest of this body has been analyzed.</summary>
    public StorageEntryCheck AnalyzeEntryAccess(int definitionToken, AnalysisOptions? options = null,
        CancellationToken cancellationToken = default) =>
        new(StorageImage, definitionToken, options ?? this.options, cancellationToken);

    /// <summary>Query an image-local MethodDef without translating its values.
    /// This IL-only observation assumes prior successful initialization of the
    /// entire environment. Unknown callees retain both possible effects.</summary>
    public StorageEffectSummary AnalyzeStorageEffects(int definitionToken, AnalysisOptions? options = null,
        CancellationToken cancellationToken = default) =>
        QueryStorage(definitionToken, options ?? this.options, cancellationToken, StorageTraversal.Known);

    /// <summary>Ask only for whole-execution NoRead and NoWrite under the
    /// initialized-environment model of AnalyzeStorageEffects. At a fixed work
    /// limit these verdicts agree, absent timeouts or cancellation. If the
    /// ordinary traversal completes, this one completes with at least as much
    /// work left for CheckFirstAccess and the same in-body verdicts. Known calls
    /// can remain in Gaps, changing prefixes, contracts and completion status.
    /// Use AnalyzeStorageEffects when those observations matter.</summary>
    public StorageEffectSummary AnalyzeStorageAbsence(int definitionToken, AnalysisOptions? options = null,
        CancellationToken cancellationToken = default) =>
        QueryStorage(definitionToken, options ?? this.options, cancellationToken, StorageTraversal.Absence);

    /// <summary>Use the same initialized-environment observation, stopping at
    /// every call. Even a known callee remains a gap. No callees are decoded.</summary>
    public StorageEffectSummary AnalyzeLocalStorageEffects(int definitionToken, AnalysisOptions? options = null,
        CancellationToken cancellationToken = default) =>
        QueryStorage(definitionToken, options ?? this.options, cancellationToken, StorageTraversal.Local);

    private StorageQuery StorageImage =>
        new(source == null ? module : null, moduleError, implementationVersion, StorageCodeModel.ImplementationIL);

    private StorageEffectSummary QueryStorage(int definitionToken, AnalysisOptions options,
        CancellationToken cancellationToken, StorageTraversal traversal) =>
        StorageImage.Analyze(definitionToken, options, cancellationToken, traversal);
}
