using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

// Lower only the wiring. The actual graph, type checks, purity check and emitter
// are shared with the diagram front end (Scale/Flow).
internal record Wiring(string Chart, List<string> CallOrder)
{
    public static Wiring From(Compilation program)
    {
        var owner = program.GetTypeByMetadataName("Invoice")!;
        var sum = program.GetTypeByMetadataName("Pricing")!.GetMembers("Total").Single();
        var order = program.GetTypeByMetadataName("Order")!;
        if (owner.GetMembers("Quote") is not [IMethodSymbol { IsStatic: true, Arity: 0, IsAsync: false,
                RefKind: RefKind.None, ReturnType: INamedTypeSymbol { IsTupleType: true } result,
                DeclaringSyntaxReferences: [var declaration] } method] ||
            declaration.GetSyntax() is not MethodDeclarationSyntax { AttributeLists.Count: 0 } syntax ||
            program.GetSemanticModel(syntax.SyntaxTree).GetOperation(syntax) is not
                IMethodBodyOperation { BlockBody.Operations: [.., IReturnOperation { ReturnedValue: {} returned }] ops })
            throw new InvalidDataException("Use straight-line wiring returning a named tuple.");

        if (returned is IConversionOperation { IsImplicit: true, Conversion.IsIdentity: true } conversion)
            returned = conversion.Operand;
        if (returned is not ITupleOperation tuple)
            throw new InvalidDataException($"Expected a tuple of outputs, got {returned.Kind}.");
        var chart = new StringBuilder("flowchart LR\n");
        var calls = new List<string>();
        var symbols = new Dictionary<ISymbol, string>(SymbolEqualityComparer.Default);
        var ids = new HashSet<string>();
        static string Pascal(string text) => char.ToUpperInvariant(text[0]) + text[1..];
        string Name(string text)
        {
            var id = Pascal(text);
            if (!ids.Add(id))
                throw new InvalidDataException($"Two names collapse to {id}.");
            return id;
        }
        string Read(IOperation op)
        {
            ISymbol? symbol = op switch
            {
                IParameterReferenceOperation p => p.Parameter,
                ILocalReferenceOperation l => l.Local,
                _ => null
            };
            if (symbol == null || !symbols.TryGetValue(symbol, out string? source))
                throw new InvalidDataException($"Wire a local or parameter directly: {op.Syntax}");
            return source;
        }

        foreach (var p in method.Parameters)
        {
            var id = Name(p.Name);
            if (p.RefKind != RefKind.None || p.GetAttributes().Length != 0)
                throw new InvalidDataException("Only ordinary value parameters are supported.");
            symbols[p] = SymbolEqualityComparer.Default.Equals(p.Type, order) ? $"{id}[({id})]" :
                p.Type.SpecialType == SpecialType.System_Decimal ? $"{id}[/{id}/]" :
                throw new InvalidDataException($"Unsupported input {p}.");
        }
        foreach (var op in ops[..^1])
        {
            if (op is not IVariableDeclarationGroupOperation { Declarations:
                [{ Declarators: [{ Symbol: { RefKind: RefKind.None } local,
                    Initializer.Value: IInvocationOperation { Instance: null, TargetMethod: { IsStatic: true } target } call }] }] })
                throw new InvalidDataException($"Expected a single local bound to a static call: {op.Syntax}");
            var id = Name(local.Name);
            string kind;
            if (SymbolEqualityComparer.Default.Equals(target, sum)) kind = "Running";
            else if (SymbolEqualityComparer.Default.Equals(target.ContainingType, owner) && target.Name != "Running")
                kind = target.Name;
            else throw new InvalidDataException($"Foreign call {target}.");
            bool first = true;
            // Named arguments may occur in reverse order in C#.
            foreach (var arg in call.Arguments.OrderBy(a => a.Parameter?.Ordinal))
            {
                if (arg is not { ArgumentKind: ArgumentKind.Explicit, Parameter: { RefKind: RefKind.None } port,
                        InConversion.IsIdentity: true })
                    throw new InvalidDataException($"Expected an explicit input: {arg.Syntax}");
                string source = Read(arg.Value);
                chart.Append($"    {source} -->|{port.Name}| {id}{(first ? $"[{kind}]" : "")}\n");
                first = false;
            }
            if (first) throw new InvalidDataException("A computation needs a wire.");
            symbols[local] = id;
            calls.Add(id);
        }
        foreach (var (field, expression) in result.TupleElements.Zip(tuple.Elements))
        {
            var id = Name(field.Name);
            chart.Append($"    {Read(expression)} --> {id}([{id}])\n");
        }
        return new(chart.ToString(), calls);
    }
}
