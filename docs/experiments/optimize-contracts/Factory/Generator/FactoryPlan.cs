using System.Security.Cryptography;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

[Generator]
public sealed class FactoryPlan : IIncrementalGenerator
{
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var files = context.AdditionalTextsProvider
            .Where(f => Path.GetFileName(f.Path) is "Calculation.cs" or "Model.cs")
            .Select((f, t) => (Name: Path.GetFileName(f.Path), Text: f.GetText(t)?.ToString().Replace("\r\n", "\n")))
            .Collect();
        context.RegisterSourceOutput(files.Combine(context.CompilationProvider), (ctx, input) =>
        {
            var model = input.Left.FirstOrDefault(f => f.Name == "Model.cs").Text;
            var calc = input.Left.FirstOrDefault(f => f.Name == "Calculation.cs").Text;
            ctx.AddSource("Replay.g.cs", Generate(input.Right, model, calc));
        });
    }

    // The traversal below understands just the reviewed Build, Number and Calculate.
    // No inference about arbitrary constructors, effects, aliasing or exception order.
    private static bool Matches(string? source, string hash) => source != null &&
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(source))) == hash;

    private static bool Immutable(ITypeSymbol? type) => type is { IsRecord: true, IsSealed: true } &&
        type.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() == "Immutive.Immutability.ImmutableAttribute");

    private static IEnumerable<string> Reads(SyntaxNode code, string receiver) =>
        code.DescendantNodesAndSelf().OfType<MemberAccessExpressionSyntax>()
            .Where(m => m.Expression is IdentifierNameSyntax name && name.Identifier.Text == receiver)
            .Select(m => m.Name.Identifier.Text);

    private static string Generate(Compilation compilation, string? model, string? calculation)
    {
        const string fallback = """
            namespace FactoryTrial;
            internal sealed partial class Automatic
            {
                internal static string Plan => "raw";
                private bool Reuse(FactorySimulator.Draft input) => false;
                private decimal? Cost(FactorySimulator.Draft input) => throw new System.InvalidOperationException();
            }
            """;
        if (!Matches(model, "ca7050fa600dfced6203354614ba129c2741707c4385cd1b705fae49cceb2cf6") ||
            !Matches(calculation, "05d5c4b29a57d7d530dcd154e51658dfdf08d3204ae011a4db63c25ddfbd85e7"))
            return fallback;

        var draft = compilation.GetTypeByMetadataName("FactorySimulator.Draft");
        if (!Immutable(draft)) return fallback;
        var arrays = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var p in draft!.GetMembers().OfType<IPropertySymbol>().Where(p => p.DeclaredAccessibility == Accessibility.Public))
        {
            if (p.Type.SpecialType == SpecialType.System_Decimal) continue;
            if (p.Type is not INamedTypeSymbol { TypeArguments: [var row] } type ||
                type.OriginalDefinition.ToDisplayString() != "System.Collections.Immutable.ImmutableArray<T>" ||
                !Immutable(row)) return fallback;
            arrays.Add(p.Name);
        }
        var source = CSharpSyntaxTree.ParseText(model!).GetRoot();
        var constructor = source.DescendantNodes().OfType<ConstructorDeclarationSyntax>().Single();
        var assignments = constructor.Body!.Statements.OfType<ExpressionStatementSyntax>()
            .Select(s => (AssignmentExpressionSyntax)s.Expression).ToDictionary(a => a.Left.ToString(), a => a.Right);
        var nested = constructor.DescendantNodes().OfType<LocalFunctionStatementSyntax>()
            .ToDictionary(f => f.Identifier.Text);
        var calculate = CSharpSyntaxTree.ParseText(calculation!).GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>().Single();
        var result = (ImplicitObjectCreationExpressionSyntax)calculate.Body!.Statements.OfType<ReturnStatementSyntax>().Single().Expression!;
        var cost = result.ArgumentList.Arguments[3].Expression;
        var prefix = calculate.ReplaceNode(cost, SyntaxFactory.LiteralExpression(SyntaxKind.NullLiteralExpression));

        // Reverse the projection through Factory's constructor, including Select(Step)
        // and Select(Machine). Validation can depend on additional input arrays.
        var expensive = new SortedSet<string>(Reads(prefix, "valid"), StringComparer.Ordinal);
        void Trace(SyntaxNode expr)
        {
            expensive.UnionWith(Reads(expr, "draft"));
            foreach (var id in expr.DescendantNodes().OfType<IdentifierNameSyntax>())
                if (nested.TryGetValue(id.Identifier.Text, out var body)) Trace(body);
        }
        foreach (string name in Reads(prefix, "factory").Distinct()) Trace(assignments[name]);
        if (!expensive.IsSubsetOf(arrays) || expensive.Count == 0) return fallback;

        // Retain source expression order, including null on zero output. Infer the
        // scalar input through the constructor and recover its independent range.
        var projection = cost.DescendantNodes().OfType<MemberAccessExpressionSyntax>().Single();
        var scalar = Reads(assignments[projection.Name.Identifier.Text], "draft").Single();
        var formula = cost.ReplaceNode(projection, SyntaxFactory.ParseExpression("input." + scalar).WithTriviaFrom(projection)).ToString();
        var rule = source.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Single(i => i.Expression.ToString() == "Number" && i.ArgumentList.Arguments[0].ToString() == "draft." + scalar);
        var max = rule.ArgumentList.Arguments[1].ToString();
        var scale = source.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Single(i => i.Expression.ToString() == "decimal.Round").ArgumentList.Arguments[1].ToString();

        // Opt-in extra evidence for dirty rates rebuilt on a price-only edit.
        // Unknown property types disable the structural path; decimal.Equals
        // would erase the scale and sign of zero.
        var rate = compilation.GetTypeByMetadataName("FactorySimulator.RateRow");
        if (rate == null || !Immutable(rate)) return fallback;
        var fields = rate.GetMembers().OfType<IPropertySymbol>().Where(p => p.DeclaredAccessibility == Accessibility.Public);
        var terms = new List<string>();
        foreach (var field in fields)
        {
            string x = "a." + field.Name, y = "b." + field.Name;
            string? term = field.Type.SpecialType switch
            {
                SpecialType.System_String => $"string.Equals({x}, {y}, System.StringComparison.Ordinal)",
                SpecialType.System_Int32 => $"{x} == {y}",
                SpecialType.System_Decimal => $"Bits({x}, {y})",
                _ => null
            };
            if (term == null) return fallback;
            terms.Add(term);
        }
        if (terms.Count == 0) return fallback;
        string Same(IEnumerable<string> names) =>
            string.Join(" && ", names.Select(n => n == "Rates"
                ? "(input.Rates == previous!.Rates || evidence == Evidence.Exact && Match(input, previous))"
                : $"input.{n} == previous!.{n}").DefaultIfEmpty("true"));
        return $$"""
            // <auto-generated/>
            #nullable enable
            using System;
            using FactorySimulator;
            namespace FactoryTrial;
            internal sealed partial class Automatic
            {
                internal static string Plan => "core={{string.Join("+", expensive)}} validate={{string.Join("+", arrays.Except(expensive))}} scalar={{scalar}}";
                private bool Reuse(Draft input)
                {
                    if (!({{Same(expensive)}})) return false;
                    if ((evidence is Evidence.Full or Evidence.Exact) && {{Same(arrays.Except(expensive))}})
                        return input.{{scalar}} is >= 0m and <= {{max}} &&
                            decimal.Round(input.{{scalar}}, {{scale}}) == input.{{scalar}};
                    Revalidations++;
                    return FactorySimulator.Factory.Validate(input).Count == 0;
                }

                private static bool Match(Draft x, Draft y)
                {
                    if (x.Rates.IsDefault || x.Rates.Length != y.Rates.Length) return false;
                    for (int i = 0; i < x.Rates.Length; i++)
                    {
                        var a = x.Rates[i];
                        var b = y.Rates[i];
                        if (a is null || b is null || !({{string.Join(" && ", terms)}})) return false;
                    }
                    return true;
                }

                private static bool Bits(decimal x, decimal y)
                {
                    Span<int> a = stackalloc int[4], b = stackalloc int[4];
                    decimal.GetBits(x, a);
                    decimal.GetBits(y, b);
                    return a.SequenceEqual(b);
                }

                private decimal? Cost(Draft input)
                {
                    decimal energy = saved!.Energy, output = saved.Output;
                    return {{formula}};
                }
            }
            """;
    }
}
