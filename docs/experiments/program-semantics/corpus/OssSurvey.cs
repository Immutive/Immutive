using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

// Source-only calibration. Never open a project, run a generator or load the target.
internal static partial class OssSurvey
{
    private static readonly (string Name, string Digest)[] Pins = [
        ("mathnet", "94064884cdd2aac613764f7562c4fb3d916f2bc582025856ab9f94f3f995a559"),
        ("umbraco", "a20c586b52c59657c8efb00290b6bd6f9121d5b25ba9fcce9bbc24a646f1f8df"),
        ("powertoys", "52f2e6db4a940a49a7b33ebf1fe4745e7ac0f57f23a695c1c21490c4323296b3")
    ];

    internal static void Run(string sourceRoot, string? only = null)
    {
        if (only != null && !Pins.Any(p => p.Name == only))
            throw new ArgumentException("Expected mathnet, umbraco or powertoys");
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        Console.WriteLine("# C# 14 regular source, no predefined symbols. Method declarations and invocation expressions are syntax counts.");
        Console.WriteLine("corpus\tsha256\tfiles\tbytes\tlines\tif_files\terror_files\terrors\tmethods\tmethod_bodies" +
            "\tmethods_in_error_files\tplain_static\tdispatch_marker\tother\tconstructors\tinvocations\tattributes\tsemantic_unknown" +
            "\tprepare_ms\tprepare_cpu_ms\tprepare_alloc_B\tscan_ms\tscan_cpu_ms\tscan_alloc_B\tprocess_peak_B\tmanaged_after_gc_B");
        using var process = Process.GetCurrentProcess();
        foreach (var (name, digest) in Pins)
        {
            if (only != null && only != name) continue;
            var result = Measure(Path.Combine(sourceRoot, name), digest, process);
            long retained = GC.GetTotalMemory(forceFullCollection: true);
            process.Refresh();
            Console.WriteLine($"{name}\t{digest}\t{result}\t{process.PeakWorkingSet64}\t{retained}");
        }
    }

    // Verify the exact byte arrays passed to Roslyn, in the same order as prepare.py.
    private static List<(string Path, byte[] Data)> Snapshot(string root, string expected, string pattern = "*.cs")
    {
        var files = new List<(string, byte[])>();
        var options = new EnumerationOptions {
            RecurseSubdirectories = true, IgnoreInaccessible = false, AttributesToSkip = FileAttributes.ReparsePoint,
            MatchCasing = MatchCasing.CaseSensitive
        };
        var paths = Directory.EnumerateFiles(root, pattern, options)
            .Select(p => Path.GetRelativePath(root, p).Replace(Path.DirectorySeparatorChar, '/'));
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (string path in paths.Order(StringComparer.Ordinal))
        {
            byte[] data = File.ReadAllBytes(Path.Combine(root, path));
            string digest = Convert.ToHexStringLower(SHA256.HashData(data));
            hash.AppendData(Encoding.UTF8.GetBytes($"{digest}  {path}\n"));
            files.Add((path, data));
        }
        if (Convert.ToHexStringLower(hash.GetHashAndReset()) != expected)
            throw new InvalidDataException($"Source set differs from the frozen selection in {root}");
        return files;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static string Measure(string root, string expected, Process process)
    {
        long allocated = GC.GetTotalAllocatedBytes(true);
        var cpu = process.TotalProcessorTime;
        long start = Stopwatch.GetTimestamp();
        var files = Snapshot(root, expected);
        long ready = Stopwatch.GetTimestamp();
        var readyCpu = process.TotalProcessorTime;
        long prepared = GC.GetTotalAllocatedBytes(true);

        var options = new CSharpParseOptions(LanguageVersion.CSharp14, DocumentationMode.Parse);
        var counts = new Counts();
        foreach (var (path, data) in files)
        {
            counts.Bytes += data.Length;
            counts.Lines += data.AsSpan().Count((byte)'\n') + (data.Length != 0 && data[^1] != '\n' ? 1 : 0);
            var text = SourceText.From(data, data.Length, Encoding.UTF8);
            counts.Scan(CSharpSyntaxTree.ParseText(text, options, path));
        }

        double scanMs = Stopwatch.GetElapsedTime(ready).TotalMilliseconds;
        var scanCpu = process.TotalProcessorTime - readyCpu;
        long scanned = GC.GetTotalAllocatedBytes(true) - prepared;
        double prepareMs = Stopwatch.GetElapsedTime(start, ready).TotalMilliseconds;
        return $"{files.Count}\t{counts}\t{prepareMs:F2}\t{(readyCpu - cpu).TotalMilliseconds:F2}\t{prepared - allocated}" +
            $"\t{scanMs:F2}\t{scanCpu.TotalMilliseconds:F2}\t{scanned}";
    }

    private sealed class Counts
    {
        internal long Bytes, Lines;
        private int conditional, errorFiles, errors, methods, bodies, recovered, plainStatic, dispatchMarker;
        private int constructors, invocations, attributes;

        internal void Scan(SyntaxTree tree)
        {
            int fileErrors = tree.GetDiagnostics().Count(d => d.Severity == DiagnosticSeverity.Error);
            errors += fileErrors;
            if (fileErrors != 0) errorFiles++;
            var root = tree.GetRoot();
            if (root.ContainsDirectives && root.DescendantTrivia().Any(t => t.IsKind(SyntaxKind.IfDirectiveTrivia)))
                conditional++;
            foreach (var node in root.DescendantNodes())
            {
                switch (node)
                {
                    case MethodDeclarationSyntax method: CountMethod(method, fileErrors != 0); break;
                    case ConstructorDeclarationSyntax: constructors++; break;
                    case InvocationExpressionSyntax: invocations++; break;
                    case AttributeSyntax: attributes++; break;
                }
            }
        }

        private void CountMethod(MethodDeclarationSyntax method, bool fileHasErrors)
        {
            methods++;
            if (fileHasErrors) recovered++;
            if (method.Body != null || method.ExpressionBody != null) bodies++;
            // Markers partition declarations. No claim about the bound target or the possible receivers.
            var modifiers = method.Modifiers;
            if (method.Parent is InterfaceDeclarationSyntax || method.ExplicitInterfaceSpecifier != null ||
                modifiers.Any(SyntaxKind.VirtualKeyword) || modifiers.Any(SyntaxKind.AbstractKeyword) ||
                modifiers.Any(SyntaxKind.OverrideKeyword)) dispatchMarker++;
            else if (modifiers.Any(SyntaxKind.StaticKeyword)) plainStatic++;
        }

        // Without binding or an effects model every method stays semantically unknown.
        public override string ToString() =>
            $"{Bytes}\t{Lines}\t{conditional}\t{errorFiles}\t{errors}\t{methods}\t{bodies}\t{recovered}" +
            $"\t{plainStatic}\t{dispatchMarker}\t{methods - plainStatic - dispatchMarker}" +
            $"\t{constructors}\t{invocations}\t{attributes}\t{methods}";
    }
}
