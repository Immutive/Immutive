using System.Diagnostics;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis.CSharp;

namespace Immutive.SemanticsAnalysis;

public sealed record AnalysisOptions(int WorkLimit = 50_000, TimeSpan? TimeLimit = null, bool TrustMathClamp = false)
{
    public static AnalysisOptions Interactive { get; } = new(2_000, TimeSpan.FromMilliseconds(100));
    public static AnalysisOptions Offline { get; } = new();
}

internal interface IConclusion
{
    ImmutableArray<Dependency> Dependencies { get; }
}

/// <summary>Single-consumer analysis of a fixed compilation and/or a single implementation image.</summary>
public sealed class AnalysisSession
{
    private readonly Source? source;
    private readonly IlModule? module;
    private readonly string? moduleError;
    private readonly AnalysisOptions options;
    private readonly Dictionary<(string Key, bool IL), Body> bodies = [];
    private readonly Dictionary<(string Key, bool IL), Summary> cache = [];
    private readonly Dictionary<(string Key, bool IL), Summary> previous = [];

    private readonly Dictionary<(string Key, bool IL), AffineSummary> affine = [];
    private readonly Dictionary<(string Key, bool IL), AffineSummary> previousAffine = [];

    public int Reused { get; private set; }
    public int Computed { get; private set; }
    public int Retained => cache.Count + previous.Count + affine.Count + previousAffine.Count;

    public AnalysisSession(CSharpCompilation? source = null, byte[]? implementation = null, AnalysisOptions? options = null)
    {
        this.options = options ?? AnalysisOptions.Offline;
        this.source = source == null ? null : new Source(source);
        if (implementation != null)
        {
            try { module = new IlModule(implementation); }
            catch (Exception ex) when (ex is BadImageFormatException or Unsupported or ArgumentException)
            {
                moduleError = ex.Message;
            }
        }
    }

    /// <summary>Replace the complete input snapshot. Omitted images are removed. Revalidate on demand.</summary>
    public AnalysisSession Update(CSharpCompilation? source = null, byte[]? implementation = null,
        AnalysisOptions? options = null)
    {
        var next = new AnalysisSession(source, implementation, options ?? this.options);
        if (next.options == this.options)
        {
            foreach (var pair in cache) next.previous.Add(pair.Key, pair.Value);
            foreach (var pair in affine) next.previousAffine.Add(pair.Key, pair.Value);
        }
        return next;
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
        Func<Body, bool, Func<Instruction, T>, Action<int>, T> derive, Func<string, string, T> unknown)
        where T : IConclusion
    {
        var start = Stopwatch.GetTimestamp();
        long remaining = options.WorkLimit;
        var active = new HashSet<(string, bool)>();
        void Charge(int work)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if ((remaining -= work) < 0) throw new Unsupported("Work limit");
            if (options.TimeLimit is { } limit && Stopwatch.GetElapsedTime(start) >= limit)
                throw new Unsupported("Time limit");
        }

        Body Load(string key, bool il, bool external = false)
        {
            Charge(1);
            if (!external && bodies.TryGetValue((key, il), out var known)) return known;
            var body = il ? module?.Resolve(key, cancellationToken, external) : source?.Resolve(key, cancellationToken);
            if (body == null) throw new Unsupported(il && moduleError != null ? moduleError : $"Missing implementation: {key}");
            Charge(0);
            bodies[(key, il)] = body;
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
                if (new string(implementation.ByRef.Select(r => r ? 'r' : 'v').ToArray()) != call.Shape)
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
        catch (Exception error) when (error is Unsupported or BadImageFormatException or OverflowException)
        {
            return unknown(method, error.Message);
        }
    }
}
