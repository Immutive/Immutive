using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using Immutive.SemanticsAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

internal static class StorageChecks
{
    private const string Code = """
        class Cell
        {
            public int N;
            public int Load() => N;
            public virtual int Open() => N;
        }
        class Child : Cell { public int BaseCall() => base.Open(); }
        struct Pair { public int X; public Pair(int n) { X = n; } }
        static class Ops
        {
            static int total;
            static int Local(int n) { int v = n + 1; n = v + 2; return n; }
            static int Get(Cell c) => c.N;
            static void Put(Cell c) { c.N = 1; }
            static int Fetch() => total;
            static void Save(int n) { total = n; }
            static int Length(int[] a) => a.Length;
            static int At(int[] a, int i) => a[i];
            static void Set(int[] a) { a[0] = 2; }
            static int Peek(ref int x) => x;
            static void Poke(ref int x) { x = 3; }
            static ref int FieldRef(Cell c) => ref c.N;
            static ref int ElementRef(int[] a) => ref a[0];
            static object Box(int x) => x;
            static int[] Allocate(int n) => new int[n];
            static int BeforeOverflow(Cell c, int n) { c.N = n; return checked(n + 1); }
            static int Invoke(Cell c) => c.Load();
            static void Copy(Cell c) => Put(c);
            static Pair Make(int n) => new Pair(n);
            static void Loop(Cell c, int n) { while (n > 0) { c.N++; n--; } }
            static int Pure(int n) => n <= 0 ? 0 : Pure(n - 1);
            static int Left(int n) { if (n == 0) return total; return Right(n - 1); }
            static int Right(int n) { if (n == 0) { total = 1; return n; } return Left(n - 1); }
            static int Virtual(Cell c) => c.Open();
            static int External(int x) => System.Math.Abs(x);
            static int ReadFirst(Cell c) { int old = c.N; c.N = c.Open(); return old; }
            static int WriteFirst(Cell c) { c.N = 4; return c.Open() + c.N; }
            static void After(Cell c) { c.N = c.Open(); }
            static void Wrapped(Cell c) { c.N = Virtual(c); }
            static int Bypass(Cell c, int n) { if (n == 0) return c.Open(); c.N = 5; return c.N; }
            static int Handler(Cell c, int n)
            {
                try { return checked(n + 1) + c.Open(); }
                catch (System.OverflowException) { c.N = 6; return n; }
            }
        }
        """;

    // Independent labels for each absence query. An explicit access is possible for
    // some inputs. A conservative mark has no such witness requirement.
    private enum Label { Absent, Access, Unresolved, Conservative }
    private readonly record struct Pair(Label Read, Label Write);
    private sealed record Example(string Method, Pair Whole, Pair Before, Pair Body, string? Gap = null);

    private static IEnumerable<Example> Examples()
    {
        Pair none = new(Label.Absent, Label.Absent), read = new(Label.Access, Label.Absent);
        Pair write = new(Label.Absent, Label.Access), both = new(Label.Access, Label.Access);
        Pair address = new(Label.Conservative, Label.Absent), box = new(Label.Conservative, Label.Conservative);
        Pair gap = new(Label.Unresolved, Label.Unresolved), late = new(Label.Absent, Label.Conservative);
        foreach (var (name, pair) in new[] {
            ("Local", none), ("Get", read), ("Put", write), ("Fetch", read), ("Save", write),
            ("Length", read), ("At", read), ("Set", write), ("Peek", read), ("Poke", write),
            ("FieldRef", address), ("ElementRef", address), ("Box", box), ("Allocate", none),
            ("BeforeOverflow", write), ("Loop", both), ("Pure", none) })
            yield return new(name, pair, pair, pair);
        yield return new("Invoke", read, read, none); // callvirt, nonvirtual MethodDef
        yield return new("Copy", write, write, none);
        yield return new("Make", write, write, none); // explicit constructor store
        yield return new("BaseCall", read, read, none); // call, virtual MethodDef
        yield return new("Left", both, both, read);
        yield return new("Right", both, both, write);
        yield return new("Virtual", gap, none, none, "Virtual");
        yield return new("External", gap, none, none, "External");
        yield return new("ReadFirst", gap, read, both, "ReadFirst");
        yield return new("WriteFirst", gap, write, both, "WriteFirst");
        yield return new("After", gap, none, write, "After");
        // Unlike After, Wrapped's own call is resolved. Keep its continuation in the approximation.
        yield return new("Wrapped", gap, late, write, "Virtual");
        yield return new("Bypass", gap, both, both, "Bypass");
        yield return new("Handler", gap, write, write, "Handler"); // MaxValue overflows before Open
    }

    private static readonly string[] Metrics = ["NoRead", "NoWrite", "NoReadBeforeGap", "NoWriteBeforeGap",
        "NoReadInBody", "NoWriteInBody"];
    private static Verdict[] Results(StorageEffectSummary s) =>
        [s.NoRead, s.NoWrite, s.NoReadBeforeGap, s.NoWriteBeforeGap, s.NoReadInBody, s.NoWriteInBody];

    internal static void Run()
    {
        var counts = new int[Metrics.Length, 4];
        var failures = new List<string>();
        int cases = 0, proved = 0, unknown = 0, falseProofs = 0, warnings = 0;
        foreach (var level in new[] { OptimizationLevel.Debug, OptimizationLevel.Release })
        {
            var bytes = Emit(Code, level);
            using var pe = new PEReader(new MemoryStream(bytes));
            var md = pe.GetMetadataReader();
            int Token(string method) => MetadataTokens.GetToken(md.MethodDefinitions.Single(h =>
                md.StringComparer.Equals(md.GetMethodDefinition(h).Name, method)));
            var session = new AnalysisSession(implementation: bytes);
            foreach (var row in Examples())
            {
                var summary = session.AnalyzeStorageEffects(Token(row.Method));
                string key = $"{level} {row.Method}";
                Require(summary.Complete && summary.Work > 0, summary.Reason ?? key);
                cases++;
                if (row.Gap == null) Require(summary.Gaps.IsEmpty, "unexpected gap in " + key);
                else
                {
                    // Each designated body has exactly one invocation.
                    var token = Token(row.Gap);
                    var def = md.GetMethodDefinition((MethodDefinitionHandle)MetadataTokens.EntityHandle(token));
                    var il = pe.GetMethodBody(def.RelativeVirtualAddress).GetILBytes()!;
                    int offset = Array.IndexOf(il, row.Gap == "External" ? (byte)0x28 : (byte)0x6f);
                    Require(offset >= 0 && summary.Gaps is [var g] && g.MethodToken == token && g.Offset == offset,
                        "wrong gap owner or instruction in " + key);
                }
                Label[] labels = [row.Whole.Read, row.Whole.Write, row.Before.Read, row.Before.Write,
                    row.Body.Read, row.Body.Write];
                var actual = Results(summary);
                for (int i = 0; i < labels.Length; i++)
                {
                    var label = labels[i];
                    counts[i, (int)label]++;
                    if (actual[i] == Verdict.Proved) { proved++; if (label != Label.Absent) falseProofs++; }
                    else if (actual[i] == Verdict.Unknown) unknown++;
                    else warnings++;
                    if (actual[i] != (label == Label.Absent ? Verdict.Proved : Verdict.Unknown))
                        failures.Add($"{key} {Metrics[i]} expected {label}, got {actual[i]}");
                }
            }
            Reuse(bytes, Token("Invoke"), level);
        }
        int total = cases * Metrics.Length;
        Console.WriteLine($"Storage sample {cases} method-build pairs, {total} queries, {falseProofs}/{proved} " +
            $"unsupported proofs, {unknown}/{total} unknown, {warnings}/{total} warnings.");
        for (int i = 0; i < Metrics.Length; i++)
            Console.WriteLine($"{Metrics[i]} out of {cases} expected {counts[i, 0]} absent, {counts[i, 1]} possible, " +
                $"{counts[i, 2]} unresolved, {counts[i, 3]} conservative.");
        Require(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    private static void Reuse(byte[] original, int token, OptimizationLevel level)
    {
        var session = new AnalysisSession(implementation: original);
        void Limited()
        {
            var cut = session.AnalyzeStorageEffects(token, new(WorkLimit: 0));
            Require(!cut.Complete && cut.Reason != null && Results(cut).All(v => v == Verdict.Unknown),
                "budget failure published a guarantee");
        }
        Limited();
        var first = session.AnalyzeStorageEffects(token);
        var warm = session.AnalyzeStorageEffects(token);
        Require(first.Complete && first.ScannedBodies >= 2 && warm.ReusedBodies > 0 &&
            warm.ScannedBodies < first.ScannedBodies && Results(first).SequenceEqual(Results(warm)), "body reuse");
        Limited();
        // Same caller and tokens. The remote effect changes from a read to a store.
        var changed = Emit(Code.Replace("Load() => N;", "Load() { N = 1; return 0; }"), level);
        foreach (var next in new[] { session.Update(implementation: changed), new AnalysisSession(implementation: changed) })
            Require(next.AnalyzeStorageEffects(token) is { Complete: true, NoRead: Verdict.Proved,
                NoWrite: Verdict.Unknown, NoWriteInBody: Verdict.Proved } &&
                session.AnalyzeStorageEffects(token).NoWrite == Verdict.Proved, "stale callee effects");
    }

    private static byte[] Emit(string code, OptimizationLevel level)
    {
        var source = CSharpCompilation.Create("Storage", [CSharpSyntaxTree.ParseText(code)],
            [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: level, deterministic: true));
        using var stream = new MemoryStream();
        var result = source.Emit(stream);
        Require(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
        return stream.ToArray();
    }

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }
}
