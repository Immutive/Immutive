using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using Immutive.SemanticsAnalysis;

internal static partial class OssSurvey
{
    // Separate Roslyn model for the selected Math.NET declarations. Keep the two
    // additional files for binding only. Never load or execute the emitted image.
    internal static void RunMathNet(string sourceRoot, string references, string selection, string? sdk = null)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        var watch = Stopwatch.StartNew();
        var files = Snapshot(Path.Combine(sourceRoot, "mathnet"), Pins.Single(p => p.Name == "mathnet").Digest);
        var context = Snapshot(Path.Combine(sourceRoot, "mathnet-context"),
            "024f6c5ec2dccd6dcf91b1eed41d819df3c59334147ce86f6c69a7a65a1eb067");
        var refs = Snapshot(references, "fd888d7d852e5753086892667caf7a62cc3b89f58fe977da2c0322137838aa44", "*.dll");
        var parse = new CSharpParseOptions(LanguageVersion.CSharp14, DocumentationMode.Parse);
        var compilation = CSharpCompilation.Create("MathNet.Numerics",
            files.Concat(context).Select(f =>
                CSharpSyntaxTree.ParseText(SourceText.From(f.Data, f.Data.Length, Encoding.UTF8), parse, f.Path)),
            refs.Select(f => MetadataReference.CreateFromImage(f.Data, filePath: f.Path)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: OptimizationLevel.Release,
                deterministic: true, concurrentBuild: false));
        using var stream = new MemoryStream();
        var emitted = compilation.Emit(stream);
        if (!emitted.Success) throw new InvalidDataException(string.Join("\n", emitted.Diagnostics
            .Where(d => d.Severity == DiagnosticSeverity.Error).Take(5)));
        byte[] image = stream.ToArray();
        Console.Error.WriteLine($"emit_ms={watch.Elapsed.TotalMilliseconds:F2} sha256={Convert.ToHexStringLower(SHA256.HashData(image))}");
        if (selection is "--storage-routes" or "--storage-returns")
        {
            StorageRoutes.Report(StorageCalibration.KnownImages(image, sdk!), selection == "--storage-returns");
            return;
        }
        if (selection == "--storage-origins")
        {
            StorageOrigins.Report(StorageCalibration.KnownImages(image, sdk!));
            return;
        }
        if (selection is "--storage-signatures" or "--storage-prefix-data")
        {
            StorageEntries.Signatures(StorageCalibration.KnownImages(image, sdk!), selection == "--storage-prefix-data");
            return;
        }
        if (selection == "--storage-field-prefixes")
        {
            StorageFieldPrefixes.Report(StorageCalibration.KnownImages(image, sdk!));
            return;
        }
        if (selection == "--storage-leaves")
        {
            StorageLeaves.Report(StorageCalibration.KnownImages(image, sdk!));
            return;
        }
        if (selection == "--storage-entries")
        {
            StorageEntries.Report(StorageCalibration.KnownImages(image, sdk!));
            return;
        }
        if (selection is "--storage-calibration" or "--storage-witness" or "--storage-demand-witness")
        {
            StorageCalibration.Report(StorageCalibration.KnownImages(image, sdk!), refine: selection != "--storage-calibration",
                demand: selection == "--storage-demand-witness");
            return;
        }
        if (selection == "--storage-demand")
        {
            StorageDemandScope.Report(image, sdk!);
            return;
        }
        if (selection == "--mathnet-getters")
        {
            MathNetGetters.Compare(compilation, files.Count, image);
            return;
        }
        Console.WriteLine("model\tlocation\tselector\tquery\tcomplete\tevidence");
        var warm = new AnalysisSession(compilation);
        Dictionary<string, HeapSummary>? previous = selection == "--mathnet-edits" ? [] : null;
        Scan(compilation, files.Count, "source", warm, previous);
        Scan(compilation, files.Count, "IL", new AnalysisSession(implementation: image));
        Scan(compilation, files.Count, "IL-after-init", new AnalysisSession(implementation: image));
        if (previous != null) CompareEdits(compilation, warm, previous);
        using var process = Process.GetCurrentProcess();
        Console.Error.WriteLine($"total_ms={watch.Elapsed.TotalMilliseconds:F2} cpu_ms={process.TotalProcessorTime.TotalMilliseconds:F2} peak_B={process.PeakWorkingSet64} allocated_B={GC.GetTotalAllocatedBytes(true)}");
    }

    private static readonly SymbolDisplayFormat Names = SymbolDisplayFormat.CSharpErrorMessageFormat
        .RemoveMiscellaneousOptions(SymbolDisplayMiscellaneousOptions.EscapeKeywordIdentifiers);

    private static string? Word(ITypeSymbol type) => type.SpecialType switch
    {
        SpecialType.System_Int32 => "int", SpecialType.System_UInt32 => "uint",
        SpecialType.System_Int64 => "long", SpecialType.System_UInt64 => "ulong", _ => null
    };

    private static void Scan(CSharpCompilation compilation, int selected, string view, AnalysisSession session,
        Dictionary<string, HeapSummary>? previous = null)
    {
        string? Heap(ITypeSymbol type) => type switch
        {
            { SpecialType: SpecialType.System_Int32 } => "int",
            IArrayTypeSymbol { IsSZArray: true, ElementType.SpecialType: SpecialType.System_Int32 } => "int[]",
            INamedTypeSymbol { TypeKind: TypeKind.Class, IsGenericType: false, ContainingType: null, IsFileLocal: false } t
                when SymbolEqualityComparer.Default.Equals(compilation.Assembly, t.ContainingAssembly)
                => t.ToDisplayString(Names),
            _ => null
        };

        var keys = new HashSet<string>(StringComparer.Ordinal);
        int all = 0, statics = 0, queries = 0, complete = 0;
        foreach (var tree in compilation.SyntaxTrees.Take(selected))
        {
            var model = compilation.GetSemanticModel(tree);
            foreach (var method in tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>())
            {
                all++;
                var m = model.GetDeclaredSymbol(method) ?? throw new InvalidDataException(tree.FilePath);
                if (!m.IsStatic) continue;
                statics++;
                if (m.MethodKind != MethodKind.Ordinary || m.IsGenericMethod || m.RefKind != RefKind.None ||
                    m.ContainingType is not { IsGenericType: false, ContainingType: null, IsFileLocal: false } ||
                    m.Parameters.Any(p => p.RefKind is not (RefKind.None or RefKind.Ref)) ||
                    method.Body == null && method.ExpressionBody == null) continue;
                var parameters = m.Parameters;
                string? word = Word(m.ReturnType);
                bool words = word != null && parameters.All(p => Word(p.Type) == word);
                bool predicate = m.ReturnType.SpecialType == SpecialType.System_Boolean &&
                    parameters is [{ RefKind: RefKind.None } arg] && Word(arg.Type) != null;
                bool heap = (m.ReturnsVoid || Heap(m.ReturnType) != null) &&
                    parameters.All(p => p.RefKind == RefKind.Ref ? Word(p.Type) == "int" : Heap(p.Type) != null);
                if (!(words || predicate || heap)) continue;
                var args = parameters.Select(p => (p.RefKind == RefKind.Ref ? "ref " : "") +
                    (heap ? Heap(p.Type) : Word(p.Type)));
                string key = $"{m.ContainingType.ToDisplayString(Names)}.{m.MetadataName}({string.Join(",", args)})";
                if (!keys.Add(key)) throw new InvalidDataException(key);
                string location = $"{tree.FilePath}({method.GetLocation().GetLineSpan().StartLinePosition.Line + 1})";
                bool any = false;
                void Report(string relation, ISemanticSummary result)
                {
                    queries++;
                    any |= result.Complete;
                    if (result is HeapSummary h0) previous?.Add(key, h0);
                    if (result is PredicateSummary { Complete: true } bdd) MathNetChecks.Check(bdd);
                    if (result is HeapSummary { Complete: true } body) MathNetHeapChecks.Check(body);
                    if (result.Complete && (result.Method != key ||
                        (view == "IL-after-init") != (result.RequiredInitialization != null)))
                        throw new InvalidDataException(key);
                    var evidence = result switch
                    {
                        { Complete: false } => result.Reason,
                        PredicateSummary b => $"true={b.Count(PredicateOutcome.True)} false={b.Count(PredicateOutcome.False)} overflow={b.Count(PredicateOutcome.Overflow)}",
                        HeapSummary h => Effects(h.AnalyzeEffects()),
                        _ => ""
                    };
                    Console.WriteLine($"{view}\t{location}\t{key}\t{relation}\t{result.Complete}\t{evidence}");
                }
                if (view == "IL-after-init")
                {
                    if (predicate) Report("predicate", session.AnalyzePredicateAfterInitialization(key));
                    if (words) Report("words", session.AnalyzeWordsAfterInitialization(key));
                    if (heap) Report("heap", session.AnalyzeHeapAfterInitialization(key));
                }
                else
                {
                    if (predicate) Report("predicate", session.AnalyzePredicate(key));
                    if (words) Report("words", session.AnalyzeWords(key));
                    if (words && word == "int")
                    {
                        Report("int", session.Analyze(key));
                        Report("affine", session.AnalyzeAffine(key));
                        if (parameters is [{ RefKind: RefKind.None }]) Report("termination", session.AnalyzeTermination(key));
                    }
                    if (heap) Report("heap", session.AnalyzeHeap(key));
                }
                if (any) complete++;
            }
        }
        Console.Error.WriteLine($"{view} declarations={all}, static={statics}, candidates={keys.Count}, queries={queries}, any_complete={complete}");
    }

    private static string Effects(HeapEffectSummary e) =>
        $"effects={e.Complete} no_read={e.NoExternalRead} no_write={e.NoExternalWrite} no_escape={e.NoEscape} {e.Reason}";
}
