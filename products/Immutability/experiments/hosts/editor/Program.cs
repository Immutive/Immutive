using System.IO.Compression;
using System.Reflection;
using System.Runtime.Loader;
using System.Security.Cryptography;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

if (args is not ([_] or [_, "--measure" or "--control" or "--dispatch" or "--scale" or "--cancel" or "--profile"
                            or "--shared" or "--shared-profile" or "--callbacks" or "--documents" or "--latency" or "--foreground"]))
    throw new ArgumentException("Pass a tested Immutive.Immutability nupkg and optionally --measure, --control, " +
        "--dispatch, --scale, --cancel, --profile, --shared, --shared-profile, --callbacks, --latency, --foreground or --documents.");
var folder = Directory.CreateTempSubdirectory();
try
{
    var library = Path.Combine(folder.FullName, "Immutive.Immutability.Analyzers.dll");
    using var package = File.OpenRead(args[0]);
    Console.WriteLine($"SHA-256 {Convert.ToHexString(SHA256.HashData(package))}");
    package.Position = 0;
    using var archive = new ZipArchive(package, ZipArchiveMode.Read);
    archive.GetEntry("analyzers/dotnet/cs/" + Path.GetFileName(library))!.ExtractToFile(library);
    var reference = new AnalyzerFileReference(library, new Loader());
    var analyzers = reference.GetAnalyzers(LanguageNames.CSharp);
    if (analyzers.Length != 1 || reference.GetGenerators(LanguageNames.CSharp).Length != 1)
        throw new InvalidOperationException("Expected one analyzer and one source generator.");
    var host = typeof(Workspace).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>();
    Console.WriteLine($"Runtime {Environment.Version}, Roslyn {host?.InformationalVersion}");

    using var workspace = new AdhocWorkspace();
    var platforms = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator);
    var runtime = Path.GetDirectoryName(typeof(object).Assembly.Location);
    var project = workspace.AddProject(ProjectInfo.Create(ProjectId.CreateNewId(), VersionStamp.Create(),
        "Editor", "Editor", LanguageNames.CSharp,
        compilationOptions: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary),
        parseOptions: new CSharpParseOptions(LanguageVersion.CSharp14),
        metadataReferences: platforms.Where(path => Path.GetDirectoryName(path) == runtime)
            .Select(path => MetadataReference.CreateFromFile(path)),
        analyzerReferences: [reference]));
    const string original = """
        using System.Collections.Generic;
        using System.Collections.Immutable;
        using Immutive.Immutability;
        [Immutable] sealed record Sample(ImmutableArray<int> Values);
        """;
    var id = workspace.AddDocument(project.Id, "Models.cs", SourceText.From(original)).Id;
    workspace.OpenDocument(id);
    const string initial = "ImmutableArray<int>";
    var start = original.IndexOf(initial, StringComparison.Ordinal);
    var position = original.IndexOf("Sample", StringComparison.Ordinal);
    var previous = initial;
    foreach (var (type, expectedId, expectedCause) in new[]
    {
        (initial, "", ""),
        ("int[]", "IMM001", "Sample.Values (array int[])"),
        ("IReadOnlyList<int>", "IMM002", "Sample.Values (unverified type IReadOnlyList<int>)"),
        (initial, "", "")
    })
    {
        if (previous != type)
        {
            var before = workspace.CurrentSolution.GetDocument(id)!;
            var text = await before.GetTextAsync();
            var edit = new TextChange(new TextSpan(start, previous.Length), type);
            if (!workspace.TryApplyChanges(before.WithText(text.WithChanges(edit)).Project.Solution))
                throw new InvalidOperationException("Could not edit the document.");
            previous = type;
        }
        var document = workspace.CurrentSolution.GetDocument(id)!;
        var compilation = (await document.Project.GetCompilationAsync())!;
        if (!workspace.IsDocumentOpen(id) ||
            (await document.GetTextAsync()).ToString() != original.Replace(initial, type) ||
            compilation.Assembly.GetTypeByMetadataName("Immutive.Immutability.ImmutableAttribute") is null)
            throw new InvalidOperationException("The editor text or generated attribute did not match.");
        var diagnostics = await compilation.WithAnalyzers(analyzers).GetAllDiagnosticsAsync();
        var issues = diagnostics.Where(d => d.Severity >= DiagnosticSeverity.Warning).ToArray();
        var matches = expectedId.Length == 0 ? issues.Length == 0 :
            issues is [var issue] && issue.Id == expectedId && issue.Severity == DiagnosticSeverity.Warning &&
            issue.Location.SourceTree == await document.GetSyntaxTreeAsync() &&
            issue.Location.SourceSpan == new TextSpan(position, "Sample".Length) &&
            issue.GetMessage().EndsWith(" at " + expectedCause, StringComparison.Ordinal);
        if (!matches)
            throw new InvalidOperationException($"Unexpected diagnostics for {type}: {string.Join(" | ", issues.AsEnumerable())}");
        Console.WriteLine($"{type} -> {issues.SingleOrDefault()?.ToString() ?? "clean"}");
    }
    if (args.Length == 2)
    {
        var template = workspace.CurrentSolution.GetProject(project.Id)!;
        if (args[1] is "--latency" or "--foreground")
            await Reanalysis.Latency(template, analyzers, args[1] == "--foreground");
        else if (args[1] == "--cancel")
            await Cancellation.Check(template, analyzers.Single());
        else if (args[1] is "--shared" or "--shared-profile" or "--callbacks")
            await Reanalysis.Shared(template, analyzers, args[1]);
        else if (args[1] == "--documents")
            await Reanalysis.Documents(template, analyzers);
        else if (args[1] == "--profile")
            await Reanalysis.Profile(template, analyzers);
        else if (args[1] is "--measure" or "--control" or "--dispatch")
            await Reanalysis.Measure(template, analyzers, 1000, 20, args[1]);
        else
            foreach (int size in new[] { 100, 1000, 5000 })
                await Reanalysis.Measure(template, analyzers, size, 4);
    }
}
finally
{
    folder.Delete(true);
}

sealed class Loader : IAnalyzerAssemblyLoader
{
    public void AddDependencyLocation(string path) { }
    public Assembly LoadFromPath(string path)
    {
        using var stream = File.OpenRead(path);
        return AssemblyLoadContext.Default.LoadFromStream(stream);
    }
}
