using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using System.Threading;

namespace Immutive.Immutability;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ImmutabilityAnalyzer : DiagnosticAnalyzer
{
    private enum State { Verified, Unknown, Mutable }

    // Keep the first path at the highest severity. Prepend symbols on the way back
    // up, so a successful traversal allocates no path and we format only the winner.
    private readonly struct Finding(State state, string reason, ITypeSymbol? type = null,
        ISymbol? head = null, ImmutableStack<ISymbol>? tail = null)
    {
        public State Severity { get; } = state;
        public Finding At(ISymbol step) =>
            new(Severity, reason, type, step, head is null ? null : (tail ?? ImmutableStack<ISymbol>.Empty).Push(head));

        public string Describe(ref Description? first)
        {
            if (type is null) return reason;
            var entry = Volatile.Read(ref first);
            if (entry is not null && ReferenceEquals(type, entry.Type) &&
                Severity == entry.Severity && reason == entry.Reason) return entry.Text;

            var text = Reason;
            if (entry is null)
                Interlocked.CompareExchange(ref first, new Description(type, Severity, reason, text), null);
            return text;
        }

        private string Reason
        {
            get
            {
                if (type is null) return reason;
                // A shared generic argument can expand exponentially when formatted.
                // Keep the member path and reason even when omitting a large type name.
                var budget = 64;
                if (!Fits(type, ref budget)) return reason + " (type name omitted)";
                var format = SymbolDisplayFormat.CSharpShortErrorMessageFormat;
                if (Severity == State.Unknown && type is INamedTypeSymbol { ContainingNamespace: { } ns })
                {
                    // Show e.g. Other.Guid instead of suggesting that System.Guid failed.
                    while (ns.ContainingNamespace is { IsGlobalNamespace: false } parent) ns = parent;
                    if (!ns.IsGlobalNamespace && ns.Name != "System")
                        format = SymbolDisplayFormat.CSharpErrorMessageFormat;
                }
                return reason + " " + type.ToDisplayString(format);
            }
        }

        private static bool Fits(ITypeSymbol symbol, ref int budget)
        {
            if (--budget < 0) return false;
            if (symbol is IArrayTypeSymbol array) return Fits(array.ElementType, ref budget);
            if (symbol is IPointerTypeSymbol pointer) return Fits(pointer.PointedAtType, ref budget);
            if (symbol is not INamedTypeSymbol named) return symbol is not IFunctionPointerTypeSymbol;
            foreach (var argument in named.TypeArguments)
                if (!Fits(argument, ref budget)) return false;
            return named.ContainingType is null || Fits(named.ContainingType, ref budget);
        }

        private static string Identifier(string name) =>
            SyntaxFacts.GetKeywordKind(name) == SyntaxKind.None ? name : "@" + name;

        public string Path(string root)
        {
            if (head is null) return Identifier(root);
            // A direct field or property needs neither a stack node nor a builder.
            if (tail is null && head is not ITypeParameterSymbol)
                return Identifier(root) + "." + Identifier(head.Name);
            var result = new StringBuilder(Identifier(root));
            Append(head);
            if (tail is not null)
                foreach (var step in tail) Append(step);
            return result.ToString();

            void Append(ISymbol step)
            {
                if (step is ITypeParameterSymbol)
                    result.Append('<').Append(Identifier(step.Name)).Append('>');
                else
                    result.Append('.').Append(Identifier(step.Name));
            }
        }
    }

    private static readonly DiagnosticDescriptor Mutable = new(
        "IMM001", "Mutable state", "{0} contains mutable state at {1} ({2})",
        "Immutability", DiagnosticSeverity.Warning, true);
    private static readonly DiagnosticDescriptor Unknown = new(
        "IMM002", "Unverified state", "{0} contains state whose immutability is unknown at {1} ({2})",
        "Immutability", DiagnosticSeverity.Warning, true);

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = [Mutable, Unknown];

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(static start =>
        {
            var compilation = start.Compilation;
            var marker = compilation.Assembly.GetTypeByMetadataName("Immutive.Immutability.ImmutableAttribute");
            if (marker is null) return;
            var rules = new Rules(compilation, marker);
            start.RegisterSymbolAction(rules.Analyze, SymbolKind.NamedType);
        });
    }

    // Multiple parents can report the same leaf. Share only the first formatted reason
    // per compilation, never a traversal, path or verdict. Symbol identity preserves display details.
    private sealed class Description(ITypeSymbol type, State severity, string reason, string text)
    {
        public ITypeSymbol Type { get; } = type;
        public State Severity { get; } = severity;
        public string Reason { get; } = reason;
        public string Text { get; } = text;
    }

    private sealed class Rules
    {
        private static readonly ImmutableArray<byte> FrameworkToken =
            [0xb0, 0x3f, 0x5f, 0x7f, 0x11, 0xd5, 0x0a, 0x3a];
        private static readonly ImmutableArray<byte> DesktopToken =
            [0xb7, 0x7a, 0x5c, 0x56, 0x19, 0x34, 0xe0, 0x89];
        private static readonly ImmutableArray<string> MutableCollections =
        [
            "System.Collections.Generic.List`1", "System.Collections.Generic.Dictionary`2",
            "System.Collections.Generic.HashSet`1", "System.Collections.Generic.Queue`1",
            "System.Collections.Generic.Stack`1"
        ];
        private Description? firstDescription;
        private readonly INamedTypeSymbol marker;
        private readonly INamedTypeSymbol? assumption;
        private readonly bool byDefault;
        private readonly HashSet<ITypeSymbol> assumed = new(SymbolEqualityComparer.Default);
        private readonly HashSet<ITypeSymbol> scalars = new(SymbolEqualityComparer.Default);
        private readonly HashSet<ITypeSymbol> mutable = new(SymbolEqualityComparer.Default);
        private readonly HashSet<ITypeSymbol> containers = new(SymbolEqualityComparer.Default);

        public Rules(Compilation compilation, INamedTypeSymbol marker)
        {
            this.marker = marker;
            var defaults = compilation.Assembly.GetTypeByMetadataName("Immutive.Immutability.ModelContracts.ByDefaultAttribute");
            byDefault = defaults != null && compilation.Assembly.GetAttributes().Any(a =>
                SymbolEqualityComparer.Default.Equals(a.AttributeClass, defaults));
            assumption = compilation.Assembly.GetTypeByMetadataName("Immutive.Immutability.AssumeImmutableAttribute");
            if (assumption is not null)
                foreach (var attribute in compilation.Assembly.GetAttributes())
                    if (SymbolEqualityComparer.Default.Equals(attribute.AttributeClass, assumption) &&
                        attribute.ConstructorArguments.Length == 1 &&
                        attribute.ConstructorArguments[0] is { Kind: TypedConstantKind.Type, Value: INamedTypeSymbol target } &&
                        target.TypeKind != TypeKind.Error)
                        assumed.Add(target.IsUnboundGenericType ? target.OriginalDefinition : target);

            var core = compilation.GetSpecialType(SpecialType.System_Object).ContainingAssembly;
            foreach (var name in new[] { "DateOnly", "TimeOnly", "DateTime", "DateTimeOffset", "TimeSpan", "Guid" })
                if (core.GetTypeByMetadataName("System." + name) is { } scalar)
                    scalars.Add(scalar);

            // Resolve the exact declarations once. Implementations, including classes that merely
            // implement a snapshot interface, do not acquire the interface's contract.
            foreach (var assembly in compilation.SourceModule.ReferencedAssemblySymbols)
            {
                // Resolve by assembly. A local type can hide the framework declaration from
                // a compilation-wide lookup even when an extern alias still exposes it.
                if (SymbolEqualityComparer.Default.Equals(assembly, core) ||
                    (assembly.Name == "System.Collections" && assembly.Identity.PublicKeyToken.SequenceEqual(FrameworkToken)) ||
                    (assembly.Name is "System" or "System.Core" && assembly.Identity.PublicKeyToken.SequenceEqual(DesktopToken)))
                    foreach (var name in MutableCollections)
                        if (assembly.GetTypeByMetadataName(name) is { } type)
                            mutable.Add(type);

                // Match the framework identity across versions. An unsigned reference
                // can have the same assembly name and metadata names.
                if (assembly.Name == "System.Collections.Immutable" &&
                    assembly.Identity.PublicKeyToken.SequenceEqual(FrameworkToken))
                    Register(assembly, containers, [
                        "ImmutableArray`1", "ImmutableList`1", "ImmutableStack`1", "ImmutableQueue`1",
                        "ImmutableHashSet`1", "ImmutableSortedSet`1", "ImmutableDictionary`2",
                        "ImmutableSortedDictionary`2", "IImmutableList`1", "IImmutableStack`1",
                        "IImmutableQueue`1", "IImmutableSet`1", "IImmutableDictionary`2"
                    ]);
                if (assembly.Name == "Immutive.ValueCollections" && assembly.Identity.Version.Major == 1)
                {
                    Register(assembly, containers, [
                        "ValueArray`1", "ValueList`1", "ValueDeque`1", "ValueQueue`1", "ValueStack`1",
                        "ValueSet`1", "ValueSortedSet`1", "ValueHashSet`1", "ValueFrozenSet`1",
                        "ValueMultiSet`1", "IValueMultiSet`1", "ValueLookup`2", "IValueLookup`2",
                        "IValueCollection`1", "IValueSequence`1", "IValueList`1", "IValueDeque`1",
                        "IValueQueue`1", "IValueStack`1", "IValueSet`1", "IValueSortedSet`1",
                        "ValueDictionary`2", "ValueHashDictionary`2", "ValueOrderedDictionary`2",
                        "ValueSortedDictionary`2", "ValueSortedArrayDictionary`2", "ValueFrozenDictionary`2",
                        "ValueMultiMap`2", "ValuePriorityQueue`2", "IValueDictionary`2", "IValueSortedDictionary`2",
                        "IValueOrderedDictionary`2", "IValueMultiMap`2", "IValuePriorityQueue`2"
                    ]);
                    Register(assembly, mutable, [
                        "ValueListBuilder`1", "ValueSetBuilder`1", "ValueStackBuilder`1", "ValueQueueBuilder`1",
                        "ValueDequeBuilder`1", "ValueDictionaryBuilder`2", "ValueOrderedDictionaryBuilder`2",
                        "ValueMultiMapBuilder`2", "ValuePriorityQueueBuilder`2",
                        "ValueLookupBuilder`2", "ValueMultiSetBuilder`1"
                    ]);
                }
            }
            foreach (var type in containers.OfType<INamedTypeSymbol>())
                foreach (var builder in type.GetTypeMembers("Builder", 0))
                    mutable.Add(builder);
        }

        private static void Register(IAssemblySymbol assembly, HashSet<ITypeSymbol> target, string[] names)
        {
            foreach (var name in names)
                if (assembly.GetTypeByMetadataName(assembly.Name + "." + name) is { } type)
                    target.Add(type);
        }

        private bool IsAssumed(INamedTypeSymbol type)
        {
            if (assumed.Contains(type) || assumed.Contains(type.OriginalDefinition)) return true;
            if (assumption is null) return false;
            foreach (var attribute in type.GetAttributes())
                if (SymbolEqualityComparer.Default.Equals(attribute.AttributeClass, assumption) &&
                    attribute.ConstructorArguments.Length == 0) return true;
            return false;
        }

        private bool IsMutableMarker(INamedTypeSymbol attribute, IAssemblySymbol? owner)
        {
            if (owner is null || !SymbolEqualityComparer.Default.Equals(attribute.ContainingAssembly, owner))
                return false;

            var current = owner.GetTypeByMetadataName("Immutive.Immutability.ModelContracts.MutableAttribute");
            if (SymbolEqualityComparer.Default.Equals(owner, marker.ContainingAssembly))
                return SymbolEqualityComparer.Default.Equals(attribute, current);

            // A dependency has its own generator. Accept the alpha.1 veto only
            // when the new pair is absent. Never infer trust from a DLL.
            if (owner.GetTypeByMetadataName("Immutive.Immutability.ImmutableAttribute") is null) return false;
            var defaults = owner.GetTypeByMetadataName("Immutive.Immutability.ModelContracts.ByDefaultAttribute");
            if (!MarkerUsage(current, AttributeTargets.Class | AttributeTargets.Struct) ||
                !MarkerUsage(defaults, AttributeTargets.Assembly))
            {
                return SymbolEqualityComparer.Default.Equals(attribute,
                        owner.GetTypeByMetadataName("Immutive.Immutability.MutableAttribute")) &&
                    MarkerUsage(attribute, AttributeTargets.Class | AttributeTargets.Struct) &&
                    MarkerUsage(owner.GetTypeByMetadataName("Immutive.Immutability.ImmutableByDefaultAttribute"),
                        AttributeTargets.Assembly);
            }
            return SymbolEqualityComparer.Default.Equals(attribute, current);
        }

        // Binaries carry no package identity. Match both generated contracts,
        // including their exact targets, before treating a marker as a veto.
        private static bool MarkerUsage(INamedTypeSymbol? type, AttributeTargets targets)
        {
            if (type is not { IsSealed: true, DeclaredAccessibility: Accessibility.Internal }) return false;
            foreach (var usage in type.GetAttributes())
                if (usage.AttributeClass is { Name: "AttributeUsageAttribute", ContainingType: null,
                        ContainingNamespace: { Name: "System", ContainingNamespace.IsGlobalNamespace: true } } &&
                    usage.ConstructorArguments.Length == 1 && usage.ConstructorArguments[0].Value is int value && value == (int)targets &&
                    usage.NamedArguments.Length == 1 && usage.NamedArguments[0] is { Key: "Inherited", Value.Value: false })
                    return true;
            return false;
        }

        private (AttributeData? Immutable, bool Mutable) Markers(INamedTypeSymbol type)
        {
            AttributeData? explicitMarker = null;
            bool declaredMutable = false;
            foreach (var attribute in type.GetAttributes())
            {
                if (SymbolEqualityComparer.Default.Equals(attribute.AttributeClass, marker)) explicitMarker = attribute;
                if (attribute.AttributeClass is { MetadataName: "MutableAttribute" } mutableAttribute &&
                    IsMutableMarker(mutableAttribute, type.ContainingAssembly))
                    declaredMutable = true;
            }
            return (explicitMarker, declaredMutable);
        }

        private bool SelectedByDefault(INamedTypeSymbol type) =>
            byDefault && !type.IsImplicitlyDeclared && !type.IsStatic &&
            type.TypeKind is TypeKind.Class or TypeKind.Struct &&
            SymbolEqualityComparer.Default.Equals(type.ContainingAssembly, marker.ContainingAssembly);

        // Roslyn skips generated-only roots. On a mixed partial type, a diagnostic
        // at the first location can still be filtered if that part is generated.
        private static Location? DiagnosticLocation(INamedTypeSymbol type, SyntaxReference? markerLocation,
            SymbolAnalysisContext context)
        {
            Location? firstHandwritten = null;
            foreach (var part in type.DeclaringSyntaxReferences)
            {
                if (part.GetSyntax(context.CancellationToken) is not TypeDeclarationSyntax declaration) continue;
                var tree = part.SyntaxTree;
                if (type.DeclaringSyntaxReferences.Length > 1)
                {
                    var generated = context.Compilation.Options.SyntaxTreeOptionsProvider?.IsGenerated(tree, context.CancellationToken);
                    if (generated == GeneratedKind.MarkedGenerated || generated != GeneratedKind.NotGenerated &&
                        (tree.FilePath.EndsWith(".g.cs", StringComparison.OrdinalIgnoreCase) ||
                         tree.FilePath.EndsWith(".g.i.cs", StringComparison.OrdinalIgnoreCase) ||
                         tree.FilePath.EndsWith(".generated.cs", StringComparison.OrdinalIgnoreCase) ||
                         tree.FilePath.EndsWith(".designer.cs", StringComparison.OrdinalIgnoreCase) ||
                         tree.GetRoot(context.CancellationToken).GetLeadingTrivia().ToString()
                             .IndexOf("<auto-generated", StringComparison.OrdinalIgnoreCase) >= 0))
                        continue;
                }
                var location = declaration.Identifier.GetLocation();
                if (markerLocation == null ||
                    markerLocation.SyntaxTree == tree && part.Span.Contains(markerLocation.Span)) return location;
                firstHandwritten ??= location;
            }
            return firstHandwritten;
        }

        private static ISymbol SourceMember(IFieldSymbol field)
        {
            if (field.AssociatedSymbol is { } member) return member;
            // Captured primary constructor parameters share the field's location,
            // but Roslyn does not expose them through AssociatedSymbol.
            if (field.IsImplicitlyDeclared && field.Locations.Length == 1 && field.Locations[0] is { IsInSource: true } location)
                foreach (var constructor in field.ContainingType.InstanceConstructors)
                    foreach (var parameter in constructor.Parameters)
                        if (parameter.Locations.Contains(location)) return parameter;
            return field;
        }

        public void Analyze(SymbolAnalysisContext context)
        {
            var type = (INamedTypeSymbol)context.Symbol;
            if (type.TypeKind is not (TypeKind.Class or TypeKind.Struct)) return;
            var (attribute, declaredMutable) = Markers(type);
            if (attribute == null && (declaredMutable || !SelectedByDefault(type))) return;
            var walk = new Traversal(type);
            var finding = declaredMutable
                ? new Finding(State.Mutable, "conflicting Immutable and Mutable declarations")
                : InspectMembers(type, 0, ref walk, context.CancellationToken);
            if (finding.Severity == State.Verified) return;
            var location = DiagnosticLocation(type, attribute?.ApplicationSyntaxReference, context);
            if (location == null) return;
            context.ReportDiagnostic(Diagnostic.Create(finding.Severity == State.Mutable ? Mutable : Unknown,
                location, type.Name, finding.Path(type.Name), finding.Describe(ref firstDescription)));
        }

        // Most roots reach at most a wrapper and its element. Keep these visits
        // inline until the graph grows. No state survives a root, edit or cancellation.
        private struct Traversal(INamedTypeSymbol root)
        {
            private INamedTypeSymbol? first, second;
            private int secondDepth;
            private Dictionary<ITypeSymbol, int>? depths;
            public bool DepthLimited;

            public bool Seen(INamedTypeSymbol type, int depth)
            {
                // A shorter path can expose a new cause only after hitting the depth
                // limit, when a traversal necessarily has more than two descendants.
                if (depths is not null)
                    return depths.TryGetValue(type, out var prior) && (!DepthLimited || prior <= depth);
                var comparer = SymbolEqualityComparer.Default;
                return comparer.Equals(root, type) || comparer.Equals(first, type) || comparer.Equals(second, type);
            }

            public bool Visit(INamedTypeSymbol type, int depth)
            {
                if (first is null) first = type;
                else if (second is null)
                {
                    second = type;
                    secondDepth = depth;
                }
                else
                {
                    // The first edge always leaves the root. Preserve its depth and
                    // count the root itself against the same 4,096-type budget.
                    depths ??= new(SymbolEqualityComparer.Default) { [root] = 0, [first] = 1, [second] = secondDepth };
                    if (depths.Count >= 4096 && !depths.ContainsKey(type)) return false;
                    depths[type] = depth;
                }
                return true;
            }
        }

        private Finding Inspect(ITypeSymbol symbol, int depth, ref Traversal walk, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (depth >= 64)
            {
                walk.DepthLimited = true;
                return new(State.Unknown, "depth limit 64");
            }
            if (symbol.SpecialType is SpecialType.System_Boolean or SpecialType.System_Char
                or SpecialType.System_Byte or SpecialType.System_SByte
                or SpecialType.System_Int16 or SpecialType.System_UInt16
                or SpecialType.System_Int32 or SpecialType.System_UInt32
                or SpecialType.System_Int64 or SpecialType.System_UInt64
                or SpecialType.System_Single or SpecialType.System_Double
                or SpecialType.System_Decimal or SpecialType.System_String ||
                symbol.TypeKind == TypeKind.Enum || scalars.Contains(symbol))
                return default;
            if (symbol is IArrayTypeSymbol) return new(State.Mutable, "array", symbol);
            if (symbol is ITypeParameterSymbol) return new(State.Unknown, "unbound type parameter", symbol);
            if (symbol is not INamedTypeSymbol type) return new(State.Unknown, "unverified type", symbol);
            if (walk.Seen(type, depth)) return default;
            var definition = type.OriginalDefinition;
            if (mutable.Contains(definition)) return new(State.Mutable, "mutable collection", type);
            var contract = definition.SpecialType == SpecialType.System_Nullable_T || containers.Contains(definition);
            if (!contract)
            {
                var (attribute, declaredMutable) = Markers(type);
                if (declaredMutable) return new(State.Mutable, "declared mutable", type);
                if (attribute == null && !SelectedByDefault(type))
                {
                    if (!IsAssumed(type)) return new(State.Unknown, "unverified type", type);
                    contract = true;
                }
            }
            if (!walk.Visit(type, depth)) return new(State.Unknown, "type limit 4096");
            if (!contract) return InspectMembers(type, depth, ref walk, token);

            // A contract covers the wrapper only, never the key, value, priority, or outer type arguments.
            Finding result = default;
            for (INamedTypeSymbol? current = type; current is not null; current = current.ContainingType)
                for (var i = 0; i < current.TypeArguments.Length; ++i)
                {
                    var child = Inspect(current.TypeArguments[i], depth + 1, ref walk, token);
                    if (child.Severity > result.Severity) result = child.At(current.TypeParameters[i]);
                    if (result.Severity == State.Mutable) return result;
                }
            return result;
        }

        private Finding InspectMembers(INamedTypeSymbol type, int depth, ref Traversal walk, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            Finding result = default;
            if (type.TypeKind != TypeKind.Struct)
            {
                if (type.TypeKind != TypeKind.Class) result = new(State.Unknown, "unverified type", type);
                else if (!type.IsSealed) result = new(State.Unknown, "unsealed class");
                else if (type.BaseType?.SpecialType != SpecialType.System_Object)
                    result = new(State.Unknown, "non-object base class");
            }
            foreach (var member in type.GetMembers())
            {
                token.ThrowIfCancellationRequested();
                // Roslyn omits the backing field of a field-like event from GetMembers().
                if (member is IEventSymbol { IsStatic: false, IsAbstract: false, IsExtern: false,
                        IsPartialDefinition: false, AddMethod.IsImplicitlyDeclared: true })
                    return new Finding(State.Mutable, "field-like event").At(member);
                if (member is not IFieldSymbol { IsStatic: false } field) continue;
                // Resolve the source of a readonly field only for a reported path.
                var source = field.IsReadOnly ? null : SourceMember(field);
                Finding child = field switch
                {
                    { RefKind: RefKind.Ref } => new(State.Mutable, "writable ref"),
                    { IsReadOnly: false, RefKind: not RefKind.None } => new(State.Mutable, "rebindable ref readonly"),
                    { IsReadOnly: false } when source is IParameterSymbol => new(State.Mutable, "writable captured parameter"),
                    { IsReadOnly: false } when source is IPropertySymbol { SetMethod.IsInitOnly: false } =>
                        new(State.Mutable, "settable property"),
                    { IsReadOnly: false } when source is IPropertySymbol => new(State.Mutable, "writable backing field"),
                    { IsReadOnly: false } => new(State.Mutable, "writable field"),
                    { RefKind: not RefKind.None } => new(State.Unknown, "readonly reference"),
                    _ => Inspect(field.Type, depth + 1, ref walk, token)
                };
                if (child.Severity > result.Severity) result = child.At(source ?? SourceMember(field));
                if (result.Severity == State.Mutable) break;
            }
            return result;
        }
    }
}
