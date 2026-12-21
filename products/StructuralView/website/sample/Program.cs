using System.Runtime.CompilerServices;
using System.Text.Json;
using Basics;
using Checkout;
using Immutive.StructuralView;

// Run the same scenario as the browser and exercise the standalone examples.
// ブラウザーと同じ処理を実行し、独立した例の結果も照合します。
if (args is ["--core"])
{
    CoreTour.Run(Console.Out);
    return;
}
#if VALIDATION
if (args is ["--validation"])
{
    ValidationTour.Run(Console.Out);
    return;
}
#endif
#if EDITING
if (args is ["--editing"])
{
    await EditTour.Run(Console.Out);
    return;
}
if (args is ["--lists"])
{
    Lists.Run(Console.Out);
    return;
}
#endif

var review = new Review();
var basic = Basic.Snapshot();
VerifyBasic(basic);
if (args is ["--snapshots", var directory])
{
    Directory.CreateDirectory(directory);
    await File.WriteAllTextAsync(Path.Combine(directory, "basic.json"),
        JsonSerializer.Serialize(basic, JsonSerializerOptions.Web));
    await File.WriteAllTextAsync(Path.Combine(directory, "initial.json"), await review.RunJson("{}"));
    await File.WriteAllTextAsync(Path.Combine(directory, "initial.ja.json"), await review.RunJson("""{"lang":"ja"}"""));
}
else
{
    var options = args is [var json] ? JsonSerializer.Deserialize(json, Transport.Default.Input) : null;
    var result = await review.Run(options ?? new());
    Console.WriteLine(JsonSerializer.Serialize(result, Transport.Default.Result));
    Console.WriteLine(result.Report);
}
Exercises.Run();
CoreTour.Run();
#if VALIDATION
ValidationTour.Run();
#endif
#if EDITING
await EditTour.Run();
Lists.Run();
#endif
await Verify();

static void Check(bool passed, [CallerArgumentExpression(nameof(passed))] string? expression = null)
{
    if (!passed) throw new InvalidOperationException($"Review check failed: {expression}");
}

static void VerifyBasic(BasicSnapshot basic)
{
    Check(basic.Fields is [
        ("Items", "Repeated", 0),
        ("Id", "Scalar", 1),
        ("Position", "Group", 1),
        ("X", "Scalar", 2),
        ("Y", "Scalar", 2)
    ]);
    Check(basic.Cases.Count == 3 && basic.Cases.Values.All(pair => pair.Length == 2));
    var schema = Data.StructureSchema;
    var items = schema.GetFields().Single();
    Check(items is { MemberId: "Items", Kind: StructureFieldKind.Repeated,
        Repetition: StructureRepeatKind.KeyedSequence });
    var item = schema.GetFields(items).Single();
    Check(schema.GetFields(item).Single(f => f.MemberId == "Id").Kind == StructureFieldKind.Scalar);
    var position = schema.GetFields(item).Single(f => f.MemberId == "Position");
    Check(position.Kind == StructureFieldKind.Group);
    Check(schema.GetFields(position).ToArray() is [
        { MemberId: "X", Kind: StructureFieldKind.Scalar },
        { MemberId: "Y", Kind: StructureFieldKind.Scalar }
    ]);
    foreach (var invalidId in new[] { "A", null })
    {
        var (original, _) = Basic.Inputs(false);
        var invalid = new Data([original.Items[0], new Item(invalidId!, new Point(20, 2))]);
        try
        {
            _ = schema.Compare(original, invalid).Changes.ToArray();
            throw new InvalidOperationException("An invalid item ID was accepted.");
        }
        catch (ArgumentException) { }
    }

    foreach (var keepB in new[] { false, true })
    {
        var (before, after) = Basic.Inputs(keepB);
        var total = keepB ? 1 : 2;
        Check(Basic.Manual(before, after) == total);
        var diff = Basic.Both(before, after);
        var markdown = Basic.Display(diff);
        Check(markdown.Contains("010") && markdown.Contains("015"));
        Check(markdown.Contains("020") == !keepB && markdown.Contains("025") == !keepB);
        Check(diff.Changes.All(c => c.Path.LastSegment?.MemberId == nameof(Point.X)));
        Check(diff.Changes.First() is { Before.Value: 10, After.Value: 15 });
#if EDITING
        Check(Basic.Edit(before) == (10, 15));
        Check(before.Items is [("A", (10, 1)), ("B", (20, 2))]);
#endif
        foreach (var scope in new[] { "both", "a", "b" })
        {
            var result = basic.Cases[scope][keepB ? 1 : 0];
            Check(result.BeforeRows is [("A", (10, 1)), ("B", (20, 2))]);
            Check(result.Rows is [("A", (15, 1)), ("B", (var x, 2))] && x == (keepB ? 20 : 25));
            Check(result.Total == total && result.Count == result.Changes.Length);
            Check((scope, keepB) switch
            {
                ("both", false) => result.Changes is [("A", 10, 15), ("B", 20, 25)],
                ("b", false) => result.Changes is [("B", 20, 25)],
                ("b", true) => result.Changes is [],
                _ => result.Changes is [("A", 10, 15)]
            });
        }
    }
}

static async Task Verify()
{
    var review = new Review();
    var baseline = await review.Run(new());
    Check(baseline is { Count: 2, Hidden: 0, Total: 2, Type: "StructureComparison" });
    Check(baseline.Changes.Any(c => c is { Field: "TimeoutMs", Route: "pay", Before: 1000, After: 2000 }));
    Check(baseline.Changes.Any(c => c is { Field: "MaxAttempts", Route: "pay", Before: 2, After: 3 }));
    var (before, after) = Review.Inputs();
    Check(Review.Manual(before, after) == baseline.Count);

    var moved = await review.Run(new(Reversed: true));
    Check(moved.Rows[1].Id == "pay" && moved.Changes.SequenceEqual(baseline.Changes));
    var full = await review.Run(new(Scope: "all", Reversed: true));
    Check(full.Changes.Any(c => c.Kind == "Reordered") && full.Count == moved.Total);

    var limited = await review.Run(new(Scope: "time"));
    Check(limited.Changes is [{ Field: "TimeoutMs" }] && limited.Total == 2);
    var compact = await review.Run(new(Compact: true));
    Check(compact is { Count: 2, Hidden: 1 });
    Check(compact.Changes.Single(c => c.Visible).AfterText == "2000");
    Check((await review.Run(new(Compact: true, Ms: 1000))) is { Count: 1, Hidden: 1 });
    Check((await review.Run(new(Pair: "same"))).Count == 0);
    Check((await review.Run(new(Pair: "other"))) is { Count: 0, Total: 1 });
    Check((await review.Run(new(Pair: "other", Scope: "all"))).Changes is [{ Route: "health" }]);

    var japanese = await review.Run(new(Lang: "ja"));
    Check(japanese.Report.Contains("最大試行回数") && baseline.Report.Contains("Max attempts"));
    Check(japanese.Changes.Select(c => c.Path).SequenceEqual(baseline.Changes.Select(c => c.Path)));

#if EDITING
    var invalid = await review.Run(new(Action: "set", Attempts: 0, Lang: "ja"));
    Check(!invalid.Edit.Valid && invalid.Edit.Message.Contains("最大試行回数"));
    Check((await review.Run(new(Action: "save"))).Edit is { Draft: 0, Saved: 3, Calls: 0 });
    Check((await review.Run(new(Action: "undo"))).Edit is { Draft: 3, CanRedo: true });
    Check((await review.Run(new(Action: "redo"))).Edit.Draft == 0);
    await review.Run(new(Action: "set", Attempts: 2));
    var rejected = await review.Run(new(Action: "reject"));
    Check(rejected.Edit is { Draft: 2, Saved: 3, Dirty: true, Status: "rejected", Calls: 1 });
    var saved = await review.Run(new(Action: "save", Pair: "live-b"));
    Check(saved.Edit is { Draft: 2, Saved: 2, Dirty: false, Status: "saved", Calls: 2 });
    Check((await review.Run(new(Action: "set", Attempts: 4))).Edit.Dirty);
    Check((await review.Run(new(Action: "save", Pair: "live-b"))).Count == 2);
    Check((await review.Run(new(Action: "reset"))).Edit is { Draft: 3, Calls: 0 });

    var timing = new Review();
    var half = await timing.Run(new(Action: "seconds", Seconds: "0.0005"));
    Check(half.Edit is { Valid: false, DraftMs: 2000, Seconds: "0.0005", InputError: "Inexact" });
    Check((await timing.Run(new(Action: "save"))).Edit is { Calls: 0, Status: "invalid" });
    Check((await timing.Run(new(Action: "seconds", Seconds: "0"))).Edit is { Valid: false, InputError: null });
    Check((await timing.Run(new(Action: "seconds", Seconds: "2.25"))).Edit is { Valid: true, DraftMs: 2250 });
    Check((await timing.Run(new(Action: "undo"))).Edit.DraftMs == 0);
    Check((await timing.Run(new(Action: "redo"))).Edit.DraftMs == 2250);
    Check((await timing.Run(new(Action: "reject"))).Edit is { SavedMs: 2000, DraftMs: 2250 });
    var changed = await timing.Run(new(Action: "save", Pair: "a-b"));
    Check(changed.Edit is { Calls: 2, SavedMs: 2250, Seconds: "2.25" });
    Check(changed.Changes is [{ Field: "TimeoutMs", Before: 2000, After: 2250 }]);
    var loaded = await new Review().Run(new(Pair: "a-b", Saved: 3, SavedMs: 2250));
    Check(loaded.Changes.SequenceEqual(changed.Changes) && loaded.Edit.Calls == 0);
    Check((await new Review().Run(new(Saved: 3, SavedMs: -1))).Edit.SavedMs == 2000);

    var shared = new Review();
    var restored = await shared.Run(new(Pair: "live-b", Saved: 4, Lang: "ja"));
    Check(restored.Edit is { Draft: 4, Saved: 4, Calls: 0, Dirty: false });
    Check(restored.Changes.Any(c => c is { Field: "MaxAttempts", Before: 2, After: 4 }));
    Check((await shared.Run(new(Pair: "a-b"))).Changes is [{ Before: 3, After: 4 }]);
    Check((await new Review().Run(new(Saved: 0))).Edit.Saved == 3);
#endif

    Check((await review.Run(new(Pair: "live-a"))).Count == 2);
    Check((await review.Run(new(Pair: "a-b"))).Changes is [{ Field: "MaxAttempts", Before: 3, After: 2 }]);
    Check((await review.Run(new(Pair: "live-b"))).Changes is [{ Field: "TimeoutMs" }]);
}
