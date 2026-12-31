using System.Diagnostics;
using Microsoft.CodeAnalysis.CSharp;

namespace Immutive.SemanticsAnalysis;

public sealed record AnalysisOptions(int WorkLimit = 50_000, TimeSpan? TimeLimit = null, bool TrustMathClamp = false)
{
    public static AnalysisOptions Interactive { get; } = new(2_000, TimeSpan.FromMilliseconds(100));
    public static AnalysisOptions Offline { get; } = new();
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

    public int Reused { get; private set; }
    public int Computed { get; private set; }
    public int Retained => cache.Count + previous.Count;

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
            foreach (var pair in cache) next.previous.Add(pair.Key, pair.Value);
        return next;
    }

    /// <summary>Queries source if present, otherwise IL. No arbitrary fallback for missing definitions.</summary>
    public Summary Analyze(string method, CancellationToken cancellationToken = default)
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

        Summary Visit(string key, bool il)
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
            Summary Resolve(Instruction call)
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
            var result = new Interpreter(body, Resolve, Charge, options.TrustMathClamp).Run(il);
            Charge(0);
            active.Remove((key, il));
            Computed++;
            return cache[(key, il)] = result;
        }

        try { return Visit(method, source == null); }
        catch (Exception error) when (error is Unsupported or BadImageFormatException or OverflowException)
        {
            return new(method, error.Message);
        }
    }
}
