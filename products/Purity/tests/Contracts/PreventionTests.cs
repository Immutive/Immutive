using System.Collections.Immutable;
using Immutive.Purity;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

internal static class PreventionTests
{
    public static async Task Run(ImmutableArray<DiagnosticAnalyzer> analyzers)
    {
        const string clock = "Environment.TickCount", log = "Console.WriteLine(1)";
        const string effect = "PURE001", unknown = "PURE003";
        var cases = new List<(string Source, string? Id, string? Site)>();
        void Add(string code, string? expected = null, string? site = null) => cases.Add((code, expected, site));
        void Detect(string code, string site = clock) => Add(code, effect, site);

        // Unknown signature, dispatch, earlier calls and exception risk must not mask direct effects.
        Detect("[Pure] static int Run<T>(T t) where T : class => Environment.TickCount;");
        Detect("[Pure] static int Run(ref int t) => Environment.TickCount;");
        Detect("[Pure] static int Run(object o) => Environment.TickCount;");
        Detect("[Pure] public virtual int Run(object o) => Environment.TickCount;");
        Detect("[Pure] static async Task<int> Run() { await Task.Yield(); return Environment.TickCount; }");
        Detect("[Pure] static int Run(object o) { GC.KeepAlive(o); return Environment.TickCount; }");
        Detect("[Pure] static int Run(int n) => 10/n + Environment.TickCount;");
        Detect("[Pure] static void Run<T>() where T : new() { Console.WriteLine(1); }", log);
        Detect("static int Read(ref int x) => Environment.TickCount; [Pure] static int Run(int x) => Read(ref x);");
        Detect("[Impure] static int Read() => 0; [Pure] static int Run(ref int x) => Read();", "Read()");
        Detect("[Pure] static int Run(ref int x) { x = 1; return 0; }", "x");
        Detect("[Pure] static void Run(int[] a) { a[0]++; }", "a[0]");
        Detect("[Pure] static void Run(Box box) { box.N = 1; }", "box.N");
        Detect("[Pure] static void Run(Box box) { box.P++; }", "box.P");
        Detect("[Pure] static int Run(Random generator) => generator.Next();", "generator.Next()");
        Detect("[Pure] static int Run() => Random.Shared.Next();", "Random.Shared.Next()");
        Detect("[Pure] static void Run() => Console.WriteLine(1);", log);
        Detect("[Pure] static string? Run() => Console.ReadLine();", "Console.ReadLine()");
        Detect("[Pure] static void Run() => File.WriteAllText(\"path\", \"x\");", "File.WriteAllText(\"path\", \"x\")");
        Detect("[Pure] static bool Run(string path) => File.Exists(path);", "File.Exists(path)");
        Detect("[Pure] static string? Run(string key) => Environment.GetEnvironmentVariable(key);",
            "Environment.GetEnvironmentVariable(key)");
        Detect("[Pure] static long Run() => System.Diagnostics.Stopwatch.GetTimestamp();",
            "System.Diagnostics.Stopwatch.GetTimestamp()");
        Detect("[Pure] static int Run(bool use) => use ? 1 : Environment.TickCount;");
        Detect("[Pure] static bool Run(bool use) => use && Environment.TickCount > 0;");
        Detect("[Pure] static bool Run(bool use) => false & (Environment.TickCount > 0);");
        Detect("[Pure] static int Run() { if (false) return 0; else return Environment.TickCount; }");
        Detect("[Pure] static int Run() { try { return 1; } finally { Console.WriteLine(1); } }", log);
        Detect("[Pure] static void Run() { goto here; return; here: Console.WriteLine(1); }", log);
        Add("[Pure] static bool Run() => false && Environment.TickCount > 0;");
        Add("[Pure] static bool Run() => true || Environment.TickCount > 0;");
        Add("[Pure] static int Run() => true ? 1 : Environment.TickCount;");
        Add("[Pure] static int Run() { if (false) Console.WriteLine(1); return 1; }");
        Add("[Pure] static int Run() { return 1; Console.WriteLine(1); }");
        Add("[Pure] static string Run() => nameof(Environment.TickCount);");
        Add("[Pure] static int Run<T>(T t) where T : class => 42;", unknown);
        Add("[Pure] static int Run(ref int x) => false ? Environment.TickCount : 1;", unknown);
        Add("[Pure] static int Run() { int x = 0; x = 1; return x; }");
        Add("static class Console { public static void WriteLine(int n) { } } [Pure] static void Run() => Console.WriteLine(1);");
        Add("static class File { public static bool Exists(string s) => false; } [Pure] static bool Run() => File.Exists(\"p\");");
        Add("[Pure] static void Run() { var b = new Box(); b.P = 1; }", unknown);
        Add("[Pure] static void Run() { var a = new int[1]; a[0] = 1; }", unknown);
        Add("[Pure] static int Run() { int Local() => Environment.TickCount; return 1; }", unknown);

        Detect("[Pure] static int Run() { int Read() => Environment.TickCount; return Read(); }");
        Detect("[Pure] static int Run() { Func<int> f = () => Environment.TickCount; return f(); }");
        const string pick = "static int Pick(bool yes, Func<int> f) => yes ? f() : 0; ";
        Detect(pick + "[Pure] static int Run(bool yes) => Pick(yes, () => Environment.TickCount);");
        Detect(pick + "[Pure] static int Run() => Pick(false, () => 1) + Pick(true, () => Environment.TickCount);");
        Add(pick + "[Pure] static int Run() => Pick(false, () => Environment.TickCount);", unknown);
        Add("static Func<int> Save(Func<int> f) => f; [Pure] static void Run() { Save(() => Environment.TickCount); }", unknown);
        Add("static int Save(Func<int> f) { int Later() => f(); return 0; } [Pure] static int Run() => Save(() => Environment.TickCount);", unknown);
        Add("static int Skip(Func<int> f) => false ? f() : 0; [Pure] static int Run() => Skip(() => Environment.TickCount);", unknown);
        Add("[Pure] static int Run() { int x = 0; return System.Threading.Interlocked.Increment(ref x); }", unknown);
        Detect("static int x; [Pure] static int Run() => System.Threading.Interlocked.Increment(ref x);",
            "System.Threading.Interlocked.Increment(ref x)");
        Add("[Pure] static void Run(int[] a) { a = new int[1]; a[0] = 1; }", unknown);
        Detect("[Pure] static void Run(int[] a) { var alias = a; alias[0] = 1; }", "alias[0]");
        Add("[Pure] static bool Try(int input, out int n) { n = input; return true; }", unknown);
        Add("static void Set(ref int n) { n = 1; } [Pure] static int Run() { int n = 0; Set(ref n); return n; }", unknown);
        Detect("static int P { get => 0; set => Console.WriteLine(value); } [Pure] static void Run() => P = 1;",
            "Console.WriteLine(value)");
        Add("static int P { get => Environment.TickCount; set { } } [Pure] static void Run() => P = 1;", unknown);
        Detect("static int P { get => Environment.TickCount; set { } } [Pure] static int Run() => P;");
        Detect("static Action<int[]> Run() => [Pure] (int[] a) => Console.WriteLine(1);", log);
        Detect("static Func<Task> Run() => [Pure] async () => { await Task.Yield(); Console.WriteLine(1); };", log);
        Detect("[Impure] static void Log() { } [Pure] static void Run() { Action send = Log; send(); }", "send()");
        Add("static Random Shared => new Random(42); [Pure] static int Run() => Shared.Next();", unknown);
        Add("[Pure] static int Run() { if(true) return 1; Console.WriteLine(0); return 2; }");
        Add("[Pure] static int Run() { return 1; int x = 0; Console.WriteLine(x); }");
        Add("[Pure] static void Run() { if (false) { return; } }");
        Add("[Pure] static int Run() { while (false) Console.WriteLine(1); return 0; }", unknown);
        const string generic = "static T Choose<T>(bool live, T x, Func<T,T> f) => live ? f(x) : x; ";
        Add(generic + "[Pure] static int Run(int x) { GC.KeepAlive(x); return Choose(false,x,_ => Environment.TickCount); }", unknown);
        Detect(generic + "[Pure] static int Run(int x) { GC.KeepAlive(x); return Choose(true,x,_ => Environment.TickCount); }");
        var safe = new HashSet<int>();
        var extra = new Dictionary<int, string[]>();
        void NoEffect(string code) { safe.Add(cases.Count); Add(code); }
        void Multiple(string code, string first, params string[] rest)
        {
            extra.Add(cases.Count, rest);
            Detect(code, first);
        }
        Multiple("[Pure] static int Run(object o) { Console.WriteLine(1); return Environment.TickCount; }", log, clock);
        Multiple("[Pure] static void Run() { Console.WriteLine(1); Console.WriteLine(1); }", log, log);
        Multiple("static int x; [Pure] static void Run() { x++; Console.WriteLine(1); }", "x", log);
        Multiple("[Pure] static int Run() { Console.WriteLine(1); if(false) return DateTime.Now.Day; return Environment.TickCount; }", log, clock);
        Multiple("[Pure] static int Run(bool b) => b ? Environment.TickCount : DateTime.Today.Day;", clock, "DateTime.Today");
        Multiple("static int A() => Environment.TickCount; [Pure] static int Run() { int k=A(); Console.WriteLine(1); return k; }", clock, log);
        Multiple("[Pure] static int Run() { Console.WriteLine(1); int R() => DateTime.Now.Day; return Environment.TickCount; }", log, clock);
        NoEffect("[Pure] static bool Run(bool use) => use && false && Environment.TickCount > 0;");
        NoEffect("[Pure] static bool Run(bool use) => use || true || Environment.TickCount > 0;");
        Detect("[Pure] static bool Run(bool use) => use && Environment.TickCount > 0 && false;");
        Detect("[Pure] static bool Run(bool use) => (use && false) | (Environment.TickCount > 0);");
        NoEffect("[Pure] static int Run() => ((int[]?)null)?[Environment.TickCount] ?? 0;");
        Detect("[Pure] static int Run(int[]? a) => a?[Environment.TickCount] ?? 0;");
        NoEffect("[Pure] static int Run(int? day) => (day ?? (int?)1) ?? Environment.TickCount;");
        Detect("[Pure] static int Run(int? day, int? x) => (day ?? x) ?? Environment.TickCount;");
        NoEffect("[Pure] static int Run(bool b) => (b ? \"A\" : \"B\")?.Length ?? Environment.TickCount;");
        Detect("[Pure] static int Run(bool b) => (b ? null : \"B\")?.Length ?? Environment.TickCount;");
        NoEffect("[Pure] static int Run() { do { return 0; } while(Environment.TickCount!=0); }");
        Detect("[Pure] static int Run(int i) { do { if (i > 0) continue; return 0; } while(Environment.TickCount!=0); return i; }");
        NoEffect("[Pure] static void Run() { for(;;Console.WriteLine(1)) break; }");
        Detect("[Pure] static void Run(bool b) { for(;;Console.WriteLine(1)) { if(b) continue; break; } }", log);
        NoEffect("[Pure] static int Run() { switch(1) { case 0: return Environment.TickCount; default: return 0; } }");
        Detect("[Pure] static int Run() { switch(1) { case 0: return Environment.TickCount; default: goto case 0; } }");
        NoEffect("[Pure] static int Run(int i) { switch(i) { case 0: return 2; default: return i; } return Environment.TickCount; }");
        NoEffect("[Pure] static int Run() => 0 switch { 1 => Environment.TickCount, _ => 0 };");
        Detect("[Pure] static int Run(int i) => i switch { 1 => Environment.TickCount, _ => 0 };");
        NoEffect("[Pure] static int Run(int i) => i switch { 1 when false => Environment.TickCount, _ => 0 };");
        Detect("[Pure] static int Run(int i) => i switch { 1 when Environment.TickCount > 0 => 2, _ => 0 };");
        const string tracing = "[System.Diagnostics.Conditional(\"INCLUDE_TRACE\")] static void Trace(int i) => Console.WriteLine(1); ";
        NoEffect(tracing + "[Pure] static void Run() { Trace(Environment.TickCount); }");
        Detect(tracing + "[Pure] static void Run() { Trace(3); }", log);
        var defined = cases.Count-1;
        NoEffect(tracing + "static void Use(Func<int> f) => Trace(f()); [Pure] static void Run() => Use(() => Environment.TickCount);");
        NoEffect("[System.Diagnostics.Conditional(\"NO_LOG\")] static void Trace<T>(T i) => Console.WriteLine(1);" +
            "static void Use<T>(Func<T> f) => Trace(f()); [Pure] static void Run() => Use(() => Environment.TickCount);");
        NoEffect("[Pure] static int Run() => 1 switch { 0 when Environment.TickCount > 0 => 7, _ => 42 };");
        Detect("[Pure] static int Run() => 1 switch { 1 when Environment.TickCount > 0 => 7, _ => 42 };");
        Detect(tracing + "[Pure] static void Run() { Trace(1); Console.WriteLine(1); }", log);
        Multiple("[Pure] static void Run() { " + string.Concat(Enumerable.Repeat("Console.WriteLine(1);", 20)) +
            " }", log, Enumerable.Repeat(log, 16).ToArray());
        Multiple("static T Select<T>(bool use, T v, Func<T,T> f) => use ? f(v) : v; " +
            "[Pure] static int Run() { Console.WriteLine(1); return Select(false,Environment.TickCount,_ => DateTime.Now.Day); }",
            log, clock);
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Where(p => Path.GetFileName(p) is "System.Private.CoreLib.dll" or "System.Runtime.dll" or
                "System.Console.dll" or "System.Threading.Tasks.dll")
            .Select(p => MetadataReference.CreateFromFile(p));
        var trees = cases.Select((c, i) => CSharpSyntaxTree.ParseText($$"""
            #nullable enable
            using System;
            using System.IO;
            using System.Threading.Tasks;
            using Immutive.Purity;
            class Rules{{i}} {
                class Box { public int N; public int P { get; set; } }
                {{c.Source}}
            }
            """, options: i == defined ? new CSharpParseOptions(preprocessorSymbols: ["INCLUDE_TRACE"]) : null, path: $"Case{i}.cs")).ToArray();
        var input = CSharpCompilation.Create("Consumer", trees, references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        CSharpGeneratorDriver.Create(new MarkerGenerator()).RunGeneratorsAndUpdateCompilation(
            input, out var output, out var generated);
        var errors = output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
        if (errors.Length > 0 || generated.Length > 0)
            throw new Exception(string.Join(", ", errors.Concat(generated)));
        var diagnostics = await output.WithAnalyzers(analyzers).GetAnalyzerDiagnosticsAsync();
        if (diagnostics.Any(d => !trees.Contains(d.Location.SourceTree)))
            throw new Exception(string.Join(", ", diagnostics));
        List<string> failures = [];
        for (int i = 0; i < cases.Count; ++i)
        {
            var actual = diagnostics.Where(d => d.Location.SourceTree == trees[i]).ToArray();
            var (source, expected, site) = cases[i];
            if (safe.Contains(i))
            {
                if (actual.Length > 1 || actual.Any(d => d.Id is not ("PURE002" or "PURE003")))
                    failures.Add($"{i} {source}: unexpected {string.Join(", ",actual.AsEnumerable())}");
                continue;
            }
            if (extra.TryGetValue(i, out var related) && actual.Length == 1)
            {
                var d = actual[0];
                var found = d.AdditionalLocations.Where(l => !l.Equals(d.Location))
                    .Select(l => l.SourceTree!.GetText().ToString(l.SourceSpan)).Where(t => t != "Run").ToArray();
                if (!found.SequenceEqual(related)) failures.Add($"{i} {source}: related [{string.Join(", ",found)}]");
            }
            if (expected == null ? actual.Length != 0 : actual.Length != 1 || actual[0].Id != expected ||
                site != null && trees[i].GetText().ToString(actual[0].Location.SourceSpan) != site)
                failures.Add($"{i} {source}: expected {expected} {site}, got {string.Join(", ", actual.AsEnumerable())}");
        }
        if (failures.Count > 0) throw new Exception(string.Join("\n", failures));
        await RelatedEdits(references, analyzers);
        Console.WriteLine($"PASS Purity prevention ({cases.Count} cases)");
    }

    // Hold the caller syntax trees fixed while changing a constant in another file.
    // Even a cached negative reachability fact must belong to this compilation only.
    private static async Task RelatedEdits(IEnumerable<MetadataReference> references,
        ImmutableArray<DiagnosticAnalyzer> analyzers)
    {
        var rules = CSharpSyntaxTree.ParseText("""
            using System;
            [assembly: Immutive.Purity.PureByDefault]
            static class Rules
            {
                public static int Score(int n)
                {
                    Console.WriteLine(1);
                    switch (Config.Source)
                    {
                        case 1: return Environment.TickCount;
                        default: return n;
                    }
                }
            }
            """, path: "Rules.cs");
        var input = CSharpCompilation.Create("Updates", [rules], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        CSharpGeneratorDriver.Create(new MarkerGenerator()).RunGeneratorsAndUpdateCompilation(
            input, out var baseline, out _);
        var revisions = new[] { 1, 0, 1, 0, 1 };
        await Task.WhenAll(revisions.Select(async source =>
        {
            var tree = CSharpSyntaxTree.ParseText($"static class Config {{ public const int Source = {source}; }}",
                path: "Config.cs");
            var compilation = baseline.AddSyntaxTrees(tree);
            if (compilation.GetDiagnostics().Any(d => d.Severity == DiagnosticSeverity.Error))
                throw new Exception("Related-location edit failed to compile.");
            var driver = compilation.WithAnalyzers(analyzers);
            var live = await driver.GetAnalyzerSemanticDiagnosticsAsync(compilation.GetSemanticModel(rules),
                null, CancellationToken.None);
            Verify(live);
            Verify(await driver.GetAnalyzerDiagnosticsAsync());

            void Verify(ImmutableArray<Diagnostic> results)
            {
                if (results is not [{ Id: "PURE001", Severity: DiagnosticSeverity.Error } d] ||
                    d.Location.SourceTree != rules || rules.GetText().ToString(d.Location.SourceSpan) != "Console.WriteLine(1)" ||
                    d.AdditionalLocations.Count != source ||
                    d.AdditionalLocations.Any(l => l.SourceTree != rules ||
                        rules.GetText().ToString(l.SourceSpan) != "Environment.TickCount"))
                    throw new Exception($"Inconsistent effect locations after editing Config.Source = {source}");
            }
        }));
        Console.WriteLine("PASS Purity related locations across concurrent constant edits");
    }
}
