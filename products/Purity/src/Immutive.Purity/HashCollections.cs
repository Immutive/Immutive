using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;
using System.Linq;

namespace Immutive.Purity;

internal sealed partial class Inspection
{
    // Both the key comparer and the value comparer may execute user code.
    // Track only scalar collections built here with the framework defaults.
    private bool HashCollection(ITypeSymbol? value) =>
        value is INamedTypeSymbol type && type.Name is "ImmutableDictionary" or "ImmutableHashSet" &&
        type.TypeArguments.All(Scalar) &&
        LibraryType(type, "System.Collections.Immutable",
            "System.Collections.Immutable." + (type.Name == "ImmutableDictionary" ? "ImmutableDictionary`2" : "ImmutableHashSet`1"));

    private bool HashFactory(IOperation op) => op switch
    {
        IFieldReferenceOperation { Field: { Name: "Empty", IsStatic: true, IsReadOnly: true } field } =>
            HashCollection(field.Type) && SymbolEqualityComparer.Default.Equals(field.Type, field.ContainingType),
        IInvocationOperation { TargetMethod: { Name: "Create", IsStatic: true } create } =>
            HashCollection(create.ReturnType) &&
            LibraryType(create.ContainingType, "System.Collections.Immutable",
                "System.Collections.Immutable." + create.ReturnType.Name) &&
            (create.Parameters.IsEmpty || create.ReturnType.Name == "ImmutableHashSet" &&
                create.Parameters.Length == 1 && Scalar(create.Parameters[0].Type)),
        _ => false
    };

    private bool KnownComparers(IOperation value)
    {
        // Visit each update separately. If a single link does not have known
        // comparers it will reject the chain, including a local's initializer.
        if (value is ILocalReferenceOperation local && StableInitializer(local.Local) is { } syntax &&
            compilation.GetSemanticModel(syntax.SyntaxTree).GetOperation(syntax, token) is IVariableInitializerOperation initial)
            value = initial.Value;
        return HashFactory(value) || value is IInvocationOperation
            { TargetMethod: { IsStatic: false, Name: "Add" or "Remove" or "SetItem" } m } &&
            HashCollection(m.ContainingType);
    }

    private bool TryHashCollection(IOperation op, IMethodSymbol owner, int depth)
    {
        if (op is IPropertyReferenceOperation { Property.Name: "Count" or "IsEmpty", Instance: { } source } property &&
            HashCollection(property.Property.ContainingType))
        {
            if (!KnownComparers(source))
                Report(PurityAnalyzer.Unknown, source.Syntax.GetLocation(), "use an immutable dictionary or set built here");
            Visit(source, owner, depth + 1);
            return true;
        }
        bool factory = HashFactory(op);
        if (op is not IInvocationOperation call) return factory;
        var method = call.TargetMethod;
        if (!factory)
        {
            if (call.Instance == null || method.Name is not ("Add" or "Remove" or "SetItem" or "ContainsKey" or "Contains") ||
                !HashCollection(method.ContainingType) || !method.Parameters.All(p => Scalar(p.Type))) return false;
            if (!KnownComparers(call.Instance))
                Report(PurityAnalyzer.Unknown, call.Instance.Syntax.GetLocation(), "unverified collection comparer");
            if (method.ContainingType.Name == "ImmutableDictionary")
            {
                if (method.Name == "Add" && !HashFactory(call.Instance))
                    Report(PurityAnalyzer.MayThrow, call.Syntax.GetLocation(), "duplicate dictionary key");
                var key = call.Arguments.FirstOrDefault(a => a.Parameter?.Ordinal == 0)?.Value;
                if (key?.Type?.SpecialType == SpecialType.System_String && !CoreLibrary.NonNullString(key))
                    Report(PurityAnalyzer.MayThrow, key.Syntax.GetLocation(), "null dictionary key");
            }
            Visit(call.Instance, owner, depth + 1);
        }
        if (InterceptedQuery(call))
            Report(PurityAnalyzer.Unknown, call.Syntax.GetLocation(), "intercepted collection operation");
        foreach (var argument in call.Arguments) Visit(argument, owner, depth + 1);
        return true;
    }
}
