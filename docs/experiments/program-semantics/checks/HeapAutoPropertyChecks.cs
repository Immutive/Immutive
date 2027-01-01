using Immutive.SemanticsAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using static Immutive.SemanticsAnalysis.HeapLocation;
using static Immutive.SemanticsAnalysis.HeapValue;

internal static class HeapAutoPropertyChecks
{
    private const string Code = """
        public class Row
        {
            public int Count { get; } = 99;
            public string Name { get; set; }
            public bool Active { get; private set; }
            public Row Next { private get; set; }
            public string Follow() => Next.Name;
            public int Forward() => Count;
            public virtual int Open { get; }
            public int Adjusted { get => field + 1; set; }
        }
        class Child : Row
        {
            public int Other;
            public new int Count { get; }
        }
        static class Use { public static int Read(Child x) => x.Count; }
        """;
    private const string Read = "Use.Read(Child)", Hidden = "public new int Count { get; }";
    private const string Count = "<Count>k__BackingField", Name = "<Name>k__BackingField", Next = "<Next>k__BackingField";
    private static readonly HeapState Input = new HeapState().Object(1, "Row").Object(2, "Row").Object(3, "Child")
        .String(4).Field(1, Next, Ref(2)).Field(2, Name, Ref(4))
        .Field(3, Count, Int(11)).Field(3, "Row." + Count, Int(23)).Field(3, "Other", Int(37));

    internal static void Run()
    {
        var source = Compile(Code);
        var session = new AnalysisSession(source);
        Check(session, EvidenceKind.Source);
        Rebind(session);
        Boundaries();
        foreach (var level in new[] { OptimizationLevel.Debug, OptimizationLevel.Release })
        {
            using var stream = new MemoryStream();
            var result = source.WithOptions(source.Options.WithOptimizationLevel(level)).Emit(stream);
            Require(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
            var image = stream.ToArray();
            Check(new AnalysisSession(implementation: image), EvidenceKind.IL);
            var client = Compile("""
                class Client {
                    static int Direct(Row x) => x.Count;
                    static int Through(Row x) => x.Forward();
                }
                """, MetadataReference.CreateFromImage(image));
            var mixed = new AnalysisSession(client, image);
            Require(mixed.AnalyzeHeap("Client.Through").Evaluate(Input.Field(1, Count, Int(12)), Ref(1))
                .ReturnValue == Int(12) && !mixed.AnalyzeHeap("Client.Direct").Complete, "external property boundary");
        }
        Console.WriteLine("Passed auto-property reads, backing fields, visibility and getter edits.");
    }

    private static void Check(AnalysisSession session, EvidenceKind kind)
    {
        HeapSummary Getter(string property, string type, HeapValue expected)
        {
            string key = $"Row.get_{property}(this Row)", field = $"<{property}>k__BackingField";
            var s = session.AnalyzeHeap(key);
            var paths = s.AnalyzeReadPaths();
            var r = s.Evaluate(Input.Field(1, field, expected), Ref(1));
            Require(s.ResultType == type && s.Dependencies.Any(d => d.Kind == kind && d.Method == key) &&
                paths.Complete && paths.ReturnPath.Argument == 0 && paths.ReturnPath.Fields.SequenceEqual([new("Row", field)]) &&
                paths.Reads is [var read] && read.Method == key && r.ReturnValue == expected &&
                r.ReturnDependencies.SequenceEqual([Field(1, field)]) &&
                r.Effects is [{ Write: false } access] && access.Site == read.Site &&
                s.Evaluate(Input, Null) is { Exception: nameof(NullReferenceException), Effects.IsEmpty: true },
                s.Reason ?? paths.Reason ?? r.Reason ?? key);
            return s;
        }
        var count = Getter("Count", "int", Int(17));
        Require(count.Evaluate(Input.Field(1, "Count", Int(99)), Ref(1)).Outcome == HeapOutcome.Unknown,
            "missing storage replaced by initializer or property name");
        Getter("Name", "string", Ref(4));
        Getter("Next", "Row", Ref(2));
        var active = Getter("Active", "bool", Int(1));
        foreach (int n in new[] { -1, 0, 2 })
        {
            var r = active.Evaluate(Input.Field(1, "<Active>k__BackingField", Int(n)), Ref(1));
            Require(n == 0 ? r.ReturnValue == Int(0) : r.Outcome == HeapOutcome.Unknown, "Boolean storage");
        }
        var follow = session.AnalyzeHeap("Row.Follow(this Row)");
        var hit = follow.Evaluate(Input, Ref(1));
        var miss = follow.Evaluate(Input.Field(1, Next, Null), Ref(1));
        Require(follow.AnalyzeReadPaths() is { Complete: true } paths &&
            paths.ReturnPath.Fields.SequenceEqual([new("Row", Next), new("Row", Name)]) &&
            hit.ReturnValue == Ref(4) && hit.Effects.Select(e => e.Location).SequenceEqual([Field(1, Next), Field(2, Name)]) &&
            miss.Exception == nameof(NullReferenceException) && miss.Effects.Length == 1 &&
            miss.ControlDependencies.Contains(Field(1, Next)), follow.Reason ?? "private getter composition");
        Require(!session.AnalyzeHeap("Row.get_Open(this Row)").Complete, "virtual getter");
        // A C# 14 accessor can have associated storage and still execute its own code.
        var adjusted = session.AnalyzeHeap("Row.get_Adjusted(this Row)");
        Require(kind == EvidenceKind.Source && !adjusted.Complete ||
            adjusted.Evaluate(Input.Field(1, "<Adjusted>k__BackingField", Int(8)), Ref(1)).ReturnValue == Int(9),
            "explicit accessor mistaken for an automatic getter");
        Require(session.AnalyzeHeap(Read).Evaluate(Input, Ref(3)).ReturnValue == Int(11), "hidden getter");
    }

    private static void Boundaries()
    {
        var guarded = Compile("""
            public partial class P
            {
                public partial int Split { get; set; }
                [field: System.NonSerialized] public int Marked { get; set; }
                public int Locked {
                    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.Synchronized)]
                    get;
                }
            }
            public partial class P { public partial int Split { get; set => field = value; } }
            """);
        Require(!guarded.GetDiagnostics().Any(d => d.Severity == DiagnosticSeverity.Error), "guarded fixture");
        var session = new AnalysisSession(guarded);
        foreach (var property in new[] { "Split", "Marked", "Locked" })
            Require(!session.AnalyzeHeap($"P.get_{property}(this P)").Complete, "unsafe getter " + property);

        // No callee changes. The only link to the image is a field type.
        byte[] Image(string member)
        {
            using var stream = new MemoryStream();
            var emit = Compile("public class Cell { " + member + " }").Emit(stream);
            Require(emit.Success, string.Join(Environment.NewLine, emit.Diagnostics));
            return stream.ToArray();
        }
        var original = Image("");
        var client = Compile("class Holder { public Cell Item { get; } }", MetadataReference.CreateFromImage(original));
        var mixed = new AnalysisSession(client, original);
        const string key = "Holder.get_Item(this Holder)";
        var input = new HeapState().Object(1, "Holder").Object(2, "Cell").Field(1, "<Item>k__BackingField", Ref(2));
        var first = mixed.AnalyzeHeap(key);
        var other = Image("static Cell() { }");
        Require(first.Evaluate(input, Ref(1)).ReturnValue == Ref(2) &&
            !mixed.Update(client, other).AnalyzeHeap(key).Complete &&
            !new AnalysisSession(client, other).AnalyzeHeap(key).Complete &&
            first.Evaluate(input, Ref(1)).ReturnValue == Ref(2), first.Reason ?? "signature-only dependency");
    }

    private static void Rebind(AnalysisSession first)
    {
        var old = first.AnalyzeHeap(Read);
        var manual = first.Update(Compile(Code.Replace(Hidden, "public new int Count => Other;")));
        var changed = manual.AnalyzeHeap(Read).Evaluate(Input, Ref(3));
        var inherited = manual.Update(Compile(Code.Replace(Hidden, "")));
        var result = inherited.AnalyzeHeap(Read).Evaluate(Input, Ref(3));
        Require(changed.ReturnValue == Int(37) && result.ReturnValue == Int(23) &&
            result.ReturnDependencies.SequenceEqual([Field(3, "Row." + Count)]) &&
            !inherited.AnalyzeHeap("Child.get_Count(this Child)").Complete && old.Evaluate(Input, Ref(3)).ReturnValue == Int(11),
            "stale getter after replacement or removal");
        var restricted = first.Update(Compile(Code.Replace(Hidden, "public new int Count { private get; set; }")));
        Require(!restricted.AnalyzeHeap(Read).Complete, "inaccessible getter after edit");
    }

    private static CSharpCompilation Compile(string text, params MetadataReference[] extra) =>
        CSharpCompilation.Create(extra.Length == 0 ? "Properties" : "Consumer", [CSharpSyntaxTree.ParseText(text)],
            [MetadataReference.CreateFromFile(typeof(object).Assembly.Location), .. extra],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, deterministic: true));

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }
}
