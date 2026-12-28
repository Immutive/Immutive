using System.Runtime.Loader;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;

var metadata = MetadataReference.CreateFromFile(typeof(object).Assembly.Location);
var options = new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary);
var consumer = CSharpCompilation.Create("Test", references: [metadata], options: options);
var ambient = consumer.AddSyntaxTrees(CSharpSyntaxTree.ParseText(
    "internal static class Helper { public static int Read(int x) => x + 27; }"));
using var reader = new StreamReader(typeof(Query).Assembly.GetManifestResourceStream("Calc0.calc")!);
var example = reader.ReadToEnd();
var files = Enumerable.Range(0, 16)
    .Select(i => new Query($"Calc{i}.calc", example.Replace("Calc0", $"Calc{i}"))).ToArray();

GeneratorDriver Fresh() => CSharpGeneratorDriver.Create([new IslandGenerator().AsSourceGenerator()], files,
    driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, true));
var driver = Fresh();
string initial = files[0].Body, edit = initial.Replace("x + 1", "x + 2");
string bad = initial.Replace("x + 1", "Helper.Read(x)");
Console.WriteLine("Revision            read analyzed emitted ISL001");
Test("initial", consumer, null, 16, 16);
Test("repeat", consumer, null, 0, 0);
Test("one formula", consumer, edit, 1, 1);
// Some hosts supply new file objects for every input. Reread all the texts,
// but parse only the changed one. Then replace all again with identical texts.
for (int round = 0; round < 2; round++)
{
    for (int i = 0; i < files.Length; i++)
    {
        var copy = new Query(files[i].Path, i == 1 ? files[i].Body.Replace("x + 1", "x + 3") : files[i].Body);
        driver = driver.ReplaceAdditionalText(files[i], copy);
        files[i] = copy;
    }
    Test(round == 0 ? "new files, edit" : "new files, same", consumer, null, 1 - round, 1 - round);
}
Test("comment", consumer, "// ignored\n" + edit, 1, 0);
Test("caller checked", ambient.WithOptions(options.WithOverflowChecks(true)), null, 0, 0);
Test("ambient call", ambient, bad, 1, 1, true);
Test("remove helper", consumer, null, 0, 0, true);
Test("cycle", consumer, initial.Replace("x + 1", "F1(x)"), 1, 1, true);
Test("wrong type", consumer, initial.Replace("int x", "bool x"), 1, 1, true);
Test("directive", consumer, "#define X\n" + initial, 1, 1, true);
Test("restore", consumer, initial, 1, 1);

// Two different paths would otherwise produce the same generated hint.
var more = new Query("other/Calc0.calc", initial);
var duplicate = driver.AddAdditionalTexts([more]).RunGenerators(consumer).GetRunResult().Results.Single();
if (duplicate.GeneratedSources.Length != 15 || duplicate.Diagnostics.Length != 2 ||
    duplicate.Diagnostics.Any(d => d.Id != "ISL001")) throw new Exception("Duplicate name");
Console.WriteLine("Two files called Calc0.calc rejected without a hint collision.");

void Test(string label, CSharpCompilation input, string? replacement, int bind, int emit, bool invalid = false)
{
    if (replacement != null)
    {
        var changed = new Query(files[0].Path, replacement);
        driver = driver.ReplaceAdditionalText(files[0], changed);
        files[0] = changed;
    }
    driver = driver.RunGeneratorsAndUpdateCompilation(input, out var output, out var diagnostics);
    var result = driver.GetRunResult().Results.Single();
    var reference = Fresh().RunGenerators(input).GetRunResult().Results.Single();
    static IEnumerable<string> Code(GeneratorRunResult r) => r.GeneratedSources.Select(s => s.HintName + s.SourceText);
    static IEnumerable<string> Errors(GeneratorRunResult r) => r.Diagnostics.Select(d => d.ToString());
    int Count(string name) => result.TrackedSteps[name].SelectMany(step => step.Outputs)
        .Count(value => value.Reason != IncrementalStepRunReason.Cached);
    int r = Count("Read"), a = Count("Analyze"), e = Count("SourceOutput");
    Console.WriteLine($"{label,-15} {r,7} {a,7} {e,7} {diagnostics.Length,6}");
    if (a != bind || e != emit || !Code(result).SequenceEqual(Code(reference)) ||
        !Errors(result).SequenceEqual(Errors(reference)) || diagnostics.Length != (invalid ? 1 : 0) ||
        diagnostics.Any(d => d.Id != "ISL001") || result.GeneratedSources.Length != (invalid ? 15 : 16))
        throw new Exception(label + string.Join("\n", diagnostics));
    if (invalid) return;
    using var image = new MemoryStream();
    var built = output.Emit(image);
    if (!built.Success) throw new Exception(string.Join("\n", built.Diagnostics));
    var assembly = new AssemblyLoadContext(label, isCollectible: true);
    try
    {
        image.Position = 0;
        var dll = assembly.LoadFromStream(image);
        // Compile exactly these closed declarations as ordinary C# with their
        // specified arithmetic policy. External consumer options do not apply.
        using var source = new MemoryStream();
        var original = CSharpCompilation.Create("Plain", files.Select(f => CSharpSyntaxTree.ParseText(f.Body)),
            [metadata], options).Emit(source);
        if (!original.Success) throw new Exception(string.Join("\n", original.Diagnostics));
        source.Position = 0;
        var plain = assembly.LoadFromStream(source);
        for (int i = 0; i < files.Length; i++)
        {
            var run = dll.GetType($"Closed.Calc{i}")!.GetMethod("Run")!.CreateDelegate<Func<int, int>>();
            var ordinary = plain.GetType($"Calc{i}")!.GetMethod("F7")!.CreateDelegate<Func<int, int>>();
            foreach (var x in new[] { int.MinValue, 0, 42, int.MaxValue })
                if (run(x) != ordinary(x)) throw new Exception(label);
        }
    }
    finally { assembly.Unload(); }
}
sealed class Query(string path, string body) : AdditionalText
{
    public override string Path { get; } = path;
    public string Body { get; } = body;
    public override SourceText GetText(CancellationToken cancellationToken = default) => SourceText.From(Body, Encoding.UTF8);
}
