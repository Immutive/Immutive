using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;

// Change one wire or one function in the real example. The positive control
// checks generator dispatch. The parent project builds and executes its output.
string chart = Read("Invoice.mmd"), source = Read("Invoice.cs");
var core = MetadataReference.CreateFromFile(typeof(object).Assembly.Location);
int refused = 0;
Check("Original", chart, source, true);
Check("MissingPort", chart.Replace("Rate[/Rate/] -->|percent| Tax", ""), source);
Check("Cycle", chart.Replace("Net -->|net| Tax", "Total -->|net| Tax"), source);
Check("Unknown", chart.Replace("Tax[Tax]", "Tax[Unknown]"), source);
Check("WrongType", chart.Replace("Discount[/Discount/]", "Lines"), source);
Check("Clock", chart, source.Replace("net + tax;", "net + tax + System.Environment.TickCount;"));
Console.WriteLine($"Flow controls: 1 original, {refused} invalid variants rejected before emission.");
foreach (int n in new[] { 8, 62, 256, 1024 }) Chain.Run(n, core);

void Check(string name, string diagram, string code, bool valid = false)
{
    var input = CSharpCompilation.Create(name, [CSharpSyntaxTree.ParseText(code)], [core],
        new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
    var errors = input.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
    if (errors.Length > 0) throw new Exception(string.Join("\n", errors.Select(d => d.ToString())));
    var run = CSharpGeneratorDriver.Create([new FlowGenerator().AsSourceGenerator()], [new Diagram(diagram)])
        .RunGenerators(input).GetRunResult();
    var outputs = run.Results.Single().GeneratedSources;
    bool ok = valid ? run.Diagnostics.IsEmpty && outputs is [{ HintName: "Invoice.Flow.g.cs" }]
        : run.Diagnostics is [{ Id: "FLOW001", Severity: DiagnosticSeverity.Error }] && outputs.IsEmpty;
    if (!ok || run.Results.Single().Exception != null)
        throw new Exception($"{name}: {outputs.Length} sources, diagnostics [{string.Join(", ", run.Diagnostics)}]");
    if (!valid)
    {
        refused++;
        Console.WriteLine($"{name}: {run.Diagnostics[0].GetMessage()}");
    }
}

static string Read(string name)
{
    using var reader = new StreamReader(typeof(Diagram).Assembly.GetManifestResourceStream(name)!);
    return reader.ReadToEnd();
}

sealed class Diagram(string text) : AdditionalText
{
    public override string Path => "Invoice.mmd";
    public override SourceText GetText(CancellationToken cancellationToken = default) => SourceText.From(text, Encoding.UTF8);
}
