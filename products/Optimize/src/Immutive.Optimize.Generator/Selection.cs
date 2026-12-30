using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;
using static Microsoft.CodeAnalysis.SpecialType;

namespace Immutive.Optimize.Generation;

internal static class Selection
{
    internal static bool Candidate(SyntaxNode node, CancellationToken _) =>
        node is InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax access }
        && access.Name.Identifier.ValueText is "Sum" or "Min" or "Max" or "Average" or "Count" or "Any" or
            "All" or "SetItem" or "Insert" or "RemoveAt" or "Add";

    internal static Site? Inspect(GeneratorSyntaxContext context, CancellationToken token)
    {
        var call = (InvocationExpressionSyntax)context.Node;
        var access = (MemberAccessExpressionSyntax)call.Expression;
        var model = context.SemanticModel;
        var method = model.GetSymbolInfo(call, token).Symbol as IMethodSymbol;
        if (method == null || model.GetTypeInfo(access.Expression, token).Type is not INamedTypeSymbol list)
            return null;

        bool edit = method.Name is "SetItem" or "Insert" or "RemoveAt" or "Add";
        if (edit ? method.IsStatic || method.ReducedFrom != null || !Same(method.ContainingType, list)
                 : method.ReducedFrom is not { ContainingType.Name: "Enumerable" } ||
                   !Known(method.ContainingType, "System.Linq.Enumerable", "System.Linq", new Version(10, 0, 0, 0)))
            return null;

        var line = call.GetLocation().GetLineSpan();
        string description = Path.GetFileName(line.Path) + "(" + (line.StartLinePosition.Line + 1) + ") " + method.Name;
        Site Skip(string reason) => new(call.SyntaxTree, description + " skipped - " + reason);
        string? type = list.Name switch
        {
            "ImmutableList" when Known(list, "System.Collections.Immutable.ImmutableList`1",
                "System.Collections.Immutable", new Version(10, 0, 0, 0)) => "System.Collections.Immutable.ImmutableList",
            "ValueList" or "ValueArray" when Known(list, "Immutive.ValueCollections." + list.Name + "`1",
                "Immutive.ValueCollections", new Version(1, 1, 1, 0)) => "Immutive.ValueCollections." + list.Name,
            _ => null
        };
        if (type == null || !list.IsSealed)
            return edit ? null : Skip("requires a supported concrete immutable list and assembly version");

        var element = list.TypeArguments[0];
        if (element.TypeKind != TypeKind.Struct || element.IsRefLikeType)
            return Skip("requires a value-type row");
        if (call.Ancestors().Any(a => a is QueryExpressionSyntax ||
            a is AnonymousFunctionExpressionSyntax lambda &&
            model.GetTypeInfo(lambda, token).ConvertedType is INamedTypeSymbol { Name: "Expression" }))
            return Skip("query or expression tree");
        if (model.GetInterceptableLocation(call, token) is not { } location ||
            model.GetInterceptorMethod(call, token) != null)
            return Skip("interception unavailable");

        string attribute = location.GetInterceptsLocationAttributeSyntax();
        string group = type + "<" + element.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) + ">";
        if (edit)
            return new(call.SyntaxTree, description + " records one successful edit", attribute, group,
                type, method.Name, "", "", false, true);

        bool predicate = method.Name is "Any" or "All" or "Count";
        var args = call.ArgumentList.Arguments;
        var result = method.ReturnType.SpecialType;
        bool identity = args.Count == 0;
        if (method.Arity != (identity ? 0 : 1))
            return Skip("unsupported generic overload");
        bool widened = false;
        if (identity)
        {
            if (predicate || element.SpecialType is not (System_Int32 or System_Int64))
                return Skip("requires a predicate or integer sequence");
        }
        else if (args.Count != 1 || args[0].Expression is not LambdaExpressionSyntax selector ||
            model.GetOperation(selector, token) is not IAnonymousFunctionOperation lambda ||
            lambda.Symbol.Parameters.Length != 1 || lambda.Body.Operations.Length != 1 ||
            lambda.Body.Operations[0] is not IReturnOperation { ReturnedValue: { } value } ||
            !Safe(value, lambda.Symbol.Parameters[0], predicate, token))
            return Skip("requires a direct integer read or a built-in comparison with an integer constant");

        else widened = value is IConversionOperation { Operand.Type.SpecialType: System_Int32,
            Type.SpecialType: System_Int64 };

        var projected = identity ? element.SpecialType :
            ((INamedTypeSymbol)method.Parameters[0].Type).TypeArguments.Last().SpecialType;
        if (predicate ? projected != System_Boolean : projected is not (System_Int32 or System_Int64) ||
            (method.Name == "Average" && projected != System_Int32))
            return Skip("only Int32 and Int64 projections, and Int32 for Average");
        string input = Keyword(projected);
        string output = Keyword(result);
        if (input == "" || output == "") return Skip("unsupported overload");
        string read = identity ? "item" : string.Concat(args[0].Expression.DescendantTokens()
            .Select(t => t.Text));
        return new(call.SyntaxTree, description + " reads " + read + " on " + type, attribute, group,
            type, method.Name, input, output, identity, false, widened);

        bool Known(INamedTypeSymbol symbol, string metadata, string assembly, Version version)
        {
            var owner = symbol.ContainingAssembly;
            return owner.Name == assembly && owner.Identity.Version == version &&
                !Same(owner, model.Compilation.Assembly) &&
                Same(symbol.OriginalDefinition, model.Compilation.GetTypeByMetadataName(metadata));
        }
    }

    private static string Keyword(SpecialType type) => type switch
    {
        System_Int32 => "int", System_Int64 => "long", System_Double => "double",
        System_Boolean => "bool", _ => ""
    };

    private static bool Same(ISymbol? a, ISymbol? b) => SymbolEqualityComparer.Default.Equals(a, b);

    private static bool Safe(IOperation op, IParameterSymbol row, bool predicate, CancellationToken token)
    {
        if (!predicate) return Read(op);
        if (op is not IBinaryOperation { OperatorMethod: null, IsLifted: false } comparison ||
            comparison.OperatorKind is not (BinaryOperatorKind.Equals or BinaryOperatorKind.NotEquals
                or BinaryOperatorKind.LessThan or BinaryOperatorKind.LessThanOrEqual
                or BinaryOperatorKind.GreaterThan or BinaryOperatorKind.GreaterThanOrEqual))
            return false;
        return (Read(comparison.LeftOperand) && Constant(comparison.RightOperand)) ||
               (Read(comparison.RightOperand) && Constant(comparison.LeftOperand));

        static bool Constant(IOperation x) =>
            x.Type?.SpecialType is System_Int32 or System_Int64 && x.ConstantValue.HasValue;

        bool Read(IOperation x)
        {
            if (x is IConversionOperation { OperatorMethod: null, Type.SpecialType: System_Int64,
                Operand.Type.SpecialType: System_Int32 } widening)
                x = widening.Operand;
            if (x.Type?.SpecialType is not (System_Int32 or System_Int64)) return false;
            return x switch
            {
                IParameterReferenceOperation p => Same(p.Parameter, row),
                IFieldReferenceOperation { Field: { IsVolatile: false, RefKind: RefKind.None },
                    Instance: IParameterReferenceOperation p } => Same(p.Parameter, row),
                IPropertyReferenceOperation { Property: var property, Instance: IParameterReferenceOperation p }
                    => Same(p.Parameter, row) && AutoRead(property, token),
                _ => false
            };
        }
    }

    // Metadata attributes and a readonly declaration alone cannot establish getter behaviour.
    private static bool AutoRead(IPropertySymbol property, CancellationToken token)
    {
        if (property.IsStatic || property.IsVirtual || property.IsOverride || property.IsAbstract ||
            property.RefKind != RefKind.None || property.DeclaringSyntaxReferences.Length != 1 ||
            property.GetMethod is not { IsExtern: false } || property.IsPartialDefinition ||
            property.PartialDefinitionPart != null) return false;
        var syntax = property.DeclaringSyntaxReferences[0].GetSyntax(token);
        if (syntax is ParameterSyntax && property.ContainingType.IsRecord) return true;
        return syntax is PropertyDeclarationSyntax { AccessorList: { } accessors } &&
            accessors.Accessors.Any(a => a.IsKind(SyntaxKind.GetAccessorDeclaration)
                && a.Body == null && a.ExpressionBody == null && !a.SemicolonToken.IsMissing);
    }
}

internal sealed class Site(SyntaxTree tree, string description, string? attribute = null,
    string group = "", string type = "", string method = "", string input = "",
    string output = "", bool identity = false, bool edit = false, bool widened = false)
{
    internal readonly SyntaxTree Tree = tree;
    internal readonly string Description = description;
    internal readonly string? Attribute = attribute;
    internal readonly string Group = group, Type = type, Method = method, Input = input, Output = output;
    internal readonly bool Identity = identity, Edit = edit, Widened = widened;
}
