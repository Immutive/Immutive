using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

// A local rewrite, not a memoized result. Preserve the input reference when
// Split would return its original string, and allocate a fresh nonempty prefix.
internal static class FirstPart
{
    internal static string? Body(IMethodSymbol method, SemanticModel model)
    {
        method = method.ReducedFrom ?? method;
        if (!method.IsStatic || method.IsGenericMethod || method.ReturnType.SpecialType != SpecialType.System_String ||
            (method.MethodImplementationFlags & System.Reflection.MethodImplAttributes.Synchronized) != 0 ||
            method.Parameters is not [{ Type.SpecialType: SpecialType.System_String, RefKind: RefKind.None } input] ||
            method.DeclaringSyntaxReferences is not [var syntax] || syntax.SyntaxTree != model.SyntaxTree ||
            syntax.GetSyntax() is not MethodDeclarationSyntax declaration ||
            model.GetOperation(declaration) is not IMethodBodyOperation body ||
            (body.BlockBody ?? body.ExpressionBody)?.Operations is not
                [IReturnOperation { ReturnedValue: IConditionalOperation choice }]) return null;

        bool SameInput(IOperation? op) => op is IParameterReferenceOperation reference &&
            SymbolEqualityComparer.Default.Equals(reference.Parameter, input);

        if (choice.Condition is not IInvocationOperation
            {
                TargetMethod: { Name: nameof(string.IsNullOrEmpty), ContainingType.SpecialType: SpecialType.System_String },
                Arguments: [var tested]
            } || !SameInput(tested.Value) || !SameInput(choice.WhenTrue) ||
            choice.WhenFalse is not IInvocationOperation
            {
                TargetMethod: { Name: nameof(Enumerable.FirstOrDefault), IsExtensionMethod: true } first,
                Arguments: [var source]
            } || !Framework(first.ContainingType, "System.Linq", "System.Linq.Enumerable", model))
            return null;

        // Only the built-in array-to-IEnumerable conversion may be discarded.
        var sequence = source.Value;
        if (sequence is IConversionOperation { IsImplicit: true, Conversion.IsReference: true, OperatorMethod: null } conversion)
            sequence = conversion.Operand;
        if (sequence is not IInvocationOperation
            {
                TargetMethod: { Name: nameof(string.Split), ContainingType.SpecialType: SpecialType.System_String },
                Instance: var receiver, Arguments: [var separators]
            } || !SameInput(receiver) || separators.Value is not IArrayCreationOperation
            {
                Type: IArrayTypeSymbol { ElementType.SpecialType: SpecialType.System_Char, Rank: 1 },
                DimensionSizes: [ILiteralOperation { ConstantValue.Value: 2 }],
                Initializer.ElementValues: [ILiteralOperation { ConstantValue.Value: char a },
                                            ILiteralOperation { ConstantValue.Value: char b }]
            } || !SafeInitialization(method.ContainingType, model)) return null;

        return $$"""
            {
                if (string.IsNullOrEmpty(p0)) return p0!;
                int end = global::System.MemoryExtensions.IndexOfAny<char>(
                    global::System.MemoryExtensions.AsSpan(p0), (char){{(int)a}}, (char){{(int)b}});
                return end < 0 ? p0 : p0.Substring(0, end);
            }
            """;
    }

    private static bool Framework(INamedTypeSymbol type, string assembly, string name, SemanticModel model) =>
        type.ContainingAssembly.Name == assembly && type.Locations.All(l => l.IsInMetadata) &&
        SymbolEqualityComparer.Default.Equals(type.OriginalDefinition, model.Compilation.GetTypeByMetadataName(name));

    // An interceptor must not bypass an observable type initializer. The only
    // initialized static field admitted here is a private, unused empty BCL cache.
    private static bool SafeInitialization(INamedTypeSymbol type, SemanticModel model)
    {
        if (type.StaticConstructors.Any(c => !c.IsImplicitlyDeclared)) return false;
        foreach (var field in type.GetMembers().OfType<IFieldSymbol>())
        {
            if (!field.IsStatic || field.IsConst) continue;
            if (field.DeclaringSyntaxReferences is not [var site] ||
                site.GetSyntax() is not VariableDeclaratorSyntax variable) return false;
            if (variable.Initializer is not { } init) continue;
            if (site.SyntaxTree != model.SyntaxTree || !field.IsReadOnly || field.DeclaredAccessibility != Accessibility.Private ||
                model.GetOperation(init.Value) is not IObjectCreationOperation
                {
                    Arguments.Length: 0, Initializer: null, Constructor.ContainingType: var cache
                } || !Framework(cache, "System.Collections.Concurrent", "System.Collections.Concurrent.ConcurrentDictionary`2", model)
                || cache.TypeArguments is not [{ SpecialType: SpecialType.System_Int32 }, { SpecialType: SpecialType.System_String }])
                return false;
        }
        return true;
    }
}
