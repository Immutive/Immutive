using Immutive.SemanticsAnalysis;
using static Immutive.SemanticsAnalysis.HeapValue;

// Interpret derived summaries with public APIs. Never invoke target code.
internal static class MathNetHeapChecks
{
    internal static void Check(HeapSummary method)
    {
        void Require(bool ok) { if (!ok) throw new InvalidDataException(method.Method); }
        var e = method.AnalyzeEffects();
        Require(e.Complete);
        if (method.Method == "MathNet.Numerics.Generate.LinearRangeInt32(int,int)")
        {
            Require(e.NoExternalRead == Verdict.Proved && e.NoExternalWrite == Verdict.Proved && e.NoEscape == Verdict.Unknown);
            void Range(int start, int stop, params int[] expected)
            {
                var r = method.Evaluate(new HeapState(), Int(start), Int(stop));
                Require(r.Outcome == HeapOutcome.Returned && r.ReturnValue == Ref(1) &&
                    r.Escaped is [1] && r.Allocated is [1] && r.Effects.All(a => !a.External) &&
                    r.After.Length(1) == expected.Length &&
                    Enumerable.Range(0, expected.Length).Select(i => r.After.Element(1, i)).SequenceEqual(expected));
            }
            Range(7, 7, 7);
            Range(3, 6, 3, 4, 5, 6);
            Range(2, -1, 2, 1, 0, -1);
            Range(int.MinValue, int.MaxValue);
            var negative = method.Evaluate(new HeapState(), Int(0), Int(int.MaxValue));
            Require(negative.Exception == nameof(OverflowException) && negative.Allocated.IsEmpty);
            return;
        }
        Require(method.Method.EndsWith(".ILUTPElementSorter.Exchange(int[],int,int)", StringComparison.Ordinal));
        Require(e.NoExternalRead == Verdict.Unknown && e.NoExternalWrite == Verdict.Unknown && e.NoEscape == Verdict.Proved);
        var before = new HeapState().Array(1, 23, -19);
        foreach (int first in new[] { 0, 1 })
        {
            var r = method.Evaluate(before, Ref(1), Int(first), Int(1));
            Require(r.Outcome == HeapOutcome.Returned && r.Escaped.IsEmpty && r.Allocated.IsEmpty &&
                r.After.Element(1, first) == -19 && r.After.Element(1, 1) == before.Element(1, first) &&
                r.Effects.Count(a => a.External && a.Write) == 2 && r.Effects.Count(a => a.External && !a.Write) == 2);
        }
        var bad = method.Evaluate(before, Ref(1), Int(0), Int(2));
        Require(bad.Exception == nameof(IndexOutOfRangeException) && !bad.Effects.Any(a => a.Write));
        var missing = method.Evaluate(before, Null, Int(0), Int(1));
        Require(missing.Exception == nameof(NullReferenceException) && missing.Effects.IsEmpty);
    }
}
