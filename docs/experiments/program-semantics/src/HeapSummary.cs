using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.Json;

namespace Immutive.SemanticsAnalysis;

public enum HeapModel { CSharp, ImplementationIL, Mixed }

/// <summary>One linked transformer per method in a fixed snapshot. Apply to an
/// explicit entry heap. A complete translation does not imply a successful query.</summary>
public sealed partial class HeapSummary : ISemanticSummary
{
    public const string Assumptions = Summary.Assumptions +
        " Trusted, mutually compatible and verifiable Roslyn images under exact assembly binding when present." +
        " Standard platform semantics under full trust, including unrestricted entry to each modeled body." +
        " Sequential execution, valid typed heap and fixed runtime types, ordinary non-overlapping fields," +
        " no reflection, finalization or resource failures. C# checks assignment destinations before RHS." +
        " C# allocates class instances before constructor arguments. IL checks and allocates at each instruction." +
        " Instance entries check the receiver after argument evaluation. Calls within translated bodies are nonvirtual. An explicit sealed override entry selects only that body." +
        " A declaration does not establish the existence of a concrete receiver." +
        " Boolean cells use 0 or 1. Enum fields use sign- or zero-extended values, with UInt32 passed as Int32 bits." +
        " Double results describe the source of the value only, without a guarantee about NaN bits." +
        " Strings are opaque entry identities. Distinct identities can have equal contents." +
        " Static storage is supplied by the caller. Comparisons require a common type and field schema:" +
        " equal names identify matching runtime types and declarations on both sides.";
    public string ExecutionAssumptions => Assumptions;
    /// <summary>Canonical declaration signature on success.</summary>
    public string Method { get; }
    /// <summary>Exact runtime class of a non-null receiver when requested with AnalyzeHeapOn.</summary>
    public string? RuntimeReceiverType { get; }
    /// <summary>An explicit instance entry models a null-checked invocation
    /// with the receiver at argument zero. Other arguments are pre-evaluated.</summary>
    public bool IsInstance => Body?.Instance == true;
    /// <summary>Image-local MethodDef token. Use the IL dependency for Method
    /// to identify the image, which can be the dependency for a base declaration.</summary>
    public int? DefinitionToken => Body?.DefinitionToken;
    /// <summary>All listed initializers must already have completed successfully.
    /// Includes types mentioned only by signatures and untaken branches.</summary>
    public ImmutableArray<TypeInitialization> RequiredInitializations { get; } = [];
    /// <summary>Throws when more than one initialization is required.</summary>
    public TypeInitialization? RequiredInitialization => RequiredInitializations.SingleOrDefault();
    public bool Complete => Reason == null;
    public string? Reason { get; }
    public HeapModel Model { get; }
    public ImmutableArray<Dependency> Dependencies { get; } = [];
    public ImmutableArray<string> Parameters { get; } = [];
    /// <summary>Boolean results use HeapValue.Int(0) or HeapValue.Int(1).
    /// A double result supports effects and read paths. Evaluating a
    /// concrete double read returns Unknown.</summary>
    public string? ResultType => Body?.Result == "<bool>" ? "bool" : Body?.Result;

    // Include the caller's class evidence when applying a base-class
    // transformer to a derived instance. No global search for subtypes.
    internal ImmutableDictionary<string, HeapClass> Classes { get; } = ImmutableDictionary<string, HeapClass>.Empty;
    internal bool Recursive { get; }
    internal int Depth { get; }
    internal HeapBody? Body { get; }
    internal ImmutableDictionary<int, HeapSummary> Calls { get; } = ImmutableDictionary<int, HeapSummary>.Empty;
    internal AnalysisOptions Options { get; }

    internal HeapSummary(string method, HeapModel model, string reason, AnalysisOptions options) =>
        (Method, Model, Reason, Options) = (method, model, reason, options);

    internal HeapSummary(HeapBody body, bool il, Dictionary<int, HeapSummary> calls, AnalysisOptions options,
        IEnumerable<TypeInitialization> initializations, string? implementationVersion, Action<int> charge)
    {
        // Premises flow from callee to caller. Never mutate a cached child
        // with the assumptions of an unrelated caller or sibling.
        var required = new HashSet<TypeInitialization>(initializations);
        foreach (var child in calls.Values)
        {
            charge(child.RequiredInitializations.Length);
            required.UnionWith(child.RequiredInitializations);
        }
        RequiredInitializations = [.. required.OrderBy(t => t.TypeName, StringComparer.Ordinal)];
        Depth = calls.Count == 0 ? 1 : 1 + calls.Values.Max(c => c.Depth);
        if (Depth > 64) throw new Unsupported("Call depth limit");
        Recursive = body.Code.Any(op => op.Op == HeapOp.Recur);
        Body = body;
        Method = body.Key;
        Parameters = [.. body.Parameters];
        Options = options;
        Calls = calls.ToImmutableDictionary();
        Model = il ? HeapModel.ImplementationIL : body.ExternalTypes != null || calls.Values.Any(c => c.Model != HeapModel.CSharp)
            ? HeapModel.Mixed : HeapModel.CSharp;
        var dependencies = new HashSet<Dependency> { new(Method, body.Version, il ? EvidenceKind.IL : EvidenceKind.Source) };
        if (body.ExternalTypes != null)
            foreach (var name in body.ExternalTypes)
                dependencies.Add(new(name, implementationVersion!, EvidenceKind.ImplementationType));
        foreach (var initialization in RequiredInitializations)
            dependencies.Add(new(initialization.TypeName + ".cctor", initialization.Version, EvidenceKind.AssumedInitialization));
        foreach (var callee in calls.Values) dependencies.UnionWith(callee.Dependencies);
        var schema = ImmutableDictionary.CreateBuilder<string, HeapClass>();
        if (body.Classes != null)
            foreach (var type in body.Classes) Include(type, schema, dependencies, charge);
        foreach (var child in calls.Values)
            foreach (var type in child.Classes.Values) Include(type, schema, dependencies, charge);
        Classes = schema.ToImmutable();
        Dependencies = [.. dependencies];
    }

    // A client view shares the immutable body and callees. Adding class
    // evidence must not re-expand the transitive dependencies of every call.
    internal HeapSummary(HeapSummary entry, string version, HeapClass[]? receiver, HeapClass[]? additional,
        HashSet<TypeInitialization>? required, Action<int> charge)
    {
        Body = entry.Body;
        Method = entry.Method;
        Model = entry.Model;
        Options = entry.Options;
        Calls = entry.Calls;
        Depth = entry.Depth;
        Recursive = entry.Recursive;
        Parameters = entry.Parameters;
        RequiredInitializations = required == null ? entry.RequiredInitializations :
            [.. required.OrderBy(t => t.TypeName, StringComparer.Ordinal)];
        var dependencies = entry.Dependencies.ToHashSet();
        foreach (var initialization in RequiredInitializations)
            dependencies.Add(new(initialization.TypeName + ".cctor", initialization.Version, EvidenceKind.AssumedInitialization));
        var schema = entry.Classes.ToBuilder();
        if (receiver != null)
        {
            RuntimeReceiverType = receiver[0].Name;
            dependencies.Add(new(RuntimeReceiverType, version, EvidenceKind.ImplementationType));
            foreach (var type in receiver) Include(type, schema, dependencies, charge);
        }
        if (additional != null)
            foreach (var type in additional) Include(type, schema, dependencies, charge, version);
        Classes = schema.ToImmutable();
        Dependencies = [.. dependencies];
    }

    private static void Include(HeapClass type, ImmutableDictionary<string, HeapClass>.Builder schema,
        HashSet<Dependency> dependencies, Action<int> charge, string? primaryVersion = null)
    {
        charge(1);
        if (schema.TryGetValue(type.Name, out var prior) && prior != type)
            throw new Unsupported($"Conflicting class declarations for {type.Name}");
        if ((type.ImportedVersion ?? primaryVersion) is { } version)
            dependencies.Add(new(type.Name, version, EvidenceKind.ImplementationType));
        schema[type.Name] = type;
    }

    public HeapResult Evaluate(HeapState state, params HeapValue[] arguments) =>
        Evaluate(state, arguments, Options);

    public HeapResult Evaluate(HeapState state, HeapValue[] arguments, AnalysisOptions options,
        CancellationToken token = default) =>
        new HeapMachine(this, state, [.. arguments], new DecisionDiagram(options, token)).Evaluate();
}

public sealed partial class AnalysisSession
{
    private readonly record struct HeapLookup(string Method, bool IL, string? Initialized, bool Collect, bool InDependency,
        bool OverrideEntry);
    private readonly Dictionary<HeapLookup, HeapSummary> heaps = [];
    private readonly Dictionary<HeapLookup, HeapSummary> previousHeaps = [];

    // One generation. An unchanged image can still collide with a newly
    // introduced source type. A purely local source closure needs no image.
    private void CarryHeaps(AnalysisSession next, bool sameSource)
    {
        bool sameImage = ReferenceEquals(module, next.module) &&
            ReferenceEquals(heapDependency, next.heapDependency);
        var destination = sameSource ? next.heaps : next.previousHeaps;
        foreach (var pair in heaps)
            if (sameImage || pair.Value.Model == HeapModel.CSharp)
                destination.Add(pair.Key, pair.Value);
        if (sameSource)
            foreach (var pair in heapAliases)
                if (next.heaps.ContainsKey(pair.Value)) next.heapAliases.Add(pair.Key, pair.Value);
    }

    // Store bare-name aliases only after checking uniqueness in this snapshot.
    private readonly Dictionary<HeapLookup, HeapLookup> heapAliases = [];

    // Permit an identity return continuation only. Debug IL can spill the
    // result and branch to a shared epilogue. Reject any intervening action.
    private static bool TailReturn(HeapInstruction[] code, int pc, Action<int> charge)
    {
        int? saved = null;
        while (pc < code.Length)
        {
            charge(1);
            var step = code[pc++];
            switch (step.Op)
            {
                case HeapOp.Nop: break;
                case HeapOp.Branch when step.Index >= pc: pc = step.Index; break;
                case HeapOp.StoreLocal when saved == null: saved = step.Index; break;
                case HeapOp.Local when saved == step.Index: saved = null; break;
                case HeapOp.Return: return saved == null;
                default: return false;
            }
        }
        return false;
    }

    /// <summary>Analyze a unique name or an exact signature such as N.C.F(N.Box,int[],ref int).
    /// An instance selector names the nonvirtual declaration, including on an
    /// abstract base. Point evaluation needs evidence of a concrete receiver.</summary>
    public HeapSummary AnalyzeHeap(string method, CancellationToken cancellationToken = default) =>
        AnalyzeHeap(method, default, cancellationToken);

    /// <summary>Supply extra concrete primary-image classes for point queries in IL-only sessions.
    /// The list provides evidence and does not restrict possible values.</summary>
    [OverloadResolutionPriority(-1)]
    public HeapSummary AnalyzeHeap(string method, ImmutableArray<string> runtimeTypes,
        CancellationToken cancellationToken = default) =>
        LinkHeap(method, afterInitialization: false, cancellationToken, runtimeTypes);

    /// <summary>IL only. Assume successful initialization of the entry type
    /// before the supplied state. Other types and module initializers are not covered.</summary>
    public HeapSummary AnalyzeHeapAfterInitialization(string method, CancellationToken cancellationToken = default) =>
        AnalyzeHeapAfterInitialization(method, default, cancellationToken);

    /// <summary>Include additional runtime classes under the same entry-only premise.</summary>
    [OverloadResolutionPriority(-1)]
    public HeapSummary AnalyzeHeapAfterInitialization(string method, ImmutableArray<string> runtimeTypes,
        CancellationToken cancellationToken = default) =>
        LinkHeap(method, afterInitialization: true, cancellationToken, runtimeTypes);

    /// <summary>Implementation IL only. Infer a conservative set of types that
    /// must be assumed initialized before entry. Check RequiredInitializations
    /// before using the transformer. A successful translation does not show that
    /// these initializers terminate, succeed or can all have completed together.</summary>
    public HeapSummary AnalyzeHeapAssumingInitializedTypes(string method, CancellationToken cancellationToken = default) =>
        AnalyzeHeapAssumingInitializedTypes(method, default, cancellationToken);

    /// <summary>Include runtime classes and collect prerequisites for their full base chains.</summary>
    [OverloadResolutionPriority(-1)]
    public HeapSummary AnalyzeHeapAssumingInitializedTypes(string method, ImmutableArray<string> runtimeTypes,
        CancellationToken cancellationToken = default) =>
        LinkHeap(method, afterInitialization: false, cancellationToken, runtimeTypes, collect: true);

    /// <summary>Analyze an IL method marked virtual with slot reuse on a
    /// sealed class. This models entry to the named body with a null check.
    /// It does not identify a base slot, resolve a caller, or infer the
    /// runtime type of another object.</summary>
    public HeapSummary AnalyzeHeapOverride(string method, CancellationToken cancellationToken = default) =>
        AnalyzeHeapOverride(method, default, cancellationToken);

    /// <summary>Supply additional class evidence for values read from the entry heap.</summary>
    [OverloadResolutionPriority(-1)]
    public HeapSummary AnalyzeHeapOverride(string method, ImmutableArray<string> runtimeTypes,
        CancellationToken cancellationToken = default) =>
        LinkHeap(method, false, cancellationToken, runtimeTypes, overrideEntry: true);

    /// <summary>Analyze the same override assuming prior successful initialization
    /// of all types reported by RequiredInitializations.</summary>
    public HeapSummary AnalyzeHeapOverrideAssumingInitializedTypes(string method, CancellationToken cancellationToken = default) =>
        AnalyzeHeapOverrideAssumingInitializedTypes(method, default, cancellationToken);

    /// <summary>Include the prerequisites of additional runtime types.</summary>
    [OverloadResolutionPriority(-1)]
    public HeapSummary AnalyzeHeapOverrideAssumingInitializedTypes(string method, ImmutableArray<string> runtimeTypes,
        CancellationToken cancellationToken = default) =>
        LinkHeap(method, false, cancellationToken, runtimeTypes, collect: true, overrideEntry: true);

    /// <summary>Apply a nonvirtual IL declaration to one exact runtime class in the primary image.
    /// The selector names the declaring class, possibly a base in the dependency.
    /// This selects a body without asserting accessibility at any particular call site.
    /// A null invocation still faults.</summary>
    public HeapSummary AnalyzeHeapOn(string method, string receiverType, CancellationToken cancellationToken = default) =>
        AnalyzeHeapOn(method, receiverType, default, cancellationToken);

    /// <summary>Include runtime classes while retaining the exact receiver check.</summary>
    [OverloadResolutionPriority(-1)]
    public HeapSummary AnalyzeHeapOn(string method, string receiverType, ImmutableArray<string> runtimeTypes,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(receiverType);
        return LinkHeap(method, false, cancellationToken, runtimeTypes, receiverType: receiverType);
    }

    /// <summary>Apply the same declaration assuming prior successful initialization
    /// of the types reported for the body and exact receiver.</summary>
    public HeapSummary AnalyzeHeapOnAssumingInitializedTypes(string method, string receiverType,
        CancellationToken cancellationToken = default) =>
        AnalyzeHeapOnAssumingInitializedTypes(method, receiverType, default, cancellationToken);

    /// <summary>Include additional runtime evidence and its initialization prerequisites.
    /// Additional classes cannot justify the receiver or select a declaration.</summary>
    [OverloadResolutionPriority(-1)]
    public HeapSummary AnalyzeHeapOnAssumingInitializedTypes(string method, string receiverType,
        ImmutableArray<string> runtimeTypes, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(receiverType);
        return LinkHeap(method, false, cancellationToken, runtimeTypes, collect: true, receiverType: receiverType);
    }

    private HeapSummary LinkHeap(string method, bool afterInitialization, CancellationToken cancellationToken,
        ImmutableArray<string> runtimeTypes, bool collect = false, string? receiverType = null,
        bool overrideEntry = false)
    {
        ArgumentNullException.ThrowIfNull(method);
        var budget = new AnalysisBudget(options, cancellationToken);
        void Charge(int work) => budget.Charge(work);
        var active = new HashSet<HeapLookup>();
        TypeInitialization? assumption = null;

        HeapSummary Visit(string key, bool il, bool external = false, bool inDependency = false)
        {
            Charge(1);
            var image = inDependency ? heapDependency : module;
            var request = new HeapLookup(key, il, assumption?.TypeName, collect, inDependency,
                overrideEntry && active.Count == 0);
            // A cached internal IL call does not establish public accessibility.
            if (!external && heaps.TryGetValue(heapAliases.GetValueOrDefault(request, request), out var cached))
            {
                Reused++;
                return cached;
            }
            if (active.Count >= 64) throw new Unsupported($"Call depth limit at {key}");
            HashSet<TypeInitialization>? local = collect ? [] : null;
            var body = (il ? image?.ResolveHeap(key, cancellationToken, external,
                    inDependency ? null : assumption?.TypeName, Charge,
                    requireInitializer: afterInitialization && active.Count == 0, prerequisites: local,
                    dependency: inDependency ? null : heapDependency, primary: inDependency ? module : null,
                    overrideEntry: request.OverrideEntry) :
                source?.ResolveHeap(key, module?.Identity, cancellationToken, Charge))
                ?? throw new Unsupported(il && moduleError != null ? moduleError : $"Missing implementation: {key}");
            var binding = request with { Method = body.Key };
            if (!active.Add(binding)) throw new Unsupported($"Recursive call at {body.Key}");
            Charge(body.Code.Length);
            body.CheckScalarReads();
            // Repeated newobj sites can share one descriptor. Account for
            // every expansion before serializing the source snapshot.
            foreach (var instruction in body.Code)
                if (instruction.Op is HeapOp.NewObject or HeapOp.InitializeObject)
                {
                    Charge(instruction.Parameters?.Length ?? 0);
                    Charge(instruction.Initializations?.Length ?? 0);
                }
            // Rebinding also rechecks constructors, layout and visibility.
            // Compare the entire transformer before trusting an old version.
            bool sameBody = previousHeaps.TryGetValue(binding, out var prior) &&
                body.SameTranslation(prior.Body!); // Lookup includes the mode and the assumed entry type.
            if (!il)
            {
                if (body.ExternalTypes != null)
                {
                    if (module == null) throw new Unsupported("Missing implementation types");
                    module.CheckHeapTypes(body.ExternalTypes, cancellationToken, Charge);
                }
                string version = sameBody ? prior!.Body!.Version :
                    Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(body)));
                body = body with { Version = version };
            }
            if (source != null && body.DeclaredTypes?.Any(source.Declares) == true)
                throw new Unsupported($"Ambiguous heap type across source and IL at {key}");
            if (heaps.TryGetValue(binding, out cached))
            {
                if (cached.DefinitionToken != body.DefinitionToken)
                    throw new Unsupported($"Changed target definition at {key}");
                active.Remove(binding);
                if (request != binding) heapAliases[request] = binding;
                Reused++;
                return cached;
            }

            var calls = new Dictionary<int, HeapSummary>();
            for (int i = 0; i < body.Code.Length; i++)
            {
                var call = body.Code[i];
                if (call.Op != HeapOp.Call) continue;
                bool remote = call.Assembly != null;
                // The source boundary has its own accessibility rules. A MemberRef
                // from IL was checked in the referring reader before cache lookup.
                if (remote && (inDependency || (il ? heapDependency : module)?.Identity != call.Assembly))
                    throw new Unsupported($"Unresolved assembly at {call.Site}");
                bool instance = call.Dispatch != HeapDispatch.Static;
                string target = HeapKey.Format(call.Name!, call.Parameters!, instance);
                if (!remote && target == body.Key)
                {
                    if (call.DefinitionToken != body.DefinitionToken || body.Result != call.Type ||
                        body.Parameters.Contains("ref int") || body.Parameters.All(t => t == "int") ||
                        !TailReturn(body.Code, i + 1, Charge))
                        throw new Unsupported($"Unsupported recursive call at {call.Site}");
                    body.Code[i] = call with { Op = HeapOp.Recur };
                    continue;
                }
                var child = Visit(target, il || remote, external: !il && remote,
                    inDependency: inDependency || il && remote);
                if (il && child.DefinitionToken != call.DefinitionToken)
                    throw new Unsupported($"Changed target definition at {call.Site}");
                if (child.IsInstance != instance || child.Body!.Result != call.Type || !child.Parameters.SequenceEqual(call.Parameters!))
                    throw new Unsupported($"Changed target signature at {call.Site}");
                Charge(child.Dependencies.Length);
                calls.Add(i, child);
            }
            // A caller can retain its own source version while a callee
            // changes. Reuse the linked summary only with identical children.
            bool reuse = sameBody && calls.Count == prior!.Calls.Count &&
                calls.All(pair => ReferenceEquals(prior.Calls.GetValueOrDefault(pair.Key), pair.Value));
            IEnumerable<TypeInitialization> premises = local != null ? local :
                assumption == null || inDependency ? [] : [assumption];
            var result = reuse ? prior! : new HeapSummary(body, il, calls, options, premises, module?.Version, Charge);
            Charge(0);
            previousHeaps.Remove(binding);
            active.Remove(binding);
            if (request != binding) heapAliases[request] = binding;
            if (reuse) Reused++;
            else Computed++;
            return heaps[binding] = result;
        }

        try
        {
            Charge(0);
            if (heapDependencyError != null) throw new Unsupported(heapDependencyError);
            if (heapDependency != null && (source != null || module == null || module.Identity == heapDependency.Identity))
                throw new Unsupported("Expected two distinct implementation images in an IL-only session");
            if (overrideEntry && (source != null || module == null))
                throw new Unsupported("Expected an IL-only sealed override");
            if (collect && (source != null || module == null))
                throw new Unsupported("Expected an IL-only session for type initialization assumptions");
            if (afterInitialization)
            {
                if (source != null || module == null)
                    throw new Unsupported("Expected an IL-only session for a type initialization assumption");
                assumption = new(module.Identity, HeapKey.Parse(method).Owner, module.Version);
            }
            bool more = !runtimeTypes.IsDefaultOrEmpty;
            if ((receiverType != null || more) && (source != null || module == null))
                throw new Unsupported("Expected an IL-only session for runtime type evidence");
            // Select the image by the declaration on this receiver's own chain.
            // A missing method in one image must never trigger a search of the
            // other. Keep receiver prerequisites out of cached declarations.
            HeapClass[]? chain = null;
            HashSet<TypeInitialization>? required = collect && (receiverType != null || more) ? [] : null;
            bool inDependency = false;
            if (receiverType != null)
            {
                var selector = HeapKey.Parse(method);
                if (!selector.Instance) throw new Unsupported("Expected an instance method");
                chain = module!.ResolveHeapReceiver(receiverType, cancellationToken, Charge, heapDependency, required);
                var owner = chain.FirstOrDefault(t => t.Name == selector.Owner)
                    ?? throw new Unsupported($"Receiver {receiverType} does not inherit {selector.Owner}");
                inDependency = owner.ImportedVersion != null;
            }
            var entry = Visit(method, source == null, inDependency: inDependency);
            // A nonvirtual body also describes calls through an abstract base.
            // Receiver() checks the concrete class at evaluation. Translation
            // alone never establishes that a non-null instance exists.
            if (!more && chain == null) return entry;

            // Derive a query-specific view. Keep both the declaration and
            // every cached callee free of this client's evidence and premises.
            Charge(entry.Dependencies.Length);
            required?.UnionWith(entry.RequiredInitializations);
            var extra = more ? module!.ResolveHeapTypes(runtimeTypes, cancellationToken, Charge,
                heapDependency, assumption?.TypeName, required) : null;
            var bound = new HeapSummary(entry, module!.Version, chain, extra, required, Charge);
            Charge(0);
            return bound;
        }
        catch (Exception e) when (e is Unsupported or BadImageFormatException or OverflowException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return new(method, source == null ? HeapModel.ImplementationIL : HeapModel.CSharp, e.Message, options);
        }
    }
}
