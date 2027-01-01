using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using Immutive.SemanticsAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using static Immutive.SemanticsAnalysis.HeapValue;

// #626, issuecomment-8274728759. Bind and emit the examples, never load them.
internal static class HeapSignatureChecks
{
    private const string Library = """
        public sealed class @int { }
        namespace B { public sealed class Cell { public int X; } }
        namespace N
        {
            public sealed class Cell { public int X; }
            public static class Op
            {
                public static int Do<T>(int x, int y) => y;
                public static int Do(uint x, int y) => y;
                public static int Do(int value, int y) => value;
                public static int Do(ref int slot, int y) { slot = y; return slot; }
                public static int Do(int[] array, int y) => Do(ref array[0], y);
                public static int Do(B.Cell target, int y)
                {
                    if (target == null) return 11;
                    target.X = y;
                    return target.X;
                }
                public static int Do(Cell node, int depth)
                {
                    if (node == null) return 31;
                    if (depth == 0) return node.X;
                    return Do(node, depth - 1);
                }
                public static int Do(Cell start) => Do(start, 2) + 1;
                public static int Do() => Do((Cell)null, 0) - Do((B.Cell)null, 0);

                public static int Shadow(@int x) => 99;
                public static int Shadow(int n) => n;
                public static int Pick(int n, __arglist) => 99;
                public static int Pick(int n) => n;
                [System.Runtime.CompilerServices.SpecialName]
                public static int Special(int n) => n;
                public static int Warm(int n) { Shadow(n); return 7; }
                public static int Mutual(Cell a) => Mutual(a, 0);
                public static int Mutual(Cell a, int i) => Mutual(a);
            }
        }
        """;

    private const string Client = """
        public static class Use
        {
            public static int Both(N.Cell a, B.Cell b, int[] xs, int n)
            {
                var saved = N.Op.Do(b, n);
                N.Op.Do(xs, N.Op.Do(a));
                return N.Op.Do(xs[0], saved);
            }
            public static int Nulls() => N.Op.Do((N.Cell)null, 0) - N.Op.Do((B.Cell)null, 0);
            public static int Probe(int x) => N.Op.Shadow(x);
            public static int Warm(int x) => N.Op.Warm(x);
        }
        """;

    internal static void Run()
    {
        var source = Compile(Library + Client);
        var csharp = new AnalysisSession(source);
        Declarations(csharp, null);
        Calls(csharp, HeapModel.CSharp);
        foreach (var level in new[] { OptimizationLevel.Debug, OptimizationLevel.Release })
        {
            var image = Emit(source, level);
            var il = new AnalysisSession(implementation: image);
            Declarations(il, image);
            Calls(il, HeapModel.ImplementationIL);
            var library = Emit(Compile(Library), level);
            var client = Compile(Client, MetadataReference.CreateFromImage(library));
            Calls(new AnalysisSession(client, library), HeapModel.Mixed);
            Initialization(level);
        }
        AliasCollision();
        Replacement();
        Console.WriteLine("Passed heap overload selection, call identity, initialization and cache isolation.");
    }

    private static void Declarations(AnalysisSession session, byte[]? image)
    {
        // The first parameter names are independent labels on the MethodDef
        // rows. They let us check selection without interpreting signatures.
        using var pe = image == null ? null : new PEReader(new MemoryStream(image));
        var md = pe?.GetMetadataReader();
        Unknown(session.AnalyzeHeap("N.Op.Do"));
        foreach (string key in new[] { "N.Op.Do", "N.Op.Do(int)", "N.Op.Missing()" })
            Require(session.BindHeapMethod(key) is { Complete: false, DefinitionToken: null, Reason.Length: > 0 },
                key + " bound an ambiguous or missing declaration");
        foreach (var (args, marker) in new[] { ("N.Cell,int", "node"), ("B.Cell,int", "target"),
            ("int,int", "value"), ("ref int,int", "slot"), ("int[],int", "array"), ("N.Cell", "start"), ("", "") })
        {
            string key = $"N.Op.Do({args})";
            var summary = session.AnalyzeHeap(key);
            Require(summary.Complete && summary.Method == key && string.Join(",", summary.Parameters) == args &&
                summary.Dependencies.Count(d => d.Method == key) == 1, summary.Reason ?? key);
            var binding = session.BindHeapMethod(key);
            if (md == null) Require(summary.DefinitionToken == null && !binding.Complete, key + " source token");
            else
            {
                var handle = md.MethodDefinitions.Single(h =>
                {
                    var method = md.GetMethodDefinition(h);
                    var parameters = method.GetParameters();
                    return md.StringComparer.Equals(method.Name, "Do") && (parameters.Count == 0 ? marker == "" :
                        md.StringComparer.Equals(md.GetParameter(parameters.First()).Name, marker));
                });
                Require(binding.Complete && binding.DefinitionToken == MetadataTokens.GetToken(handle) &&
                    summary.DefinitionToken == binding.DefinitionToken, key + " wrong MethodDef");
            }
        }
        Require(session.AnalyzeHeap("N.Op.Do()").Evaluate(new()).ReturnValue == Int(20), "typed nulls");
        Require(session.AnalyzeHeap("N.Op.Shadow(int)").Evaluate(new(), Int(42)).ReturnValue == Int(42),
            "primitive hidden by class @int");
        Require(session.AnalyzeHeap("N.Op.Pick(int)").Evaluate(new(), Int(42)).ReturnValue == Int(42),
            "ordinary declaration hidden by varargs");
        foreach (string name in new[] { "Do", "Do(Cell,int)", "Do(uint,int)", "Do(int)", "Do(int,,int)",
            "Do(int,int", "Do(out int,int)", "Shadow", "Shadow(@int)", "Pick", "Special(int)", "Mutual(N.Cell)" })
            Unknown(session.AnalyzeHeap("N.Op." + name));
    }

    private static void Calls(AnalysisSession session, HeapModel model)
    {
        const string key = "Use.Both(N.Cell,B.Cell,int[],int)";
        var both = session.AnalyzeHeap("Use.Both");
        Require(both.Complete && both.Method == key && both.Model == model &&
            both.DefinitionToken.HasValue == (model == HeapModel.ImplementationIL), both.Reason ?? key);
        string[] methods = [key, "N.Op.Do(B.Cell,int)", "N.Op.Do(int[],int)", "N.Op.Do(ref int,int)",
            "N.Op.Do(N.Cell)", "N.Op.Do(N.Cell,int)", "N.Op.Do(int,int)"];
        var implementations = both.Dependencies.Where(d => d.Kind != EvidenceKind.ImplementationType).ToArray();
        Require(implementations.Length == methods.Length && methods.ToHashSet().SetEquals(
            implementations.Select(d => d.Method)) && implementations.All(d =>
                d.Kind == (model == HeapModel.CSharp || model == HeapModel.Mixed && d.Method == key
                    ? EvidenceKind.Source : EvidenceKind.IL)), model + " lost an overload in dependencies");

        var input = new HeapState().Object(1, "N.Cell").Object(2, "B.Cell").Array(3, -1)
            .Field(1, "X", Int(41)).Field(2, "X", Int(0));
        var result = both.Evaluate(input, Ref(1), Ref(2), Ref(3), Int(17));
        var a = HeapLocation.Field(1, "X");
        var b = HeapLocation.Field(2, "X");
        var element = HeapLocation.Element(3, 0);
        var n = HeapLocation.Argument(3);
        Require(result.Outcome == HeapOutcome.Returned && result.ReturnValue == Int(42) &&
            result.After.Field(2, "X") == Int(17) && result.After.Element(3, 0) == 42 &&
            result.ReturnDependencies.SequenceEqual([a]), result.Reason ?? model + " wrong result");
        Require(result.Effects.Select(e => (e.Location, e.Write, e.Value, e.DataDependencies.Single())).SequenceEqual([
            (b, true, Int(17), n), (b, false, Int(17), n), (a, false, Int(41), a),
            (element, true, Int(42), a), (element, false, Int(42), a), (element, false, Int(42), a)]),
            model + " wrong overload effects");
        Require(session.AnalyzeHeap("Use.Nulls()").Evaluate(new()).ReturnValue == Int(20), model + " typed nulls");
    }

    private static void AliasCollision()
    {
        var other = Emit(Compile("namespace N { public sealed class Cell { } }"));
        var source = Compile("""
            extern alias Other;
            namespace N
            {
                public sealed class Cell { }
                public static class Op
                {
                    public static int Pick(Cell local) => 1;
                    public static int Pick(Other::N.Cell imported) => 2;
                    public static int Pick(int x) => 3;
                }
            }
            """, MetadataReference.CreateFromImage(other).WithAliases(["Other"]));
        foreach (var session in new[] { new AnalysisSession(source), new AnalysisSession(implementation: Emit(source)) })
        {
            Unknown(session.AnalyzeHeap("N.Op.Pick(N.Cell)"));
            Require(!session.BindHeapMethod("N.Op.Pick(N.Cell)").Complete &&
                session.AnalyzeHeap("N.Op.Pick(int)").Evaluate(new(), Int(0)).ReturnValue == Int(3),
                "external and local Cell share one spelling");
        }
    }

    private static void Replacement()
    {
        const string declaration = "public static int Shadow(int n) => n;";
        var library = Emit(Compile(Library));
        var client = Compile(Client, MetadataReference.CreateFromImage(library));
        var first = new AnalysisSession(client, library);
        var before = first.AnalyzeHeap("Use.Probe");
        // Only the signature of a nested call mentions B.Cell.
        var collision = Compile("""
            namespace B { public sealed class Cell { } }
            class Use { public static int Run() => N.Op.Do(); }
            """, MetadataReference.CreateFromImage(library));
        Unknown(first.Update(collision, library).AnalyzeHeap("Use.Run"));
        byte[] Replace(string replacement) => Emit(Compile(Library.Replace(declaration, replacement)));
        var changed = first.Update(client, Replace("public static int Shadow(int n) => n + 1;"));
        var after = changed.AnalyzeHeap("Use.Probe");
        Require(after.Evaluate(new(), Int(41)).ReturnValue == Int(42) &&
            before.Evaluate(new(), Int(41)).ReturnValue == Int(41) &&
            after.Dependencies.Single(d => d.Method == "N.Op.Shadow(int)").Version !=
            before.Dependencies.Single(d => d.Method == "N.Op.Shadow(int)").Version, "stale overload");
        foreach (var image in new[] { Replace("static int Shadow(int n) => n;"),
            Replace("public static int[] Shadow(int n) => null;") })
        {
            // The IL helper may call a private target or discard an array.
            // Its cached callee cannot satisfy the client's public Int32 call.
            foreach (bool warmFirst in new[] { false, true })
            {
                var session = first.Update(client, image);
                if (!warmFirst) Unknown(session.AnalyzeHeap("Use.Probe"));
                Require(session.AnalyzeHeap("Use.Warm").Evaluate(new(), Int(41)).ReturnValue == Int(7), "internal call");
                Unknown(session.AnalyzeHeap("Use.Probe"));
            }
        }
    }

    private static void Initialization(OptimizationLevel level)
    {
        const string text = """
            static class Ready
            {
                static int value;
                static Ready() { value = 7; }
                public static int Set(int n) { value = n; return value; }
                public static int Set(int[] a) => Set(a[0]);
                public static int Other() => Foreign.Get();
                public static int Bridge() => Plain.Relay(42);
            }
            static class Foreign
            {
                static Foreign() { }
                public static int Get() => 1;
                public static int Bridge() => Plain.Relay(42);
            }
            static class Plain
            {
                public static int Relay(int n) => Ready.Set(n);
                public static int Id(int n) => n;
            }
            """;
        const string key = "Ready.Set(int[])";
        var source = Compile(text);
        var image = Emit(source, level);
        TypeInitialization Premise(byte[] bytes) => new(source.Assembly.Identity.GetDisplayName(), "Ready",
            Convert.ToHexStringLower(SHA256.HashData(bytes)));
        var session = new AnalysisSession(implementation: image);
        var binding = session.BindHeapMethod(key);
        var premise = Premise(image);
        Require(binding.Complete && binding.AssemblyIdentity == premise.AssemblyIdentity &&
            binding.Version == premise.Version, "structural evidence for initialized type");
        Unknown(session.AnalyzeHeap(key));
        var conditional = session.AnalyzeHeapAfterInitialization(key);
        Require(conditional.Complete && conditional.DefinitionToken == binding.DefinitionToken &&
            conditional.RequiredInitialization == premise && ((ISemanticSummary)conditional).RequiredInitialization == premise &&
            conditional.Dependencies.Single(d => d.Kind == EvidenceKind.AssumedInitialization).Version == premise.Version,
            conditional.Reason ?? "missing initializer premise");
        var result = conditional.Evaluate(new HeapState().Array(1, 42).Static("Ready.value", Int(3)), Ref(1));
        Require(result.ReturnValue == Int(42) && result.After.Static("Ready.value") == Int(42) &&
            result.ReturnDependencies.SequenceEqual([HeapLocation.Element(1, 0)]), "same-type helper");
        Unknown(session.AnalyzeHeap(key));
        Unknown(session.AnalyzeHeap("Ready.Set(int)"));
        // The cached plain helper depends on which root has initialized.
        Require(session.AnalyzeHeapAfterInitialization("Ready.Bridge").Complete, "re-entry into ready type");
        Unknown(session.AnalyzeHeapAfterInitialization("Foreign.Bridge"));
        Unknown(session.AnalyzeHeap("Plain.Relay"));
        Require(session.AnalyzeHeap("Plain.Id") is { Complete: true, RequiredInitialization: null }, "plain method");
        Unknown(session.AnalyzeHeapAfterInitialization("Plain.Id"));
        Unknown(session.AnalyzeHeapAfterInitialization("Ready.Set"));
        Require(session.AnalyzeHeapAfterInitialization("Foreign.Get").Complete, "second type");
        Unknown(session.AnalyzeHeapAfterInitialization("Ready.Other"));
        var changed = Emit(Compile(text.Replace("value = 7", "value = 9")), level);
        var next = session.Update(implementation: changed);
        Require(next.AnalyzeHeapAfterInitialization(key).RequiredInitialization == Premise(changed) &&
            conditional.RequiredInitialization != Premise(changed), "stale initialization");
        Unknown(next.AnalyzeHeap(key));
        var module = Emit(Compile(text + """
            static class Boot { [System.Runtime.CompilerServices.ModuleInitializer] internal static void Init() {} }
            """), level);
        foreach (var bad in new[] { new AnalysisSession(source), new AnalysisSession(source, image),
            new AnalysisSession(implementation: module), new AnalysisSession(implementation: image, options: new(1)) })
            Unknown(bad.AnalyzeHeapAfterInitialization(key));
    }

    private static CSharpCompilation Compile(string text, params MetadataReference[] extra) =>
        CSharpCompilation.Create(extra.Length == 0 ? "Library" : "Caller", [CSharpSyntaxTree.ParseText(text)],
            [MetadataReference.CreateFromFile(typeof(object).Assembly.Location), .. extra],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, deterministic: true));

    private static byte[] Emit(CSharpCompilation source, OptimizationLevel level = OptimizationLevel.Release)
    {
        using var stream = new MemoryStream();
        var result = source.WithOptions(source.Options.WithOptimizationLevel(level)).Emit(stream);
        Require(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
        return stream.ToArray();
    }

    private static void Unknown(HeapSummary summary) =>
        Require(!summary.Complete && !string.IsNullOrWhiteSpace(summary.Reason), "unexpected success " + summary.Method);

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }
}
