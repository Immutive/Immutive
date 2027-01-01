using Immutive.SemanticsAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using static Immutive.SemanticsAnalysis.HeapValue;

internal static class HeapReuseChecks
{
    internal static void Run()
    {
        SourceEdits();
        ImageEdits();
        RemovedWrite();
        Console.WriteLine("Passed heap summary reuse and revalidation across snapshots.");
    }

    private static void SourceEdits()
    {
        const string text = """
            static class Use
            {
                static int Run() => Read();
                static int Read() => new Box(40, 70).N + Offset();
                static int Offset() => 2;
                static int Other() => 1;
            }
            sealed class Box { public int N; public Box(int a, int b) { N = a; } }
            """;
        var source = Compile(text);
        var first = new AnalysisSession(source);
        var root = first.AnalyzeHeap("Use.Run");
        var read = first.AnalyzeHeap("Use.Read");
        var offset = first.AnalyzeHeap("Use.Offset");
        Require(root.Complete && read.Complete && offset.Complete, "warm source chain");
        Require(ReferenceEquals(root, first.Update(source).AnalyzeHeap(root.Method)), "same compilation");

        var changedOptions = first.Update(source, options: new(WorkLimit: 49_999)).AnalyzeHeap(root.Method);
        Require(changedOptions.Complete && !ReferenceEquals(root, changedOptions), "changed query defaults");

        const string recursive = """
            class Item { public Item Next; }
            static class Walk
            {
                static int N(Item i) { if (i == null) return 0; return N(i.Next); }
            }
            """;
        var walk = new AnalysisSession(Compile(recursive));
        var old = walk.AnalyzeHeap("Walk.N");
        var again = walk.Update(Compile(recursive + " class Extra { }")).AnalyzeHeap("Walk.N");
        Require(old.Complete && ReferenceEquals(old, again) && again.Evaluate(
            new HeapState().Object(1, "Item").Field(1, "Next", Ref(1)), Ref(1)).Diverges, "tail edge");

        // Keep line and column positions fixed for every surviving call.
        var other = Compile(text.Replace("=> 1;", "=> 9;"));
        var next = first.Update(other);
        Require(ReferenceEquals(root, Check(next, new(other), "Use.Run", 42)) &&
            ReferenceEquals(read, next.AnalyzeHeap("Use.Read")) &&
            ReferenceEquals(offset, next.AnalyzeHeap("Use.Offset")), "unrelated edit rebuilt the chain");

        foreach (var (edit, value, sameOffset) in new[] {
            (text.Replace("=> 2;", "=> 3;"), 43, false),
            (text.Replace("N = a;", "N = b;"), 72, true),
            (text.Replace("sealed class", "\nsealed class"), 42, true) })
        {
            var changed = Compile(edit);
            var updated = next.Update(changed);
            var current = Check(updated, new(changed), "Use.Run", value);
            Require(!ReferenceEquals(root, current) && !ReferenceEquals(read, updated.AnalyzeHeap("Use.Read")) &&
                ReferenceEquals(offset, updated.AnalyzeHeap("Use.Offset")) == sameOffset, "wrong invalidation: " + edit);
        }
        Require(root.Evaluate(new()).ReturnValue == Int(42), "mutated original snapshot");

        var overloaded = Compile(text.Replace("=> 1;", "=> 1; static int Run(int n) => n;"));
        var ambiguous = first.Update(overloaded);
        Require(ReferenceEquals(root, ambiguous.AnalyzeHeap(root.Method)), "unchanged exact overload");
        Unknown(ambiguous, new(overloaded), "Use.Run");
        var invalid = Compile(text.Replace("N = a;", "N = a + 1;"));
        Unknown(first.Update(invalid), new(invalid), "Use.Run");
        foreach (var budget in new[] { new AnalysisOptions(WorkLimit: 0), new(TimeLimit: TimeSpan.Zero) })
            Unknown(first.Update(source, options: budget), new(source, options: budget), "Use.Run");
    }

    private static void RemovedWrite()
    {
        const string text = """
            static class Ops
            {
                static int Run(int[] a) => Set(a);
                static int Set(int[] a) { a[0] = 1; return 0; }
            }
            """;
        var baseline = new AnalysisSession(Compile(text));
        var before = baseline.AnalyzeHeap("Ops.Run");
        var edit = Compile(text.Replace("a[0] = 1;", ""));
        var update = baseline.Update(edit);
        var after = update.AnalyzeHeap("Ops.Run");
        var fresh = new AnalysisSession(edit).AnalyzeHeap("Ops.Run");
        var state = new HeapState().Array(1, 7);
        var x = before.Evaluate(state, Ref(1));
        var y = after.Evaluate(state, Ref(1));
        Require(before.AnalyzeEffects().NoExternalWrite == Verdict.Unknown && x.ReturnValue == Int(0) &&
            x.After.Element(1, 0) == 1 && after.AnalyzeEffects().NoExternalWrite == Verdict.Proved &&
            y.ReturnValue == x.ReturnValue && y.After.Element(1, 0) == 7 && y.Effects.IsEmpty &&
            after.Dependencies.ToHashSet().SetEquals(fresh.Dependencies) &&
            after.Evaluate(new(), Null).Outcome == HeapOutcome.Returned &&
            before.Evaluate(new(), Null).Exception == nameof(NullReferenceException), "removed write");
        var pending = baseline.Update(edit);
        Require(pending.Retained == 2 && pending.Update(edit).Retained == 0, "old candidate lifetime");
    }

    private static void ImageEdits()
    {
        const string library = """
            public static class Api
            {
                public static int Run() => Target();
                public static int Target() => Hidden.Read();
            }
            static class Hidden { public static int Read() => 42; }
            """;
        const string client = """
            static class Client
            {
                static int Run() => Api.Run();
                static int Direct() => Api.Target();
                static int Local() => 7;
            }
            """;
        var image = Emit(library);
        var binary = new AnalysisSession(implementation: image);
        var il = binary.AnalyzeHeap("Api.Run");
        Require(il.Complete && ReferenceEquals(il, binary.Update(implementation: [.. image]).AnalyzeHeap("Api.Run")),
            "unchanged IL image");
        var source = Compile(client, MetadataReference.CreateFromImage(image));
        var first = new AnalysisSession(source, image);
        var run = first.AnalyzeHeap("Client.Run");
        var local = first.AnalyzeHeap("Client.Local");
        Require(ReferenceEquals(run, Check(first.Update(source, image), new(source, image), "Client.Run", 42)),
            "unchanged mixed chain");

        var edit = Compile(client + " class Other { }", MetadataReference.CreateFromImage(image));
        Require(ReferenceEquals(run, Check(first.Update(edit, image), new(edit, image), "Client.Run", 42)),
            "unchanged implementation after source edit");

        const string empty = "static class M { static Cell Empty() => null; }";
        var before = new AnalysisSession(Compile(empty + " sealed class Cell { }"));
        var localCell = before.AnalyzeHeap("M.Empty");
        byte[] cellImage = Emit("public sealed class Cell { }");
        var cellUser = Compile(empty, MetadataReference.CreateFromImage(cellImage));
        var externalCell = before.Update(cellUser, cellImage).AnalyzeHeap("M.Empty");
        Require(localCell is { Complete: true, Model: HeapModel.CSharp } &&
            externalCell is { Complete: true, Model: HeapModel.Mixed } &&
            externalCell.Dependencies.Any(d => d.Kind == EvidenceKind.ImplementationType && d.Method == "Cell"),
            "same spelling, different declaring assembly");

        // Even a change outside the call chain changes the image evidence.
        var changed = Emit(library + " class Extra { }");
        var updated = first.Update(source, changed);
        Require(!ReferenceEquals(run, Check(updated, new(source, changed), "Client.Run", 42)) &&
            ReferenceEquals(local, Check(updated, new(source, changed), "Client.Local", 7)), "image replacement");
        Unknown(first.Update(source), new(source), "Client.Run");
        var collision = Compile(client + " class Hidden { }", MetadataReference.CreateFromImage(image));
        Unknown(first.Update(collision, image), new(collision, image), "Client.Run");

        // A private MethodDef reached internally cannot satisfy a public call
        // in a later snapshot, even when both snapshots use identical bytes.
        var hidden = Emit(library.Replace("public static int Target", "private static int Target"));
        var warm = first.Update(source, hidden);
        Check(warm, new(source, hidden), "Client.Run", 42);
        Unknown(warm.Update(source, hidden), new(source, hidden), "Client.Direct");
    }

    private static HeapSummary Check(AnalysisSession updated, AnalysisSession fresh, string key, int expected)
    {
        var actual = updated.AnalyzeHeap(key);
        var baseline = fresh.AnalyzeHeap(key);
        Require(actual.Complete && baseline.Complete && actual.Model == baseline.Model &&
            actual.Dependencies.ToHashSet().SetEquals(baseline.Dependencies), actual.Reason ?? key + " evidence");
        var result = actual.Evaluate(new());
        var cold = baseline.Evaluate(new());
        Require(result.ReturnValue == Int(expected) && result.ReturnValue == cold.ReturnValue &&
            result.Effects.Select(e => (e.Write, e.Value, e.Site)).SequenceEqual(
                cold.Effects.Select(e => (e.Write, e.Value, e.Site))), key + " stale result or site");
        return actual;
    }

    private static void Unknown(AnalysisSession updated, AnalysisSession fresh, string key)
    {
        var result = updated.AnalyzeHeap(key);
        Require(result is { Complete: false, Reason.Length: > 0 } && result.Reason == fresh.AnalyzeHeap(key).Reason,
            key + " should fail as in a fresh session");
    }

    private static CSharpCompilation Compile(string text, params MetadataReference[] extra) =>
        CSharpCompilation.Create(extra.Length == 0 ? "Library" : "Caller", [CSharpSyntaxTree.ParseText(text)],
            [MetadataReference.CreateFromFile(typeof(object).Assembly.Location), .. extra],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, deterministic: true));

    private static byte[] Emit(string text)
    {
        using var stream = new MemoryStream();
        var result = Compile(text).Emit(stream);
        Require(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
        return stream.ToArray();
    }

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }
}
