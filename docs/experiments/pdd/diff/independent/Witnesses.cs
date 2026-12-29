using System;
using System.Linq;
using System.Collections.Generic;
using Immutive.Invariants;
using Probe;

static void Check(string name, bool accepted, IReadOnlyList<Violation> problems, string before, string after)
{
    string observed = accepted ? "yes" : string.Join(";", problems.Select(p => $"{p.Code}({string.Join(",", p.Members)})"));
#if AFTER
    string expected = after;
#else
    string expected = before;
#endif
    if (observed != expected || accepted != (problems.Count == 0))
        throw new Exception(name + " expected " + expected + ", got " + observed);
}

Check("Limit", Limit.TryCreate(3, 3, out _, out var l), l, "yes", "Fit(Current,Target)");
Check("Nulls", Nulls.TryCreate(null, null, out _, out var n), n, "yes", "Set(Count,Approved)");
Check("Edge min", Edge.TryCreate(int.MinValue, out _, out var i), i, "Within(Value)", "yes");
Check("Edge max", Edge.TryCreate(int.MaxValue, out _, out var x), x, "yes", "Within(Value)");
Check("Members", Members.TryCreate(false, false, out _, out var m), m, "Choose(A,B)", "Choose(B,A)");
Check("Order", Order.TryCreate(false, false, out _, out var o), o, "bad(A);bad(B)", "bad(B);bad(A)");
Check("Count", Count.TryCreate(false, out _, out var c), c, "Required(Enabled)", "Required(Enabled);Required(Enabled)");
Check("Keyword", @event.TryCreate(false, out _, out var e), e, "旧\"\\\r\n(class)", "New(class)");
Check("Declaration named", Declaration.TryCreate(Start: 0, End: 1, result: out _, violations: out var d), d, "yes", "yes");
Check("Declaration positional", Declaration.TryCreate(0, 1, out _, out var p), p, "yes", "Ordered(Start,End)");
foreach (bool? flag in new bool?[] { false, true, null })
{
    string expectation = flag is false ? "Check(Flag)" : "yes";
    Check("Refactoring", Refactoring.TryCreate(flag, out _, out var f), f, expectation, expectation);
}
Check("Sparse", Sparse.TryCreate(743521, out _, out var s), s, "yes", "Check(Value)");
Check("Budget", Budget.TryCreate(true, true, out _, out var b), b, "yes", "Check(A,B)");
Check("Unsupported", Unsupported.TryCreate(0L, out _, out var u), u, "yes", "Positive(Price)");
#if AFTER
try
{
    Throws.TryCreate(false, out _, out _);
    throw new Exception("Missing exception");
}
catch (InvalidOperationException ex) when (ex.Message == "No verdict") { }
#else
Check("Throws", Throws.TryCreate(false, out _, out var t), t, "Check(Active)", "");
#endif
#if BATCH
Check("Batch", Batch.TryCreate(int.Parse(args[0]), out _, out var a), a, "yes", "Available(Serial)");
Console.WriteLine("18 independent witness checks passed");
#else
Console.WriteLine("17 independent witness checks passed");
#endif
