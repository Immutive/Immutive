using System.Globalization;
using System.Diagnostics;
using System.Text.Json;
using System.ComponentModel.DataAnnotations;
using System.Reflection;
using Immutive.Invariants;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

var ja = CultureInfo.GetCultureInfo("ja");
var en = CultureInfo.GetCultureInfo("en");
string[] Messages(IReadOnlyList<Violation> list) => list.Select(v =>
    $"{v.Code}|{string.Join(",", v.Members)}|{v.GetMessage(ja)}|{v.GetMessage(en)}").ToArray();

if (args[0] == "extract")
{
    var watch = Stopwatch.StartNew();
    var source = File.ReadAllText("Model.cs");
    var contract = ReadContract(source);
    var elapsed = watch.Elapsed.TotalMilliseconds;
    int unsupported = 0;
    foreach (var alternative in new[] { "value >= 0", "checked(value + 1) > 0", "System.Math.Abs(value) > 0" })
    {
        try { ReadContract(source.Replace("value > 0", alternative)); }
        catch (NotSupportedException) { unsupported++; }
    }
    if (unsupported != 3) throw new Exception("unsupported expression accepted");
    Console.WriteLine(JsonSerializer.Serialize(new { contract, elapsed, unsupported }));
    return;
}

var actions = Cases.All();
if (args[0] == "bench")
{
    var selected = actions.Where(a => a.Name is "original" or "unsigned").ToArray();
    if (selected.Length != 2) throw new Exception();
    foreach (var inputs in new[] { new[] { 1, 2, 3, 2 }, new[] { 1, 4, 2, 0 } })
    {
        const int n = 120000;
        for (int iteration = -2; iteration < 12; iteration++)
        {
            foreach (var candidate in iteration % 2 == 0 ? selected : selected.Reverse())
            {
                var startBytes = GC.GetAllocatedBytesForCurrentThread();
                long start = Stopwatch.GetTimestamp();
                int total = 0;
                for (int i = 0; i < n; i++) total += candidate.Check(inputs[i & 3]);
                double ns = Stopwatch.GetElapsedTime(start).TotalNanoseconds / n;
                var bytes = (GC.GetAllocatedBytesForCurrentThread() - startBytes) / (double)n;
                if (iteration >= 0) Console.WriteLine(JsonSerializer.Serialize(
                   new { inputs, iteration, candidate.Name, ns, bytes, total }));
            }
        }
    }
    return;
}
foreach (var candidate in actions)
foreach (var input in args.Skip(1))
{
    var x = int.Parse(input);
    object Try()
    {
        try
        {
            var (ok, value, errors) = candidate.Try(x);
            return new { ok, value, errors = Messages(errors) };
        }
        catch (Exception e) { return new { exception = e.GetType().Name }; }
    }
    object Create()
    {
        try { return new { value = candidate.Create(x) }; }
        catch (InvariantException e) { return new { exception = e.GetType().Name, errors = Messages(e.Violations) }; }
        catch (Exception e) { return new { exception = e.GetType().Name }; }
    }
    Console.WriteLine(JsonSerializer.Serialize(new { candidate.Name, x, attempt = Try(), create = Create() }));
}

// This adapter only accepts the one known shape, Int32 v > constant.
// The attribute data comes from the actually loaded model. Do not generalize to unknown files.
static int[] ReadContract(string source)
{
    var range = typeof(Quantity).GetProperty("Value")!.GetCustomAttribute<RangeAttribute>()!;
    var rules = typeof(Quantity).GetMethods(BindingFlags.NonPublic | BindingFlags.Static)
        .Where(m => m.IsDefined(typeof(InvariantAttribute))).ToArray();
    if (rules is not [{ Name: "Positive" }] || rules[0].GetCustomAttribute<InvariantAttribute>()!
        is not { Members: ["Value"], Code: "RangeAttribute" } ||
        range.Minimum is not int lo || range.Maximum is not int hi || lo > hi) throw new NotSupportedException();
    var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
        .Select(p => MetadataReference.CreateFromFile(p));
    var tree = CSharpSyntaxTree.ParseText(source);
    var c = CSharpCompilation.Create("Read", [tree], references, new(OutputKind.DynamicallyLinkedLibrary));
    var model = c.GetSemanticModel(tree);
    var method = tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>().Single();
    if (c.GetDiagnostics().Any(d => d.Severity == DiagnosticSeverity.Error))
        throw new InvalidDataException("Unbound source");
    if (
        method.Identifier.ValueText != rules[0].Name || method.ExpressionBody == null ||
        model.GetOperation(method.ExpressionBody.Expression) is not IBinaryOperation
        { OperatorKind: BinaryOperatorKind.GreaterThan, OperatorMethod: null, IsLifted: false,
          LeftOperand: IParameterReferenceOperation { Parameter.Ordinal: 0, Type.SpecialType: SpecialType.System_Int32 },
          RightOperand: ILiteralOperation { ConstantValue.Value: int threshold } })
        throw new NotSupportedException();
    return [lo, hi, threshold];
}

internal record Case(string Name, Func<int, (bool,int?,IReadOnlyList<Violation>)> Try,
    Func<int, int> Create, Func<int, int> Check);
