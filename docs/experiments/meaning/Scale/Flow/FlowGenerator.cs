using System.Text;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

// Executable subset of Mermaid flowchart LR. Each edge connects one named input.
// Shapes are explicit, with one trusted library component (Running) for a line store.
[Generator]
public sealed class FlowGenerator : IIncrementalGenerator
{
    private static readonly DiagnosticDescriptor Invalid = new("FLOW001", "Invalid data flow", "{0}",
        "Flow", DiagnosticSeverity.Error, true);

    private const string Id = @"[A-Z][A-Za-z0-9_]*";
    private static readonly Regex Edge = new(
        $@"^({Id})(?:\[\((\1)\)\]|\[/(\1)/\])?\s*-->(?:\|([a-z][A-Za-z0-9_]*)\|)?\s*({Id})(?:\[({Id})\]|\(\[(\5)\]\))?$",
        RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var diagrams = context.AdditionalTextsProvider.Where(f => f.Path.EndsWith(".mmd", StringComparison.Ordinal));
        context.RegisterSourceOutput(diagrams.Combine(context.CompilationProvider), static (ctx, pair) =>
        {
            var file = pair.Left;
            var name = Path.GetFileNameWithoutExtension(file.Path);
            var text = file.GetText(ctx.CancellationToken);
            try
            {
                if (text == null || !Regex.IsMatch(name, $"^{Id}$") || pair.Right.GetTypeByMetadataName(name)
                    is not { IsStatic: true, IsFileLocal: false, Arity: 0 } owner ||
                    !owner.DeclaringSyntaxReferences.All(r => r.GetSyntax() is ClassDeclarationSyntax t &&
                        t.Modifiers.Any(SyntaxKind.PartialKeyword)))
                    throw new Error($"Expected a matching static partial class for {name}.");
                ctx.AddSource(name + ".Flow.g.cs", Compile(name, text, owner, pair.Right));
            }
            catch (Error e)
            {
                Location loc = Location.None;
                if (text != null && e.Line >= 0)
                {
                    var span = text.Lines[e.Line].Span;
                    loc = Location.Create(file.Path, span, text.Lines.GetLinePositionSpan(span));
                }
                ctx.ReportDiagnostic(Diagnostic.Create(Invalid, loc, e.Message));
            }
        });
    }

    private sealed class Error(string message, int line = -1) : Exception(message)
    {
        public int Line => line;
    }

    private sealed class Vertex(string key)
    {
        public string Key => key;
        public string? Kind;
        public int Line;
        public readonly Dictionary<string, (Vertex From, int Line)> Ports = new(StringComparer.Ordinal);
        public readonly List<Vertex> Outgoing = [];
        public string Type = "";
        public string Expression = "";
        public int Need;
        public bool Input => Kind is "store" or "external";
        public string Access => Input ? $"value.@{Key}" : $"this.@{Key}";
        public string Changed => "__changed" + Key;
    }

    private static string Compile(string name, SourceText source, INamedTypeSymbol owner, Compilation compilation)
    {
        Dictionary<string, Vertex> nodes = new(StringComparer.Ordinal);
        Vertex Get(string id)
        {
            if (!nodes.TryGetValue(id, out var v)) nodes[id] = v = new(id);
            return v;
        }
        bool header = false;
        foreach (var line in source.Lines)
        {
            var s = line.ToString().Trim();
            if (s == "" || s.StartsWith("%%", StringComparison.Ordinal)) continue;
            if (!header && s == "flowchart LR") { header = true; continue; }
            var m = Edge.Match(s);
            if (!header || !m.Success) throw new Error("Expected flowchart LR, then a named edge per line.", line.LineNumber);
            string Part(int index) => m.Groups[index].Value;
            var from = Get(Part(1));
            var target = Get(Part(5));
            void Label(Vertex v, string label)
            {
                if (v.Kind != null && v.Kind != label) throw new Error("Conflicting node " + v.Key, line.LineNumber);
                v.Kind = label;
                v.Line = line.LineNumber;
            }
            if (Part(2) != "") Label(from, "store");
            if (Part(3) != "") Label(from, "external");
            if (Part(6) != "") Label(target, Part(6));
            if (Part(7) != "") Label(target, "sink");
            if (!target.Ports.TryAdd(Part(4), (from, line.LineNumber)))
                throw new Error($"Duplicate wire to {target.Key}.{Part(4)}", line.LineNumber);
            from.Outgoing.Add(target);
        }

        if (!nodes.Values.Any(n => n.Kind == "sink")) throw new Error("A graph needs an output.");
        Queue<Vertex> ready = new();
        foreach (var v in nodes.Values)
        {
            if (v.Kind == null || v.Input != (v.Ports.Count == 0) || (v.Kind == "sink") != (v.Outgoing.Count == 0))
                throw new Error($"Missing declaration or wrong direction at {v.Key}", v.Line);
            v.Need = v.Ports.Count;
            if (v.Need == 0) ready.Enqueue(v);
        }
        string[] reserved = ["Input", "Snapshot", "Update"];
        if (nodes.Keys.Any(reserved.Contains)) throw new Error("Input, Snapshot and Update are reserved names.");
        List<Vertex> ordered = [];
        while (ready.TryDequeue(out var v))
        {
            ordered.Add(v);
            foreach (var dest in v.Outgoing) if (--dest.Need == 0) ready.Enqueue(dest);
        }
        if (ordered.Count != nodes.Count) throw new Error("Cycle. Expose the previous version as a separate input.");
        foreach (var v in ordered)
        {
            if (v.Kind == "store") { v.Type = "global::Order"; continue; }
            if (v.Kind == "external") { v.Type = "decimal"; continue; }
            string Port(string pin, string expected)
            {
                if (!v.Ports.TryGetValue(pin, out var wire))
                    throw new Error($"Missing wire to {v.Key}.{pin}", v.Line);
                if (wire.From.Type != expected)
                    throw new Error($"Expected {expected} at {v.Key}.{pin}, got {wire.From.Type}.", wire.Line);
                return wire.From.Access;
            }
            if (v.Kind == "sink")
            {
                if (v.Ports.Count != 1 || !v.Ports.TryGetValue("", out var wire) || wire.From.Input)
                    throw new Error($"Output {v.Key} needs one computation.", v.Line);
                v.Type = wire.From.Type;
                v.Expression = wire.From.Access;
            }
            else if (v.Kind == "Running")
            {
                if (v.Ports.Count != 1) throw new Error("Running takes one order.", v.Line);
                v.Type = "decimal";
                v.Expression = Port("order", "global::Order");
            }
            else
            {
                if (owner.GetMembers(v.Kind!).OfType<IMethodSymbol>().ToArray() is not [var method])
                    throw new Error($"Expected one function {name}.{v.Kind}", v.Line);
                var proof = new Proof(compilation);
                proof.Inspect(method);
                if (proof.Rejection != null) throw new Error(proof.Rejection, v.Line);
                if (method.Parameters.Length != v.Ports.Count) throw new Error("Port count at " + v.Key, v.Line);
                var args = method.Parameters.Select(p => Port(p.Name, Scalar(p.Type)));
                v.Type = Scalar(method.ReturnType);
                v.Expression = $"@{name}.@{v.Kind}({string.Join(", ", args)})";
            }
        }
        return Emit(ordered);

        static string Scalar(ITypeSymbol type) => type.SpecialType switch
        {
            SpecialType.System_Decimal => "decimal",
            SpecialType.System_Boolean => "bool",
            _ => throw new Error("Only decimal and bool ports are supported.")
        };

        string Emit(List<Vertex> list)
        {
            StringBuilder b = new();
            void Add(string s) => b.AppendLine(s);
            var parameters = list.Where(n => n.Input).Select(n => $"{n.Type} @{n.Key}");
            Add("// <auto-generated/>");
            Add("#nullable enable");
            Add($"static partial class @{name} {{");
            Add($"    public readonly record struct Input({string.Join(", ", parameters)});");
            Add("""
                public static Snapshot Capture(Input value) => new(value, null, null);
                public sealed class Snapshot {
                    private readonly Input __source;
                    public Snapshot Update(Input value, global::System.Action<string, bool, bool>? inspect = null)
                        => new(value, this, inspect);
            """);
            foreach (var v in list.Where(v => !v.Input))
            {
                if (v.Kind == "Running") Add($"        private readonly global::Running __state{v.Key};");
                if (v.Kind == "sink") Add($"        public {v.Type} @{v.Key} => {v.Expression};");
                else Add($"        public {v.Type} @{v.Key} {{ get; }}");
            }
            Add("        internal Snapshot(Input value, Snapshot? old, global::System.Action<string, bool, bool>? inspect) {");
            Add("            __source = value;");
            foreach (var v in list.Where(v => v.Kind != "sink"))
            {
                string id = v.Key;
                string before = v.Input ? $"old.__source.@{id}" : $"old.@{id}";
                if (!v.Input)
                {
                    string test = string.Join(" || ", v.Ports.Values.Select(w => w.From.Changed));
                    Add($"            bool __run{id} = {test};");
                    if (v.Kind == "Running")
                    {
                        Add($"            __state{id} = old == null ? global::Running.Capture({v.Expression}) :");
                        Add($"                __run{id} ? old.__state{id}.Update({v.Expression}) : old.__state{id};");
                        Add($"            this.@{id} = __state{id}.Total;");
                    }
                    else Add($"            this.@{id} = __run{id} ? {v.Expression} : old!.@{id};");
                }
                string compare = v.Type switch
                {
                    "global::Order" => $"!object.ReferenceEquals({v.Access}.Lines, {before}.Lines)",
                    "decimal" => $"!global::MoneySum.Identical({v.Access}, {before})",
                    _ => $"{v.Access} != {before}"
                };
                Add($"            bool {v.Changed} = old == null || {compare};");
                if (!v.Input) Add($"            inspect?.Invoke(\"{id}\", __run{id}, {v.Changed});");
            }
            Add("        }\n    }\n}");
            return b.ToString();
        }
    }
}
