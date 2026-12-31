using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using System.Collections.Concurrent;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;

namespace Immutive.Purity;

internal enum Selection { Unspecified, Pure, Impure, Conflict }

// One immutable set of marker symbols per consumer. No default flows across
// assembly boundaries. An exclusion changes the obligations of the caller.
internal sealed class Contracts
{
    private readonly IAssemblySymbol assembly;
    private readonly INamedTypeSymbol? pure;
    private readonly INamedTypeSymbol? impure;
    private readonly INamedTypeSymbol? immutable;
    private readonly INamedTypeSymbol? mutable;
    private readonly bool immutableByDefault;
    public bool PureByDefault { get; }

    // A compilation has one Contracts instance. The cross-file cache
    // retains only models from this snapshot. Never cache a caller's
    // inputs, stack or remaining analysis budget.
    private ConcurrentDictionary<SyntaxTree, SemanticModel>? helpers;
    private int treeCount;

    internal SemanticModel Model(Compilation compilation, SyntaxTree tree)
    {
        var models = LazyInitializer.EnsureInitialized(ref helpers,
            static () => new ConcurrentDictionary<SyntaxTree, SemanticModel>())!;
        if (models.TryGetValue(tree, out var cached) && cached.Compilation == compilation) return cached;
        var model = compilation.GetSemanticModel(tree);
        if (Volatile.Read(ref treeCount) < 128)
        {
            lock (models)
            {
                if (treeCount < 128 && models.TryAdd(tree, model)) ++treeCount;
            }
        }
        return model;
    }

    private sealed class Reachability(SyntaxNode syntax, bool iteration, bool dead)
    {
        internal readonly SyntaxNode Syntax = syntax;
        internal readonly bool Iteration = iteration;
        internal readonly bool Dead = dead;
    }

    private Reachability?[]? reachability;

    // Statement entry and loop continuation are different questions.
    // Cache the answer only, never a flow graph or a diagnostic. A collision
    // on this bounded table just means doing the control-flow query again.
    internal bool Unreachable(SemanticModel model, StatementSyntax statement,
        CancellationToken token, bool iteration = false)
    {
        token.ThrowIfCancellationRequested();
        var slots = LazyInitializer.EnsureInitialized(ref reachability, static () => new Reachability?[1024])!;
        int slot = (RuntimeHelpers.GetHashCode(statement) ^ (iteration ? 1 : 0)) & (slots.Length - 1);
        var cached = Volatile.Read(ref slots[slot]);
        if (cached != null && cached.Iteration == iteration && ReferenceEquals(cached.Syntax, statement)) return cached.Dead;
        var flow = model.AnalyzeControlFlow(statement, statement);
        bool dead = flow is { Succeeded: true } && (iteration
            ? !flow.EndPointIsReachable && !flow.ExitPoints.Any(p => p is ContinueStatementSyntax)
            : !flow.StartPointIsReachable);
        Volatile.Write(ref slots[slot], new Reachability(statement, iteration, dead));
        return dead;
    }

    // Successful primitive-only proofs. One immutable entry per kind in
    // this compilation. Races can lose a hit but never mix cost and symbol.
    internal sealed class Proof<T>(T symbol, int cost) where T : class, ISymbol
    {
        internal readonly T Symbol = symbol;
        internal readonly int Cost = cost;
    }

    internal volatile Proof<IMethodSymbol>? ScalarHelper;
    internal volatile Proof<INamedTypeSymbol>? ScalarStorage;

    private IPropertySymbol? lastStorage;

    internal IPropertySymbol? LastStorage
    {
        get => Volatile.Read(ref lastStorage);
        set => Volatile.Write(ref lastStorage, value);
    }

    // Keep at most the last referenced snapshot at each of the three allowed
    // edges. A racing miss can bind the same source twice, never another
    // project's policy or model. Inspection state stays local to each call.
    private ProjectBinding? lastProject;

    internal ProjectBinding Project(Compilation source)
    {
        var cached = Volatile.Read(ref lastProject);
        if (cached != null && ReferenceEquals(cached.Source, source)) return cached;
        var binding = new ProjectBinding(source);
        Volatile.Write(ref lastProject, binding);
        return binding;
    }

    internal sealed class ProjectBinding
    {
        internal Compilation Source { get; }
        internal Contracts Policy { get; }
        internal Assumptions NoAssumptions { get; }

        internal ProjectBinding(Compilation source)
        {
            Source = source;
            Policy = new Contracts(source.Assembly, source.Assembly.GetTypeByMetadataName("Immutive.Purity.PureAttribute"));
            NoAssumptions = Assumptions.None(Policy);
        }
    }

    internal bool IncludeBlockers { get; }

    public Contracts(IAssemblySymbol assembly, INamedTypeSymbol? pure, bool includeBlockers = false)
    {
        IncludeBlockers = includeBlockers;
        this.assembly = assembly;
        this.pure = pure;
        impure = assembly.GetTypeByMetadataName("Immutive.Purity.ImpureAttribute");
        PureByDefault = Has(assembly, assembly.GetTypeByMetadataName("Immutive.Purity.PureByDefaultAttribute"));
        immutable = assembly.GetTypeByMetadataName("Immutive.Immutability.ImmutableAttribute");
        if (immutable == null || immutable.DeclaringSyntaxReferences.Length != 1) return;

        // The companion generator emits all three markers in one source file.
        // Never import an application's lookalikes alongside a 1.0.x marker.
        var tree = immutable.DeclaringSyntaxReferences[0].SyntaxTree;
        if (!TryPair("ModelContracts.MutableAttribute", "ModelContracts.ByDefaultAttribute", out mutable, out var defaults))
            TryPair("MutableAttribute", "ImmutableByDefaultAttribute", out mutable, out defaults); // 1.1.0-alpha.1
        immutableByDefault = Has(assembly, defaults);

        bool TryPair(string exclusion, string policy, out INamedTypeSymbol? excluded, out INamedTypeSymbol? enabled)
        {
            excluded = assembly.GetTypeByMetadataName("Immutive.Immutability." + exclusion);
            enabled = assembly.GetTypeByMetadataName("Immutive.Immutability." + policy);
            if (GeneratedHere(excluded) && GeneratedHere(enabled)) return true;
            excluded = enabled = null;
            return false;
        }

        bool GeneratedHere(INamedTypeSymbol? type) =>
            type != null && type.DeclaringSyntaxReferences.Length == 1 &&
            type.DeclaringSyntaxReferences[0].SyntaxTree == tree;
    }

    private static bool Has(ISymbol symbol, INamedTypeSymbol? marker)
    {
        if (marker == null) return false;
        foreach (var attribute in symbol.GetAttributes())
            if (SymbolEqualityComparer.Default.Equals(attribute.AttributeClass, marker)) return true;
        return false;
    }

    public bool IsPureMarker(INamedTypeSymbol type) => SymbolEqualityComparer.Default.Equals(type, pure);
    public bool IsImpureMarker(INamedTypeSymbol type) => SymbolEqualityComparer.Default.Equals(type, impure);
    public bool Mutable(INamedTypeSymbol type) => Has(type, mutable);
    public bool Immutable(INamedTypeSymbol type) => immutableByDefault || Has(type, immutable);

    public Selection Declared(ISymbol symbol)
    {
        // Internal attributes are generated separately in every consumer.
        // Resolve a referenced member's markers against its own assembly,
        // never against the caller's symbols or just an attribute's spelling.
        bool check = false, excluded = false;
        foreach (var attribute in symbol.GetAttributes())
        {
            if (attribute.AttributeClass is not { } type) continue;
            if (type.Name == "PureAttribute" && Match(type, pure, "Immutive.Purity.PureAttribute"))
                check = true;
            if (type.Name == "ImpureAttribute" && Match(type, impure, "Immutive.Purity.ImpureAttribute"))
                excluded = true;
        }
        if (excluded) return check ? Selection.Conflict : Selection.Impure;
        return check ? Selection.Pure : Selection.Unspecified;

        bool Match(INamedTypeSymbol candidate, INamedTypeSymbol? local, string name)
        {
            var origin = symbol.ContainingAssembly;
            var expected = SymbolEqualityComparer.Default.Equals(origin, assembly) ? local :
                origin?.GetTypeByMetadataName(name);
            return SymbolEqualityComparer.Default.Equals(candidate, expected);
        }
    }

    // The most specific declaration wins both at the entry point and at
    // every call site, including a property read across a DLL boundary.
    private Selection Member(IMethodSymbol method)
    {
        var local = Declared(method);
        return local == Selection.Unspecified && method.AssociatedSymbol is IPropertySymbol property
            ? Declared(property) : local;
    }

    private Selection Scope(IMethodSymbol method)
    {
        var member = Member(method);
        return member == Selection.Unspecified ? Declared(method.ContainingType) : member;
    }

    public bool Check(IMethodSymbol method, bool generated, bool storage = false) => (storage ? Member(method) : Scope(method)) switch
    {
        Selection.Pure => true,
        Selection.Unspecified => !storage && PureByDefault && !generated &&
            method.MethodKind is MethodKind.Ordinary or MethodKind.PropertyGet or MethodKind.Constructor,
        _ => false
    };

    // Producers with Purity choose their own entry points. Without a
    // producer marker, the caller may request a fresh body check. This
    // selects no other members and conveys no evidence of purity.
    internal bool CheckReference(IMethodSymbol method) =>
        pure == null ? Scope(method) == Selection.Unspecified : Check(method, generated: false);

    public bool Boundary(IMethodSymbol method) =>
        Scope(method) is Selection.Impure or Selection.Conflict;

    // Keep the same rule IDs for editor configuration. Enabling a default
    // tightens warnings, while information on exceptions and assumptions stays visible.
    public DiagnosticSeverity Severity(DiagnosticDescriptor rule) =>
        PureByDefault && rule.DefaultSeverity == DiagnosticSeverity.Warning ? DiagnosticSeverity.Error : rule.DefaultSeverity;
}
