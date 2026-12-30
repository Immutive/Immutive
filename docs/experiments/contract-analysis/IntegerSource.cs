using System.ComponentModel.DataAnnotations;
using System.Reflection;
using ConfigurationEditor;
using Immutive.Invariants;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

// Two fixed three-integer models. The symbolic path and the generated C# replay
// both consume the same record declaration. No arbitrary external source is run.
internal sealed record IntegerSource(string Name, string Members, string[] Axes, IntegerSource.Clause[] Clauses)
{
    internal sealed record Clause(string Label, string Expression, string Code, string[] Targets);
    internal string Formula => $"(and {string.Join(' ', Clauses.Select(c => c.Expression))})";
    private static readonly string[] BudgetAxes = [nameof(Budget.Minimum), nameof(Budget.Capacity), nameof(Budget.Allocated)];
    private static readonly string[] StockAxes = ["OnHand", "Reserved", "Quantity"];
    private static readonly string[] Platform =
        ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator);
    private static readonly MetadataReference[] References = Platform
        .Where(file => Path.GetFileName(file) is "System.Runtime.dll" or "System.Private.CoreLib.dll"
            or "System.ComponentModel.Annotations.dll" or "Immutive.Invariants.dll" or "System.Collections.dll")
        .Select(file => MetadataReference.CreateFromFile(file)).ToArray();

    internal static string BudgetRules(string source) => Read(source, stock: false).Formula;

    internal static IntegerSource Read(string source, bool stock, int added = 0)
    {
        string name = stock ? "Allocation" : nameof(Budget);
        var axes = stock ? StockAxes : BudgetAxes;
        int expectedMembers = (stock ? 4 : 5) + added;
        var tree = CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.CSharp14));
        var compilation = CSharpCompilation.Create("IntegerRules", [tree], References);
        var model = compilation.GetSemanticModel(tree);
        var matches = tree.GetRoot().DescendantNodes().OfType<RecordDeclarationSyntax>()
            .Where(x => x.Identifier.ValueText == name).ToArray();
        if (matches is not [var declaration]) throw new NotSupportedException($"Expected one {name} record.");
        // Other application types and [Immutable] are outside the extracted contract.
        var type = model.GetDeclaredSymbol(declaration);
        var markers = declaration.AttributeLists.SelectMany(list => list.Attributes).ToArray();
        if (!markers.Select(a => a.Name.ToString()).SequenceEqual(["Immutable", "GenerateInvariantFactory"]) ||
            markers.Any(a => a.ArgumentList != null) ||
            tree.GetRoot().ContainsDirectives || declaration.ParameterList != null || declaration.BaseList != null ||
            declaration.Members.Count != expectedMembers || type?.DeclaringSyntaxReferences.Length != 1 ||
            !type.IsSealed || !declaration.Modifiers.Any(SyntaxKind.PartialKeyword) ||
            type.ToDisplayString() != (stock ? "BusinessDataManagement.Allocation" : typeof(Budget).FullName) ||
            !type.GetAttributes().Any(a => Matches(a, typeof(GenerateInvariantFactoryAttribute))) ||
            declaration.Members.Any(m => model.GetDiagnostics(m.Span).Any(d => d.Severity == DiagnosticSeverity.Error)))
            throw new NotSupportedException($"Unexpected or unbound {name} declarations.");

        static bool Matches(AttributeData attr, Type expected) =>
            attr.AttributeClass is { } symbol && symbol.ContainingAssembly?.Identity.ToString() == expected.Assembly.FullName &&
            symbol.ToDisplayString() == expected.FullName;

        List<Clause> terms = [];
        int axis = 0;
        foreach (var property in declaration.Members.OfType<PropertyDeclarationSyntax>())
        {
            var symbol = model.GetDeclaredSymbol(property)!;
            if (symbol.IsStatic || symbol.DeclaredAccessibility != Accessibility.Public ||
                symbol.RefKind != RefKind.None || property.Initializer != null ||
                property.AccessorList?.Accessors is not [{ Body: null, ExpressionBody: null }] || symbol.GetMethod == null ||
                symbol.Type.SpecialType != SpecialType.System_Int32 ||
                axis >= axes.Length || symbol.Name != axes[axis] ||
                symbol.GetAttributes() is not [var attr] || !Matches(attr, typeof(RangeAttribute)) ||
                attr.NamedArguments.Length != 0 || attr.ConstructorArguments is not [{ Value: int lo }, { Value: int hi }] ||
                lo < 0 || hi < lo)
                throw new NotSupportedException("Expected a non-negative inclusive integer range.");
            axis++;
            terms.Add(new($"{symbol.Name}.min", $"(<= {lo} {symbol.Name})", "RangeAttribute", [symbol.Name]));
            terms.Add(new($"{symbol.Name}.max", $"(<= {symbol.Name} {hi})", "RangeAttribute", [symbol.Name]));
        }
        if (axis != axes.Length) throw new NotSupportedException("Expected three properties.");

        foreach (var method in declaration.Members.OfType<MethodDeclarationSyntax>())
        {
            var rule = model.GetDeclaredSymbol(method)!;
            if (!rule.IsStatic || rule.IsGenericMethod || rule.IsPartialDefinition ||
                rule.ReturnsByRef || rule.ReturnsByRefReadonly || type.GetMembers(rule.Name).Length != 1 ||
                rule.ReturnType.SpecialType != SpecialType.System_Boolean ||
                rule.Parameters.Any(p => p.Type.SpecialType != SpecialType.System_Int32 || p.RefKind != RefKind.None) ||
                rule.GetAttributes() is not [var attr] || !Matches(attr, typeof(InvariantAttribute)) ||
                attr.ConstructorArguments is not [{ Kind: TypedConstantKind.Array, IsNull: false } names] ||
                attr.NamedArguments.Any(arg => arg.Key != "Code" || string.IsNullOrWhiteSpace(arg.Value.Value as string)) ||
                names.Values.Length == 0 || names.Values.Length != rule.Parameters.Length ||
                names.Values.Any(x => x.Value is not string s || !axes.Contains(s)) ||
                names.Values.Select(x => x.Value).Distinct().Count() != names.Values.Length ||
                method.ExpressionBody == null)
                throw new NotSupportedException("Expected a Boolean invariant over the named integers.");
            string[] targets = names.Values.Select(x => (string)x.Value!).ToArray();
            string code = attr.NamedArguments.FirstOrDefault(arg => arg.Key == "Code").Value.Value as string ?? rule.Name;
            terms.Add(new(rule.Name, Translate(model.GetOperation(method.ExpressionBody.Expression), targets, stock),
                code, targets));
        }
        if (terms.Count != expectedMembers + axes.Length) throw new NotSupportedException("Unexpected rules.");
        return new(name, declaration.Members.ToFullString(), axes, [.. terms]);
    }

    private static string Translate(IOperation? op, string[] names, bool stock)
    {
        if (op is ILiteralOperation { ConstantValue.Value: int n } && n >= 0)
            return n.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (op is IParameterReferenceOperation p) return names[p.Parameter.Ordinal];
        if (op is not IBinaryOperation { OperatorMethod: null, IsLifted: false } b)
            throw new NotSupportedException($"Unsupported {op?.Kind}");
        string symbol = b.OperatorKind switch
        {
            BinaryOperatorKind.LessThanOrEqual => "<=",
            BinaryOperatorKind.LessThan => "<",
            BinaryOperatorKind.GreaterThanOrEqual => ">=",
            BinaryOperatorKind.GreaterThan => ">",
            BinaryOperatorKind.ConditionalAnd => "and",
            BinaryOperatorKind.ConditionalOr => "or",
            BinaryOperatorKind.Add when stock && !b.IsChecked && b.Type?.SpecialType == SpecialType.System_Int32 => "add32",
            _ => throw new NotSupportedException($"Unsupported {b.OperatorKind}")
        };
        return $"({symbol} {Translate(b.LeftOperand, names, stock)} {Translate(b.RightOperand, names, stock)})";
    }

    // Replay the actual fields, attributes and methods with the repository's
    // generator, independent of the SMT translation and expected values.
    internal Func<int, int, int, bool> Compile()
    {
        var replay = CompileCheck();
        return (x, y, z) => replay(x, y, z, out _);
    }

    internal delegate bool Check(int x, int y, int z, out IReadOnlyList<Violation> errors);

    internal Check CompileCheck(List<Diagnostic>? findings = null)
    {
        string code = $$"""
            using System.ComponentModel.DataAnnotations;
            using Immutive.Invariants;
            [GenerateInvariantFactory]
            public sealed partial record {{Name}}
            {
                {{Members}}
            }
            public static class Replay
            {
                public static bool Accept(int x, int y, int z, out System.Collections.Generic.IReadOnlyList<Violation> errors)
                    => {{Name}}.TryCreate(x, y, z, out _, out errors);
            }
            """;
        return CompileReplay<Check>(code, "Replay", [], null, findings);
    }

    internal static T CompileReplay<T>(string code, string entry, params string[] additional) where T : Delegate =>
        CompileReplay<T>(code, entry, additional, null);

    internal static T CompileReplay<T>(string code, string entry, string[] additional,
        Action<Compilation>? inspect, List<Diagnostic>? findings = null) where T : Delegate
    {
        var tree = CSharpSyntaxTree.ParseText(code, new CSharpParseOptions(LanguageVersion.CSharp14));
        var references = additional.Length == 0 ? References : References.Concat(Platform
            .Where(file => additional.Contains(Path.GetFileName(file)))
            .Select(file => MetadataReference.CreateFromFile(file)));
        var compilation = CSharpCompilation.Create($"Sample_{Guid.NewGuid():N}", [tree], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,
                optimizationLevel: OptimizationLevel.Release, checkOverflow: false));
        CSharpGeneratorDriver.Create([new Immutive.Invariants.Generator.Factory().AsSourceGenerator()],
                parseOptions: (CSharpParseOptions)tree.Options)
            .RunGeneratorsAndUpdateCompilation(compilation, out var generated, out var diagnostics);
        findings?.AddRange(diagnostics);
        using var bytes = new MemoryStream();
        var result = generated.Emit(bytes);
        if (!result.Success || diagnostics.Any(d => d.Severity == DiagnosticSeverity.Error))
            throw new InvalidOperationException(string.Join(Environment.NewLine, diagnostics.Concat(result.Diagnostics)));
        inspect?.Invoke(generated);
        var replay = Assembly.Load(bytes.ToArray()).GetType(entry)!;
        return replay.GetMethod("Accept")!.CreateDelegate<T>();
    }
}
