using Microsoft.CodeAnalysis;

// Run this variant explicitly in the test driver instead of discovering both
// generators. A successful plan never retains a syntax tree or compilation.
internal sealed class ByValue(bool indexed) : IIncrementalGenerator
{
    private readonly record struct Node(string Name, string Type, int Index, string Body, string? Work,
        ulong Bit, ulong Direct, ulong AllInputs, int Stage) : IFormula;

    // Arrays belong exclusively to one plan. Compare contents, including
    // order: reordering positional parameters changes bit assignments.
    private sealed class Plan(string hint, string? space, string owner, string input, Node[] nodes, string[] properties)
        : IEquatable<Plan>
    {
        private string Hint { get; } = hint;
        private string? Space { get; } = space;
        private string Owner { get; } = owner;
        private string Input { get; } = input;
        private Node[] Nodes { get; } = nodes;
        private string[] Properties { get; } = properties;

        public bool Equals(Plan? other) => other != null && Hint == other.Hint && Space == other.Space &&
            Owner == other.Owner && Input == other.Input && Nodes.AsSpan().SequenceEqual(other.Nodes) &&
            Properties.AsSpan().SequenceEqual(other.Properties);
        public override bool Equals(object? obj) => Equals(obj as Plan);
        public override int GetHashCode() => Hint.GetHashCode(StringComparison.Ordinal);
        public Output Emit() => new(Hint, Emitter.Emit(Space, Owner, Input, Nodes, Properties), null);
    }

    private sealed record Analysis(Plan? Model, Diagnostic? Error);
    private sealed record Output(string? Hint, string? Text, Diagnostic? Error);

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        DeriveGenerator.RegisterHeaders(context);
        var plans = context.SyntaxProvider.ForAttributeWithMetadataName("DeriveAttribute",
            static (_, _) => true, (target, _) => Bind(target, indexed)).WithTrackingName("Bind");
        var output = plans.Select(static (x, _) => x.Model?.Emit() ?? new Output(null, null, x.Error))
            .WithTrackingName("Render");
        context.RegisterSourceOutput(output, static (c, result) =>
        {
            if (result.Error != null) c.ReportDiagnostic(result.Error);
            else c.AddSource(result.Hint!, result.Text!);
        });
    }

    private static Analysis Bind(GeneratorAttributeSyntaxContext target, bool indexed)
    {
        try
        {
            var (type, symbol) = DeriveGenerator.Validate(target);
            var (input, nodes, fields) = DeriveGenerator.Analyze(type, target.SemanticModel, indexed);
            var frozen = nodes.Select(n => new Node(n.Name, n.Type, n.Index, n.Body, n.Work, n.Bit, n.Direct,
                n.AllInputs, n.Stage)).ToArray();
            var space = symbol.ContainingNamespace;
            return new(new Plan(symbol.ToDisplayString() + ".g.cs", space.IsGlobalNamespace ? null : space.ToDisplayString(),
                symbol.Name, input, frozen, fields), null);
        }
        catch (Rejected e)
        {
            // Diagnostics need the current source location, even after a whitespace edit.
            return new(null, Diagnostic.Create(DeriveGenerator.Unsupported, e.Location, e.Message));
        }
    }
}
