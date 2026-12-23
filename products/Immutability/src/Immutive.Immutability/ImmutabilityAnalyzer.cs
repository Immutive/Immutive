using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;

namespace Immutive.Immutability;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ImmutabilityAnalyzer : DiagnosticAnalyzer
{
    private enum State { Verified, Unknown, Mutable }

    private static readonly DiagnosticDescriptor Mutable = new(
        "IMM001", "Mutable state", "{0} contains mutable state", "Immutability", DiagnosticSeverity.Warning, true);
    private static readonly DiagnosticDescriptor Unknown = new(
        "IMM002", "Unverified state", "{0} contains state whose immutability is unknown",
        "Immutability", DiagnosticSeverity.Warning, true);

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Mutable, Unknown];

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

    // Shared, read-only after construction. Traversal state belongs to one root symbol.
    private sealed class Rules
    {
        private readonly INamedTypeSymbol marker;
        private readonly INamedTypeSymbol? assumption;
        private readonly HashSet<ITypeSymbol> assumed = new(SymbolEqualityComparer.Default);
        private readonly HashSet<ITypeSymbol> scalars = new(SymbolEqualityComparer.Default);
        private readonly HashSet<ITypeSymbol> mutable = new(SymbolEqualityComparer.Default);
        private readonly HashSet<ITypeSymbol> containers = new(SymbolEqualityComparer.Default);

        public Rules(Compilation compilation, INamedTypeSymbol marker)
        {
            this.marker = marker;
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

            foreach (var name in new[] { "List`1", "Dictionary`2", "HashSet`1", "Queue`1", "Stack`1" })
                if (compilation.GetTypeByMetadataName("System.Collections.Generic." + name) is { } type &&
                    !SymbolEqualityComparer.Default.Equals(type.ContainingAssembly, compilation.Assembly) &&
                    (SymbolEqualityComparer.Default.Equals(type.ContainingAssembly, core) ||
                     type.ContainingAssembly.Name is "System.Collections" or "System" or "System.Core"))
                    mutable.Add(type);

            // Resolve the exact declarations once. Implementations, including classes that merely
            // implement a snapshot interface, do not acquire the interface's contract.
            foreach (var assembly in compilation.SourceModule.ReferencedAssemblySymbols)
            {
                if (assembly.Name == "System.Collections.Immutable")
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
                        "ValueMultiMapBuilder`2", "ValuePriorityQueueBuilder`2"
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

        private bool IsAssumed(INamedTypeSymbol type) =>
            assumed.Contains(type) || assumed.Contains(type.OriginalDefinition) ||
            (assumption is not null && type.GetAttributes().Any(attribute =>
                SymbolEqualityComparer.Default.Equals(attribute.AttributeClass, assumption) &&
                attribute.ConstructorArguments.Length == 0));

        private AttributeData? FindMarker(INamedTypeSymbol type) => type.GetAttributes().FirstOrDefault(attribute =>
            SymbolEqualityComparer.Default.Equals(attribute.AttributeClass, marker));

        public void Analyze(SymbolAnalysisContext context)
        {
            var type = (INamedTypeSymbol)context.Symbol;
            if (FindMarker(type) is not { } attribute) return;
            var state = Inspect(type, new(SymbolEqualityComparer.Default), 0, context.CancellationToken);
            if (state == State.Verified) return;
            // The first partial declaration may be generated, which would suppress the diagnostic.
            var declaration = attribute.ApplicationSyntaxReference?.GetSyntax(context.CancellationToken)
                .FirstAncestorOrSelf<TypeDeclarationSyntax>();
            var location = declaration?.Identifier.GetLocation() ?? type.Locations.First(l => l.IsInSource);
            context.ReportDiagnostic(Diagnostic.Create(state == State.Mutable ? Mutable : Unknown, location, type.Name));
        }

        private State Inspect(ITypeSymbol symbol, Dictionary<ITypeSymbol, int> depths, int depth, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (depth >= 64) return State.Unknown;
            if (symbol.TypeKind == TypeKind.Enum || scalars.Contains(symbol) ||
                symbol.SpecialType is SpecialType.System_Boolean or SpecialType.System_Char
                or SpecialType.System_Byte or SpecialType.System_SByte
                or SpecialType.System_Int16 or SpecialType.System_UInt16
                or SpecialType.System_Int32 or SpecialType.System_UInt32
                or SpecialType.System_Int64 or SpecialType.System_UInt64
                or SpecialType.System_Single or SpecialType.System_Double
                or SpecialType.System_Decimal or SpecialType.System_String)
                return State.Verified;
            if (symbol is IArrayTypeSymbol) return State.Mutable;
            if (symbol is not INamedTypeSymbol type) return State.Unknown;
            var definition = type.OriginalDefinition;
            if (mutable.Contains(definition)) return State.Mutable;
            var contract = definition.SpecialType == SpecialType.System_Nullable_T || containers.Contains(definition);
            if (!contract && FindMarker(type) is null)
            {
                if (!IsAssumed(type)) return State.Unknown;
                contract = true;
            }
            // A prior visit at a shallower depth already contributes its findings to this root.
            // Avoid exponential work for repeated fields and stop with Unknown on expansion.
            if (depths.TryGetValue(type, out var prior) && prior <= depth) return State.Verified;
            if (depths.Count >= 4096) return State.Unknown;
            depths[type] = depth;
            if (contract)
            {
                // A contract covers the wrapper only, never the key, value, priority, or outer type arguments.
                var result = State.Verified;
                for (INamedTypeSymbol? current = type; current is not null; current = current.ContainingType)
                    foreach (var argument in current.TypeArguments)
                    {
                        var child = Inspect(argument, depths, depth + 1, token);
                        if (child == State.Mutable) return State.Mutable;
                        if (child == State.Unknown) result = State.Unknown;
                    }
                return result;
            }
            var state = type.TypeKind switch
            {
                TypeKind.Struct => State.Verified,
                TypeKind.Class when type.IsSealed && type.BaseType?.SpecialType == SpecialType.System_Object
                    => State.Verified,
                _ => State.Unknown
            };
            foreach (var member in type.GetMembers())
            {
                // Roslyn omits the backing field of a field-like event from GetMembers().
                if (member is IEventSymbol { IsStatic: false, IsAbstract: false, IsExtern: false,
                        IsPartialDefinition: false, AddMethod.IsImplicitlyDeclared: true })
                    return State.Mutable;
                if (member is not IFieldSymbol { IsStatic: false } field) continue;
                var child = field switch
                {
                    { IsReadOnly: false } or { RefKind: RefKind.Ref } => State.Mutable,
                    { RefKind: not RefKind.None } => State.Unknown,
                    _ => Inspect(field.Type, depths, depth + 1, token)
                };
                if (child == State.Mutable)
                {
                    state = State.Mutable;
                    break;
                }
                if (child == State.Unknown) state = State.Unknown;
            }
            return state;
        }
    }
}
