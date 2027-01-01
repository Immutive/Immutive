using System.Security.Cryptography;
using Immutive.SemanticsAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using static Immutive.SemanticsAnalysis.HeapLocation;
using static Immutive.SemanticsAnalysis.HeapValue;

internal static class HeapCallChecks
{
    private const string Library = """
        public class Node
        {
            public Node Get(ref Node field, int index)
            {
                Node value = field;
                if (value == null)
                {
                    value = this;
                    field = value;
                }
                return value;
            }
        }
        public readonly struct Box<T>
        {
            public readonly Node Value;
            public Box(Node value) { Value = value; }
        }
        """;
    private const string Client = """
        public abstract class B : Node
        {
            public abstract Node Item { get; }
            public abstract Node Cached { get; }
            public abstract Box<D> Raw { get; }
            public abstract Box<D> Packed { get; }
        }
        public sealed class D : B
        {
            Node first, second;
            public override Node Item => first;
            public override Node Cached => Get(ref first, 2);
            public override Box<D> Raw => new Box<D>(first);
            public override Box<D> Packed => new Box<D>(Get(ref first, 2));
            public Node Read() => Item;
            public Node Resolve() => Cached;
            public Box<D> Wrap() => Raw;
            public Box<D> Pack() => Packed;
            public Node Continue() => Replace(Item);
            Node Replace(Node ignored) { first = second; return second; }
        }
        """;

    private const string Read = "D.Read(this D)", Resolve = "D.Resolve(this D)", Pack = "D.Pack(this D)";
    private const string Wrap = "D.Wrap(this D)", Continue = "D.Continue(this D)";
    private static readonly HeapState Input = new HeapState().Object(1, "D").Object(2, "Node")
        .Array(3, 7).Field(1, "second", Ref(2));

    internal static void Run()
    {
        var library = Emit(Library, name: "Common");
        foreach (var dependency in new byte[]?[] { null, library })
        {
            byte[] Primary(string code) => Emit(dependency == null ? Library + code : code, dependency);
            var image = Primary(Client);
            var session = new AnalysisSession(implementation: image, heapDependency: dependency);
            foreach (var key in new[] { Read, Continue, Resolve, Wrap, Pack })
                Check(session.AnalyzeFirstCall(key), key);

            // Only the address supplied to Get changes. Both the old and new slots exist.
            var before = session.AnalyzeFirstCall(Pack);
            var edit = Primary(Client.Replace("Get(ref first, 2)", "Get(ref second, 2)"));
            var state = Input.Field(1, "first", Ref(1));
            foreach (var next in new[] { session.Update(implementation: edit, heapDependency: dependency),
                new AnalysisSession(implementation: edit, heapDependency: dependency) })
            {
                var summary = next.AnalyzeFirstCall(Pack);
                Require(summary.Complete && summary.ReturnSource.Fields.SequenceEqual([new("D", "second")]) &&
                    summary.Evaluate(state, Ref(1)).Reference == Ref(2), summary.Reason ?? "stale ref argument");
            }
            Require(before.Evaluate(state, Ref(1)).Reference == Ref(1), "changed old snapshot");

            var write = Primary(Client.Replace("Item => first;", "Item { get { first = second; return first; } }"));
            Reject(session.Update(implementation: write, heapDependency: dependency), Read, "write before read");
            var small = new AnalysisSession(implementation: image, heapDependency: dependency, options: new(1));
            Require(!small.AnalyzeFirstCall(Pack).Complete, "work limit");
            // A budget sufficient for binding alone must preserve the
            // binding without claiming a successful composition.
            var cold = new AnalysisSession(implementation: image, heapDependency: dependency);
            int limit = checked((int)cold.BindFirstVirtualCall(Pack).Work);
            var partial = new AnalysisSession(implementation: image, heapDependency: dependency, options: new(limit))
                .AnalyzeFirstCall(Pack);
            Require(partial is { Complete: false, Site.Complete: true } &&
                partial.Evaluate(state, Ref(1)).Outcome == HeapOutcome.Unknown, "composition budget");
            if (dependency == null) continue;
            Require(before.Dependencies.Any(d => d.Kind == EvidenceKind.IL &&
                d.Version == Convert.ToHexStringLower(SHA256.HashData(dependency))), "missing imported implementation");
            Require(!session.Update(implementation: image).AnalyzeFirstCall(Pack).Complete, "removed dependency");
            Replacements(session, image);
        }
        Console.WriteLine("Passed first-call reads, cache boundaries, wrapped references and replacement checks.");
    }

    private static void Check(HeapCallSummary summary, string key)
    {
        // The getter reached by Wrap passes even a null field value to the constructor.
        bool guarded = key is Resolve or Pack;
        HeapField? storage = key is Wrap or Pack ? new("Box`1[D]", "Value") : null;
        Require(summary.Complete && summary.Work > 0 && summary.Site is { Complete: true } site &&
            site.Method == key && site.RetainedReceivers == (key == Continue ? 1 : 0) &&
            site.Dependencies.All(d => summary.Dependencies.Contains(d)) && summary.RequiresNonNullValue == guarded &&
            summary.ResultField == storage && summary.ReturnSource.Argument == 0 &&
            summary.ReturnSource.Fields.SequenceEqual([new("D", "first")]) &&
            summary.Reads is [var read] && read.Path.Argument == 0 &&
            read.Path.Fields.SequenceEqual(summary.ReturnSource.Fields), summary.Reason ?? "first call " + key);

        // Replace would write second to first. Its retained receiver and continuation are outside the prefix.
        foreach (var value in new[] { Null, Ref(1), Ref(2) })
        {
            var state = Input.Field(1, "first", value);
            var result = summary.Evaluate(state, Ref(1));
            Require(result.Accesses is [{ External: true, Write: false } access] &&
                access.Location == Field(1, "first") && access.Value == value &&
                access.Site == summary.Reads[0].Site && access.DataDependencies.SequenceEqual([access.Location]),
                result.Reason ?? "read provenance " + key);
            if (guarded && value == Null)
                Require(result is { Outcome: HeapOutcome.Unknown, Reference: null, After: null, Reason.Length: > 0 },
                    "cache miss is not a successful null or a simulated fill");
            else
                Require(result.Outcome == HeapOutcome.Returned && result.Reference == value &&
                    result.Exception == null && result.After == state, "changed identity or state " + key);
        }

        var nil = summary.Evaluate(Input, Null);
        Require(nil is { Outcome: HeapOutcome.Threw, Exception: nameof(NullReferenceException),
            Reference: null, Accesses.IsEmpty: true } && nil.After == Input, "null before target");
        Require(summary.Evaluate(Input, Ref(1)).Outcome == HeapOutcome.Unknown &&
            summary.Evaluate(Input.Field(2, "first", Ref(1)), Ref(2)).Outcome == HeapOutcome.Unknown,
            "missing slot or wrong receiver");
        foreach (var wrong in new[] { Int(0), Ref(3) })
            Require(summary.Evaluate(Input.Field(1, "first", wrong), Ref(1)).Outcome == HeapOutcome.Unknown,
                "wrong value in reference slot");
    }

    private static void Replacements(AnalysisSession session, byte[] image)
    {
        foreach (var (old, replacement, key) in new[] {
            ("Node value = field;", "field = this; Node value = field;", Resolve),
            ("value == null", "value != null", Pack),
            ("return value;", "return this;", Resolve),
            ("return value;", "return field;", Pack),
            ("Value = value;", "Value = null;", Pack),
            ("readonly Node Value;", "readonly object Value;", Pack) })
        {
            var library = Emit(Library.Replace(old, replacement), name: "Common");
            foreach (var next in new[] { session.Update(implementation: image, heapDependency: library),
                new AnalysisSession(implementation: image, heapDependency: library) })
            {
                Reject(next, key, replacement);
                Require(next.AnalyzeFirstCall(Read).Complete, "unrelated direct read");
            }
        }
    }

    private static void Reject(AnalysisSession session, string key, string change) =>
        Require(session.BindFirstVirtualCall(key).Complete &&
            session.AnalyzeFirstCall(key) is { Complete: false, Reason.Length: > 0 },
            "expected a bound slot with unsupported body: " + change);

    private static byte[] Emit(string text, byte[]? dependency = null, string name = "Primary")
    {
        var core = MetadataReference.CreateFromFile(typeof(object).Assembly.Location);
        var compilation = CSharpCompilation.Create(name, [CSharpSyntaxTree.ParseText(text)],
            dependency == null ? [core] : [core, MetadataReference.CreateFromImage(dependency)],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,
                optimizationLevel: OptimizationLevel.Release, deterministic: true));
        using var stream = new MemoryStream();
        var result = compilation.Emit(stream);
        Require(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
        return stream.ToArray();
    }

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }
}
