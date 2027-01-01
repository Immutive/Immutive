using System.Collections.Immutable;
using System.Diagnostics;

namespace Immutive.SemanticsAnalysis;

public enum HeapModel { CSharp, ImplementationIL, Mixed }

/// <summary>One linked transformer per method in a fixed snapshot. Apply to an
/// explicit entry heap. A complete translation does not imply a successful query.</summary>
public sealed partial class HeapSummary : ISemanticSummary
{
    public const string Assumptions = Summary.Assumptions +
        " Sequential execution, valid typed heap and fixed runtime types, ordinary non-overlapping fields," +
        " no reflection, finalization or resource failures. C# checks assignment destinations before RHS." +
        " IL checks at each instruction. Static storage is supplied by the caller.";
    public string ExecutionAssumptions => Assumptions;
    public string Method { get; }
    public bool Complete => Reason == null;
    public string? Reason { get; }
    public HeapModel Model { get; }
    public ImmutableArray<Dependency> Dependencies { get; } = [];
    public ImmutableArray<string> Parameters { get; } = [];
    public string? ResultType => Body?.Result;

    internal int Depth { get; }
    internal HeapBody? Body { get; }
    internal ImmutableDictionary<int, HeapSummary> Calls { get; } = ImmutableDictionary<int, HeapSummary>.Empty;
    private readonly AnalysisOptions options;

    internal HeapSummary(string method, HeapModel model, string reason, AnalysisOptions options) =>
        (Method, Model, Reason, this.options) = (method, model, reason, options);

    internal HeapSummary(HeapBody body, bool il, Dictionary<int, HeapSummary> calls, AnalysisOptions options)
    {
        Depth = calls.Count == 0 ? 1 : 1 + calls.Values.Max(c => c.Depth);
        if (Depth > 64) throw new Unsupported("Call depth limit");
        Body = body;
        Method = body.Key;
        Parameters = [.. body.Parameters];
        this.options = options;
        Calls = calls.ToImmutableDictionary();
        Model = il ? HeapModel.ImplementationIL : calls.Values.Any(c => c.Model != HeapModel.CSharp)
            ? HeapModel.Mixed : HeapModel.CSharp;
        var dependencies = new HashSet<Dependency> { new(Method, body.Version, il ? EvidenceKind.IL : EvidenceKind.Source) };
        foreach (var callee in calls.Values) dependencies.UnionWith(callee.Dependencies);
        Dependencies = [.. dependencies];
    }

    public HeapResult Evaluate(HeapState state, params HeapValue[] arguments) =>
        Evaluate(state, arguments, options);

    public HeapResult Evaluate(HeapState state, HeapValue[] arguments, AnalysisOptions options,
        CancellationToken token = default) =>
        new HeapMachine(this, state, [.. arguments], new DecisionDiagram(options, token)).Evaluate();
}

public sealed partial class AnalysisSession
{
    // An Update starts with a fresh cache, even when the edited method's
    // signature survives. Class layout and constructor bodies are dependencies too.
    private readonly Dictionary<(string, bool), HeapSummary> heaps = [];

    public HeapSummary AnalyzeHeap(string method, CancellationToken cancellationToken = default)
    {
        var start = Stopwatch.GetTimestamp();
        int remaining = options.WorkLimit;
        var active = new HashSet<(string, bool)>();
        void Charge(int work)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (remaining < work) throw new Unsupported("Work limit");
            remaining -= work;
            if (options.TimeLimit is { } limit && Stopwatch.GetElapsedTime(start) >= limit)
                throw new Unsupported("Time limit");
        }

        HeapSummary Visit(string key, bool il, bool external = false)
        {
            Charge(1);
            // A cached internal IL call does not establish public accessibility.
            if (!external && heaps.TryGetValue((key, il), out var cached))
            {
                Reused++;
                return cached;
            }
            if (active.Count >= 64 || !active.Add((key, il)))
                throw new Unsupported($"Recursive call or depth limit at {key}");
            var body = (il ? module?.ResolveHeap(key, cancellationToken, external) :
                source?.ResolveHeap(key, module?.Identity, cancellationToken))
                ?? throw new Unsupported(il && moduleError != null ? moduleError : $"Missing implementation: {key}");
            Charge(body.Code.Length);
            if (source != null && body.DeclaredTypes?.Any(source.Declares) == true)
                throw new Unsupported($"Ambiguous heap type across source and IL at {key}");
            if (external && heaps.TryGetValue((key, il), out cached))
            {
                active.Remove((key, il));
                Reused++;
                return cached;
            }

            var calls = new Dictionary<int, HeapSummary>();
            for (int i = 0; i < body.Code.Length; i++)
            {
                var call = body.Code[i];
                if (call.Op != HeapOp.Call) continue;
                bool remote = call.Assembly != null;
                if (remote && module?.Identity != call.Assembly)
                    throw new Unsupported($"Unresolved assembly at {call.Site}");
                var child = Visit(call.Name!, il || remote, remote);
                if (child.ResultType != call.Type || !child.Parameters.SequenceEqual(call.Parameters!))
                    throw new Unsupported($"Changed target signature at {call.Site}");
                Charge(child.Dependencies.Length);
                calls.Add(i, child);
            }
            var result = new HeapSummary(body, il, calls, options);
            Charge(0);
            active.Remove((key, il));
            Computed++;
            return heaps[(key, il)] = result;
        }

        try { return Visit(method, source == null); }
        catch (Exception e) when (e is Unsupported or BadImageFormatException or OverflowException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return new(method, source == null ? HeapModel.ImplementationIL : HeapModel.CSharp, e.Message, options);
        }
    }
}
