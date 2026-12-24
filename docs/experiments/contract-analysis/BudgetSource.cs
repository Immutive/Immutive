using System.ComponentModel.DataAnnotations;
using ConfigurationEditor;
using Immutive.Invariants;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

// Read the five source members of this one example. Do not infer purity of arbitrary C#.
internal static class BudgetSource
{
    private static readonly string[] Axes = [nameof(Budget.Minimum), nameof(Budget.Capacity), nameof(Budget.Allocated)];
    private static readonly MetadataReference[] References =
        ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
        .Where(file => Path.GetFileName(file) is "System.Runtime.dll" or "System.Private.CoreLib.dll"
            or "System.ComponentModel.Annotations.dll" or "Immutive.Invariants.dll")
        .Select(file => MetadataReference.CreateFromFile(file)).ToArray();

    internal static string Read(string source)
    {
        var tree = CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.CSharp14));
        var compilation = CSharpCompilation.Create("BudgetRules", [tree], References);
        var model = compilation.GetSemanticModel(tree);
        var budget = tree.GetRoot().DescendantNodes().OfType<RecordDeclarationSyntax>()
            .Single(x => x.Identifier.ValueText == nameof(Budget));
        // Bind just these members. Generated members are tested via the real project.
        var type = model.GetDeclaredSymbol(budget);
        if (tree.GetRoot().ContainsDirectives || budget.ParameterList != null || budget.BaseList != null ||
            budget.Members.Count != 5 || type?.DeclaringSyntaxReferences.Length != 1 ||
            type.ToDisplayString() != typeof(Budget).FullName ||
            budget.Members.Any(m => model.GetDiagnostics(m.Span).Any(d => d.Severity == DiagnosticSeverity.Error)))
            throw new NotSupportedException("Unexpected or unbound Budget declarations.");

        static bool Matches(AttributeData attr, Type expected) =>
            attr.AttributeClass is { } symbol && symbol.ContainingAssembly.Identity.ToString() == expected.Assembly.FullName &&
            symbol.ToDisplayString() == expected.FullName;

        List<string> terms = [];
        foreach (var property in budget.Members.OfType<PropertyDeclarationSyntax>())
        {
            var symbol = model.GetDeclaredSymbol(property)!;
            if (symbol.IsStatic || property.Initializer != null ||
                property.AccessorList?.Accessors is not [{ Body: null, ExpressionBody: null }] || symbol.GetMethod == null ||
                symbol.Type.SpecialType != SpecialType.System_Int32 ||
                terms.Count >= Axes.Length || symbol.Name != Axes[terms.Count] ||
                symbol.GetAttributes() is not [var attr] || !Matches(attr, typeof(RangeAttribute)) ||
                attr.NamedArguments.Length != 0 || attr.ConstructorArguments is not [{ Value: int lo }, { Value: int hi }] ||
                lo < 0 || hi < lo)
                throw new NotSupportedException("Expected a non-negative inclusive integer range.");
            terms.Add($"(<= {lo} {symbol.Name} {hi})");
        }
        if (terms.Count != 3) throw new NotSupportedException("Expected three properties.");

        foreach (var method in budget.Members.OfType<MethodDeclarationSyntax>())
        {
            var rule = model.GetDeclaredSymbol(method)!;
            if (!rule.IsStatic || rule.ReturnType.SpecialType != SpecialType.System_Boolean ||
                rule.Parameters.Any(p => p.Type.SpecialType != SpecialType.System_Int32 || p.RefKind != RefKind.None) ||
                rule.GetAttributes() is not [var attr] || !Matches(attr, typeof(InvariantAttribute)) ||
                attr.ConstructorArguments is not [{ Kind: TypedConstantKind.Array } names] ||
                names.Values.Length != rule.Parameters.Length ||
                names.Values.Any(x => x.Value is not string s || !Axes.Contains(s)) ||
                method.ExpressionBody == null)
                throw new NotSupportedException("Expected a Boolean invariant over the named integers.");
            terms.Add(Translate(model.GetOperation(method.ExpressionBody.Expression)!,
                names.Values.Select(x => (string)x.Value!).ToArray()));
        }
        if (terms.Count != 5) throw new NotSupportedException("Expected two rules.");
        return $"(and {string.Join(' ', terms)})";
    }

    private static string Translate(IOperation op, string[] names)
    {
        if (op is IParameterReferenceOperation p) return names[p.Parameter.Ordinal];
        if (op is not IBinaryOperation { OperatorMethod: null, IsLifted: false } b)
            throw new NotSupportedException($"Unsupported {op.Kind}");
        string symbol = b.OperatorKind switch
        {
            BinaryOperatorKind.LessThanOrEqual => "<=",
            BinaryOperatorKind.LessThan => "<",
            BinaryOperatorKind.GreaterThanOrEqual => ">=",
            BinaryOperatorKind.GreaterThan => ">",
            BinaryOperatorKind.ConditionalAnd => "and",
            BinaryOperatorKind.ConditionalOr => "or",
            _ => throw new NotSupportedException($"Unsupported {b.OperatorKind}")
        };
        return $"({symbol} {Translate(b.LeftOperand, names)} {Translate(b.RightOperand, names)})";
    }
}
