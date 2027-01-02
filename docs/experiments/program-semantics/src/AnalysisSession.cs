using System.Diagnostics;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis.CSharp;

namespace Immutive.SemanticsAnalysis;

public sealed record AnalysisOptions(int WorkLimit = 50_000, TimeSpan? TimeLimit = null, bool TrustMathClamp = false)
{
    public static AnalysisOptions Interactive { get; } = new(2_000, TimeSpan.FromMilliseconds(100));
    public static AnalysisOptions Offline { get; } = new();
}

/// <summary>Common evidence for a snapshot and model. Complete applies only to
/// the specific relation exposed by each summary. It is not a property verdict.</summary>
public interface ISemanticSummary
{
    string Method { get; }
    bool Complete { get; }
    string? Reason { get; }
    string ExecutionAssumptions => Summary.Assumptions;
    /// <summary>Requires prior successful initialization of the whole environment.
    /// An empty list of individual types does not discharge this blanket assumption.</summary>
    bool RequiresInitializedEnvironment => false;
    /// <summary>Single-premise view. Throws if multiple initializations are required.</summary>
    TypeInitialization? RequiredInitialization => null;
    /// <summary>All successful type initializations assumed before entry.
    /// These are hypotheses, not claims about the reachability of the entry state.</summary>
    ImmutableArray<TypeInitialization> RequiredInitializations =>
        RequiredInitialization is { } single ? [single] : [];
    ImmutableArray<Dependency> Dependencies { get; }
}

/// <summary>Single-consumer analysis of a fixed compilation or implementation snapshot.</summary>
public sealed partial class AnalysisSession
{
    private readonly Source? source;
    private readonly IlModule? module;
    private readonly string? moduleError;
    private readonly IlModule? heapDependency;
    private readonly string? heapDependencyError;
    private readonly AnalysisOptions options;
    private enum Shape { Int32, Words, Predicate }
    private readonly Dictionary<(string Key, bool IL, Shape Format), Body> bodies = [];
    private readonly Dictionary<(string Key, bool IL), Summary> cache = [];
    private readonly Dictionary<(string Key, bool IL), Summary> previous = [];

    private readonly Dictionary<(string Key, bool IL), AffineSummary> affine = [];
    private readonly Dictionary<(string Key, bool IL), AffineSummary> previousAffine = [];

    private readonly Dictionary<(string Key, bool IL), WordSummary> words = [];
    private readonly Dictionary<(string Key, bool IL), WordSummary> previousWords = [];

    private readonly Dictionary<(string Key, bool IL), TerminationSummary> termination = [];
    private readonly Dictionary<(string Key, bool IL), TerminationSummary> previousTermination = [];

    private readonly Dictionary<(string Key, bool IL), PredicateSummary> predicates = [];
    private readonly Dictionary<(string Key, bool IL), PredicateSummary> previousPredicates = [];

    public int Reused { get; private set; }
    public int Computed { get; private set; }
    public int Retained => cache.Count + previous.Count + affine.Count + previousAffine.Count +
        words.Count + previousWords.Count + termination.Count + previousTermination.Count +
        predicates.Count + previousPredicates.Count + heaps.Count + previousHeaps.Count;

    /// <param name="source">Optional source compilation.</param>
    /// <param name="implementation">Primary IL image, also used by mixed source queries.</param>
    /// <param name="options">Default resource bounds and contracts.</param>
    /// <param name="heapDependency">Optional second implementation for IL-only heap queries.
    /// No other assembly is located or loaded. Both images are copied.</param>
    public AnalysisSession(CSharpCompilation? source = null, byte[]? implementation = null, AnalysisOptions? options = null,
        byte[]? heapDependency = null) : this(source, implementation, options, heapDependency, null) { }

    private AnalysisSession(CSharpCompilation? source, byte[]? implementation, AnalysisOptions? options,
        byte[]? dependency, AnalysisSession? previousSession)
    {
        this.options = options ?? AnalysisOptions.Offline;
        this.source = source == null ? null : new Source(source);
        (module, moduleError) = Snapshot(implementation, previousSession?.module);
        (heapDependency, heapDependencyError) = Snapshot(dependency, previousSession?.heapDependency);
    }

    private static (IlModule? Image, string? Error) Snapshot(byte[]? bytes, IlModule? prior)
    {
        if (bytes == null) return (null, null);
        try
        {
            return (prior != null && prior.Matches(bytes) ? prior : new IlModule(bytes), null);
        }
        catch (Exception ex) when (ex is BadImageFormatException or Unsupported or ArgumentException)
        {
            return (null, ex.Message);
        }
    }

    /// <summary>Replace the complete input snapshot. Omitted images, including the optional
    /// heap dependency, are removed. Revalidate on demand.</summary>
    public AnalysisSession Update(CSharpCompilation? source = null, byte[]? implementation = null,
        AnalysisOptions? options = null, byte[]? heapDependency = null)
    {
        var next = new AnalysisSession(source, implementation, options ?? this.options, heapDependency, this);
        if (next.options == this.options)
        {
            CarryHeaps(next, this.source?.IsSnapshot(source) ?? source == null);
            foreach (var pair in cache) next.previous.Add(pair.Key, pair.Value);
            foreach (var pair in words) next.previousWords.Add(pair.Key, pair.Value);
            foreach (var pair in predicates) next.previousPredicates.Add(pair.Key, pair.Value);
            foreach (var pair in termination) next.previousTermination.Add(pair.Key, pair.Value);
            foreach (var pair in affine) next.previousAffine.Add(pair.Key, pair.Value);
        }
        return next;
    }

    // Preparation is explicit and optional. Do the expensive binding on a host
    // worker before a deadline-bound query. This only caches the translated body.
    /// <summary>Bind one entry point without deriving facts. Uses caller cancellation, no query budget.</summary>
    public bool TryPrepareMethod(string method, out string? reason, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            GetBody(method, source == null, false, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            reason = null;
            return true;
        }
        catch (Exception error) when (error is Unsupported or BadImageFormatException or OverflowException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            reason = error.Message;
            return false;
        }
    }

    private Body GetBody(string key, bool il, bool external, CancellationToken token, Shape format = Shape.Int32)
    {
        if (!external && bodies.TryGetValue((key, il, format), out var known)) return known;
        bool word = format != Shape.Int32;
        bool predicate = format == Shape.Predicate;
        var body = il ? module?.Resolve(key, token, external, word, predicate: predicate)
                      : source?.Resolve(key, token, word, predicate);
        if (body == null) throw new Unsupported(il && moduleError != null ? moduleError : $"Missing implementation: {key}");
        return bodies[(key, il, format)] = body;
    }

    /// <summary>Queries source if present, otherwise IL. No arbitrary fallback for missing definitions.</summary>
    public Summary Analyze(string method, CancellationToken cancellationToken = default) =>
        Cached(method, cancellationToken, cache) ??
        Query(method, cancellationToken, cache, previous,
            (body, il, resolve, charge) => new Interpreter(body, resolve, charge, options.TrustMathClamp).Run(il),
            static (key, reason) => new Summary(key, reason));

    /// <summary>Exact modular coefficients for straight-line unchecked Int32 calculations.</summary>
    public AffineSummary AnalyzeAffine(string method, CancellationToken cancellationToken = default) =>
        Cached(method, cancellationToken, affine) ??
        Query(method, cancellationToken, affine, previousAffine, AffineSummary.Derive,
            static (key, reason) => new AffineSummary(key, reason));

    /// <summary>Guarded bit-vector expressions and ordered accesses for a homogeneous integer method.</summary>
    public WordSummary AnalyzeWords(string method, CancellationToken cancellationToken = default) =>
        Cached(method, cancellationToken, words) ??
        Query(method, cancellationToken, words, previousWords,
            (body, il, resolve, charge) => new WordInterpreter(body, resolve, charge).Run(il),
            static (key, reason) => new WordSummary(key, reason), format: Shape.Words);

    /// <summary>Derive true, false and overflow conditions for an acyclic static
    /// bool method with one by-value int, uint, long or ulong argument.</summary>
    public PredicateSummary AnalyzePredicate(string method, CancellationToken cancellationToken = default) =>
        Cached(method, cancellationToken, predicates) ??
        Query(method, cancellationToken, predicates, previousPredicates,
            (body, il, _, charge) => PredicateSummary.Derive(body, il, options, cancellationToken, charge),
            static (key, reason) => new PredicateSummary(key, reason), format: Shape.Predicate);

    /// <summary>As for AnalyzeWordsAfterInitialization, assume the declaring type
    /// has already initialized successfully. The obligation stays on every condition.
    /// Requires an IL-only leaf query. Never warms ordinary predicate queries.</summary>
    public PredicateSummary AnalyzePredicateAfterInitialization(string method, CancellationToken cancellationToken = default) =>
        Query<PredicateSummary>(method, cancellationToken, new(), new(),
            (body, il, _, charge) => PredicateSummary.Derive(body, il, options, cancellationToken, charge),
            static (key, reason) => new PredicateSummary(key, reason), format: Shape.Predicate, afterInitialization: true);

    /// <summary>Partition the inputs of a static int method with one by-value int parameter.
    /// Only leaf computations with empty stacks at backward jumps are supported.
    /// The complement of finite outcomes is reported only after convergence.</summary>
    public TerminationSummary AnalyzeTermination(string method, CancellationToken cancellationToken = default) =>
        Cached(method, cancellationToken, termination) ??
        Query(method, cancellationToken, termination, previousTermination,
            (body, il, _, charge) => TerminationSummary.Derive(body, il, options, cancellationToken, charge),
            static (key, reason) => new TerminationSummary(key, reason), format: Shape.Words);

    /// <summary>Analyze a leaf in an IL-only snapshot under the explicit assumption that
    /// the declaring type has already finished initialization successfully. This neither
    /// proves entry is possible nor models initialization effects. No session cache is used.</summary>
    public WordSummary AnalyzeWordsAfterInitialization(string method, CancellationToken cancellationToken = default) =>
        Query<WordSummary>(method, cancellationToken, new(), new(),
            (body, il, resolve, charge) => new WordInterpreter(body, resolve, charge).Run(il),
            static (key, reason) => new WordSummary(key, reason), format: Shape.Words, afterInitialization: true);

    // Repeated top-level queries need neither a call stack nor a resolver closure.
    // Retain the normal budget path for a deadline and all cross-snapshot checks.
    private T? Cached<T>(string method, CancellationToken token, Dictionary<(string Key, bool IL), T> current)
        where T : class
    {
        token.ThrowIfCancellationRequested();
        if (options.TimeLimit != null || !current.TryGetValue((method, source == null), out var hit))
            return null;
        Reused++;
        return hit;
    }

    private T Query<T>(string method, CancellationToken cancellationToken,
        Dictionary<(string Key, bool IL), T> cache, Dictionary<(string Key, bool IL), T> previous,
        Func<Body, bool, Func<Instruction, T>, Action<int>, T> derive, Func<string, string, T> unknown,
        Shape format = Shape.Int32, bool afterInitialization = false)
        where T : ISemanticSummary
    {
        var start = Stopwatch.GetTimestamp();
        // Forward deadlines to work done inside Roslyn. Charge still enforces
        // elapsed time during synchronous operations without a token boundary.
        using var timeout = options.TimeLimit is { TotalMilliseconds: > 0 and <= 4294967294 }
            ? CancellationTokenSource.CreateLinkedTokenSource(cancellationToken) : null;
        if (timeout != null) timeout.CancelAfter(options.TimeLimit!.Value);
        var queryToken = timeout?.Token ?? cancellationToken;
        long remaining = options.WorkLimit;
        var active = new HashSet<(string, bool)>();
        void Charge(int work)
        {
            queryToken.ThrowIfCancellationRequested();
            if ((remaining -= work) < 0) throw new Unsupported("Work limit");
            if (options.TimeLimit is { } limit && Stopwatch.GetElapsedTime(start) >= limit)
                throw new Unsupported("Time limit");
        }

        Body Load(string key, bool il, bool external = false)
        {
            Charge(1);
            // Conditional bodies must never warm an ordinary lookup or
            // discharge an initializer for a callee.
            if (afterInitialization)
            {
                if (!il || external || active.Count != 1)
                    throw new Unsupported("Requires an IL-only leaf query");
                var leaf = module?.Resolve(key, queryToken, words: true, afterInitialization: true,
                    predicate: format == Shape.Predicate)
                    ?? throw new Unsupported(moduleError ?? $"Missing implementation: {key}");
                Charge(0);
                return leaf;
            }
            var body = GetBody(key, il, external, queryToken, format);
            Charge(0);
            return body;
        }

        T Visit(string key, bool il)
        {
            Charge(1);
            if (cache.TryGetValue((key, il), out var hit))
            {
                Reused++;
                return hit;
            }
            if (active.Count >= 64 || !active.Add((key, il)))
                throw new Unsupported($"Recursion or call depth limit at {key}");
            var body = Load(key, il);
            if (previous.Remove((key, il), out var old) && old.Dependencies.All(d =>
                d.Kind switch
                {
                    EvidenceKind.IL => module?.Version == d.Version,
                    EvidenceKind.Source => Load(d.Method, false).Version == d.Version,
                    EvidenceKind.TrustedContract => options.TrustMathClamp && d == ClampContract.Evidence,
                    _ => false
                }))
            {
                active.Remove((key, il));
                Reused++;
                return cache[(key, il)] = old;
            }
            T Resolve(Instruction call)
            {
                bool external = call.Assembly != null;
                if (external && call.Assembly != module?.Identity)
                    throw new Unsupported($"Unresolved assembly at {call.Location}");
                string target = call.Target!;
                var implementation = Load(target, il || external, external);
                if (implementation.Kind != body.Kind ||
                    new string(implementation.ByRef.Select(r => r ? 'r' : 'v').ToArray()) != call.Shape)
                    throw new Unsupported($"Signature changed at {call.Location}");
                return Visit(target, il || external);
            }
            var result = derive(body, il, Resolve, Charge);
            Charge(0);
            active.Remove((key, il));
            Computed++;
            return cache[(key, il)] = result;
        }

        try { return Visit(method, source == null); }
        catch (OperationCanceledException) when (queryToken.IsCancellationRequested)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return unknown(method, "Time limit");
        }
        catch (Exception error) when (error is Unsupported or BadImageFormatException or OverflowException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return unknown(method, error.Message);
        }
    }
}
