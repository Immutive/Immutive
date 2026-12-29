using Immutive.Purity;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;
using static Microsoft.CodeAnalysis.Operations.BinaryOperatorKind;
using static Microsoft.CodeAnalysis.SpecialType;

[Generator]
public sealed class Classifier : IIncrementalGenerator
{
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var inputs = context.SyntaxProvider.ForAttributeWithMetadataName("ObserveAttribute",
            static (node, _) => node is ClassDeclarationSyntax,
            static (item, _) => ((INamedTypeSymbol)item.TargetSymbol, item.SemanticModel.Compilation));
        context.RegisterSourceOutput(inputs, static (ctx, item) =>
        {
            var (type, compilation) = item;
            try { new Analysis(compilation, ctx.CancellationToken).Emit(type, ctx); }
            catch (Unsupported failure)
            {
                ctx.ReportDiagnostic(Diagnostic.Create(Rejected, failure.Site, failure.Message));
            }
        });
    }

    private static readonly DiagnosticDescriptor Rejected = new("OBS001", "No exact classifier",
        "Cannot derive observations: {0}", "Observation", DiagnosticSeverity.Error, true);
    private sealed class Unsupported(Location site, string reason) : Exception(reason)
    {
        public Location Site { get; } = site;
    }

    private sealed class Analysis(Compilation compilation, CancellationToken token)
    {
        private readonly Dictionary<ISymbol, Func<int[], bool>> predicates = new(SymbolEqualityComparer.Default);
        private readonly Dictionary<ISymbol, int> fields = new(SymbolEqualityComparer.Default);
        private readonly List<SortedSet<int>> cuts = [];
        private IMethodSymbol[] methods = [];
        private int cellNumber;

        public void Emit(INamedTypeSymbol type, SourceProductionContext context)
        {
            var site = type.Locations[0];
            methods = type.GetMembers().OfType<IMethodSymbol>()
                .Where(m => m.MethodKind == MethodKind.Ordinary).ToArray();
            if (type.IsFileLocal || !type.IsStatic || !type.ContainingNamespace.IsGlobalNamespace || type.ContainingType != null ||
                type.IsGenericType || type.DeclaringSyntaxReferences.Length != 1 || methods.Length is < 1 or > 16)
                throw new Unsupported(site, "Use a top-level static class with 1 to 16 predicates.");
            if (methods[0].Parameters is not [{ Type: INamedTypeSymbol row }] ||
                row.DeclaringSyntaxReferences is not [var source] ||
                source.GetSyntax(token) is not RecordDeclarationSyntax { ParameterList: { } args, Members.Count: 0 } ||
                row.IsFileLocal || !row.IsReadOnly || !row.IsValueType || row.IsGenericType || row.ContainingType != null ||
                !row.ContainingNamespace.IsGlobalNamespace || args.Parameters.Count is < 1 or > 16)
                throw new Unsupported(site, "Use a positional readonly record struct with int and bool fields.");

            if (row.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() == "System.Runtime.InteropServices.StructLayoutAttribute") ||
                args.Parameters.Any(p => p.AttributeLists.Count != 0))
                throw new Unsupported(site, "Independent fields required. Layout and parameter attributes are unsupported.");

            var names = args.Parameters.Select(p => p.Identifier.ValueText).ToArray();
            bool[] flags = new bool[names.Length];
            for (int i = 0; i < names.Length; i++)
            {
                if (row.GetMembers(names[i]) is not [IPropertySymbol p] ||
                    p.Type.SpecialType is not (System_Int32 or System_Boolean) ||
                    p.DeclaringSyntaxReferences is not [var decl] || decl.GetSyntax(token) is not ParameterSyntax)
                    throw new Unsupported(site, "Only positional int and bool properties are supported.");
                fields.Add(p, i);
                flags[i] = p.Type.SpecialType == System_Boolean;
                cuts.Add(flags[i] ? [0] : [int.MinValue]);
            }

            foreach (var method in methods)
            {
                var loc = method.Locations[0];
                if (method.Name == "Rules" || method.Name == type.Name + "Index")
                    throw new Unsupported(loc, "Name conflicts with the generated schema.");
                if (method.Parameters is not [var input] || !SymbolEqualityComparer.Default.Equals(input.Type, row) ||
                    method.ReturnType.SpecialType != System_Boolean || !method.IsStatic ||
                    !method.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() == "Immutive.Purity.PureAttribute"))
                    throw new Unsupported(loc, "Mark each bool predicate [Pure] and pass the same row type.");
                // Analyze even when the consumer suppresses a warning. Absence of a finding is insufficient:
                // below we *also* require a closed, total grammar with no user code in getters/operators.
                var marker = compilation.Assembly.GetTypeByMetadataName("Immutive.Purity.PureAttribute") ??
                    throw new Unsupported(loc, "Missing Purity marker.");
                var contracts = new Contracts(compilation.Assembly, marker);
                var assumptions = Assumptions.Read(compilation, contracts, token);
                var finding = new Inspection(compilation, token, contracts, assumptions,
                    d => throw new Unsupported(d.Location, d.Id + " " + d.GetMessage())).Check(method, loc);
                if (finding != null) throw new Unsupported(finding.Location, finding.Id + " " + finding.GetMessage());
            }
            var observers = methods.Select(Parse).ToArray();
            int size = 1;
            foreach (var set in cuts)
            {
                if (size > 4096 / set.Count) throw new Unsupported(site, "More than 4096 interval cells.");
                size *= set.Count;
            }

            // Axis-aligned comparisons are constant on each cell. Use one representative per cell.
            var points = cuts.Select(c => c.ToArray()).ToArray();
            var examples = new SortedDictionary<int, string>();
            var scores = new Dictionary<int, long>();
            var values = new int[names.Length];
            string Literal(int i) => flags[i] ? values[i] == 1 ? "true" : "false" : values[i].ToString(System.Globalization.CultureInfo.InvariantCulture);
            string Tree(int i)
            {
                token.ThrowIfCancellationRequested();
                if (i == names.Length)
                {
                    cellNumber++;
                    int signature = 0;
                    for (int j = 0; j < observers.Length; j++)
                        if (observers[j](values)) signature |= 1 << j;
                    long score = values.Sum(x => Math.Abs((long)x));
                    if (!scores.TryGetValue(signature, out var best) || score < best)
                    {
                        scores[signature] = score;
                        examples[signature] = $"new @{row.Name}({string.Join(", ", Enumerable.Range(0, names.Length).Select(Literal))})";
                    }
                    return signature.ToString(System.Globalization.CultureInfo.InvariantCulture);
                }

                var parts = new List<(int Start, string Code)>();
                for (int cell = 0; cell < points[i].Length; cell++)
                {
                    int boundary = points[i][cell];
                    // Pick a small representative where possible, leaving the actual cut untouched.
                    int upper = cell + 1 == points[i].Length ? int.MaxValue : points[i][cell + 1] - 1;
                    values[i] = Math.Clamp(0, boundary, upper);
                    var child = Tree(i + 1);
                    if (parts.Count == 0 || parts[^1].Code != child) parts.Add((boundary, child));
                }
                string Branch(int lo, int hi)
                {
                    if (lo == hi) return parts[lo].Code;
                    int mid = (lo + hi + 1) / 2;
                    string left = Branch(lo, mid - 1), right = Branch(mid, hi);
                    return flags[i] ? $"(x.@{names[i]} ? {right} : {left})" :
                        $"(x.@{names[i]} < {parts[mid].Start.ToString(System.Globalization.CultureInfo.InvariantCulture)} ? {left} : {right})";
                }
                return Branch(0, parts.Count - 1);
            }

            var tree = Tree(0);
            var keys = methods.Select((m, j) => $"    internal static Condition<@{row.Name}> @{m.Name} => Rules[{j}];");
            context.AddSource(type.Name + ".Index.g.cs", $$"""
                // <auto-generated/>
                internal static class {{type.Name}}Index
                {
                    internal static readonly Schema<@{{row.Name}}> Rules = new(
                        [{{string.Join(", ", methods.Select(m => SymbolDisplay.FormatLiteral(m.Name, true)))}}],
                        [{{string.Join(", ", examples.Keys)}}],
                        [{{string.Join(", ", examples.Values)}}],
                        {{size}}, static x => {{tree}});
                {{string.Join("\n", keys)}}
                }
                """);
        }

        private Func<int[], bool> Parse(IMethodSymbol method)
        {
            if (predicates.TryGetValue(method, out var known)) return known;
            if (method.DeclaringSyntaxReferences is not [var decl] ||
                decl.GetSyntax(token) is not MethodDeclarationSyntax { ExpressionBody.Expression: { } expression } ||
                compilation.GetSemanticModel(expression.SyntaxTree).GetOperation(expression, token) is not { } body)
                throw new Unsupported(method.Locations[0], "Use an expression body.");
            var result = Boolean(body, method.Parameters[0]);
            // Shared subexpressions can otherwise expand exponentially in a diamond of helper calls.
            int last = -1;
            bool value = false;
            bool Once(int[] a)
            {
                if (last != cellNumber) { value = result(a); last = cellNumber; }
                return value;
            }
            predicates.Add(method, Once);
            return Once;
        }

        private static bool Input(IOperation? op, IParameterSymbol parameter) =>
            op is IParameterReferenceOperation p && SymbolEqualityComparer.Default.Equals(p.Parameter, parameter);

        private Func<int[], bool> Boolean(IOperation op, IParameterSymbol input)
        {
            if (op.ConstantValue is { HasValue: true, Value: bool c }) return _ => c;
            if (op is IPropertyReferenceOperation p && Input(p.Instance, input) && fields.TryGetValue(p.Property, out int j)
                && p.Type?.SpecialType == System_Boolean)
            {
                cuts[j].Add(1);
                return a => a[j] != 0;
            }
            if (op is IInvocationOperation call && methods.Contains(call.TargetMethod, SymbolEqualityComparer.Default)
                && call.Arguments is [var arg] && Input(arg.Value, input)) return Parse(call.TargetMethod);
            if (op is IUnaryOperation { OperatorKind: UnaryOperatorKind.Not, OperatorMethod: null } neg)
            {
                var sub = Boolean(neg.Operand, input);
                return a => !sub(a);
            }
            if (op is IBinaryOperation { OperatorMethod: null, IsLifted: false } b)
            {
                if (b.LeftOperand.Type?.SpecialType == System_Boolean &&
                    b.RightOperand.Type?.SpecialType == System_Boolean)
                {
                    var l = Boolean(b.LeftOperand, input);
                    var r = Boolean(b.RightOperand, input);
                    return b.OperatorKind switch
                    {
                        ConditionalAnd or And => a => l(a) && r(a),
                        ConditionalOr or Or => a => l(a) || r(a),
                        BinaryOperatorKind.Equals => a => l(a) == r(a),
                        NotEquals or ExclusiveOr => a => l(a) != r(a),
                        _ => throw Reject(op)
                    };
                }
                bool reverse = b.LeftOperand.ConstantValue.HasValue;
                var field = reverse ? b.RightOperand : b.LeftOperand;
                var literal = reverse ? b.LeftOperand : b.RightOperand;
                if (field is IPropertyReferenceOperation f && Input(f.Instance, input) &&
                    fields.TryGetValue(f.Property, out int i) && f.Type?.SpecialType == System_Int32 &&
                    literal.ConstantValue is { HasValue: true, Value: int k })
                {
                    cuts[i].Add(k);
                    if (k < int.MaxValue) cuts[i].Add(k + 1);
                    Func<int, int, bool> compare = b.OperatorKind switch
                    {
                        LessThan => (x, y) => x < y, LessThanOrEqual => (x, y) => x <= y,
                        GreaterThan => (x, y) => x > y, GreaterThanOrEqual => (x, y) => x >= y,
                        BinaryOperatorKind.Equals => (x, y) => x == y, NotEquals => (x, y) => x != y,
                        _ => throw Reject(op)
                    };
                    return a => reverse ? compare(k, a[i]) : compare(a[i], k);
                }
            }
            throw Reject(op);
        }

        private static Unsupported Reject(IOperation op) =>
            new(op.Syntax.GetLocation(), $"Unsupported {op.Kind}. Use Boolean combinations of field-to-constant comparisons.");
    }
}
