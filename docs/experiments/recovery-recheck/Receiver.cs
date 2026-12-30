using System.Diagnostics;
using System.Globalization;

internal static partial class Receivers
{
    // Body is a closed choice of executable semantics in THIS program only.
    enum Body { Current = 1, IdOnly }
    enum Goal { AtMostOne = 1, One, Units }
    readonly record struct Scope(Provider Source, Body Implementation, bool Foreign, bool Restart);
    readonly record struct Question(Scope Scope, Goal Goal, int Effect, int Target);
    readonly record struct Evidence(Scope Scope, int Mask);
    static readonly Trace[] Domain = Traces().ToArray();

    static bool Known(Question q) =>
        q.Scope.Source is { Retention: >= 2 and <= 6, EarlyStart: 0 or 1 } p &&
        (p.Offers & ~All) == 0 && q.Scope.Implementation is Body.Current or Body.IdOnly &&
        q.Goal is Goal.AtMostOne or Goal.One or Goal.Units && q.Effect > 0 && q.Target > 0;

    static int? Execute(Scope s, Trace history) => s.Implementation switch
    {
        Body.Current => Writes(s.Source, history),
        Body.IdOnly => Writes(s.Source with { Offers = s.Source.Offers & ~Offers.Scoped }, history),
        _ => throw new InvalidOperationException()
    };

    static int Summarize(Scope s)
    {
        int mask = 0;
        foreach (var t in Domain)
        {
            if ((!s.Foreign && t.First == First.Foreign) || (!s.Restart && t.Restart)) continue;
            if (Execute(s, t) is int n)
            {
                if (n is < 0 or > 2) throw new InvalidOperationException();
                mask |= 1 << n;
            }
        }
        return mask;
    }

    // A summary of possible counts can be reused when the observation changes.
    // A Boolean answer alone cannot. Each slot is local to one run.
    static bool? Read(Question q, ref Evidence slot, out bool recomputed)
    {
        recomputed = false;
        if (!Known(q)) { slot = default; return null; }
        if (slot.Mask == 0 || slot.Scope != q.Scope)
        {
            slot = new(q.Scope, Summarize(q.Scope));
            recomputed = true;
        }
        if (slot.Mask == 0) return null;
        return q.Goal switch
        {
            Goal.AtMostOne => (slot.Mask & 4) == 0,
            Goal.One => slot.Mask == 2,
            Goal.Units => slot.Mask == 2 && q.Effect == q.Target,
            _ => null
        };
    }

    // Direct oracle shares the receiver model, but does not use summaries or the hand predicate.
    static bool? Full(Question q)
    {
        if (!Known(q)) return null;
        bool any = false;
        foreach (var t in Domain)
        {
            if (!q.Scope.Restart && t.Restart || !q.Scope.Foreign && t.First == First.Foreign) continue;
            if (Execute(q.Scope, t) is not int n) continue;
            any = true;
            if (q.Goal == Goal.AtMostOne ? n > 1 :
                n != 1 || q.Goal == Goal.Units && (long)n * q.Effect != q.Target) return false;
        }
        return any ? true : null;
    }

    // Re-derive a hand predicate for the exact domain instead of caching a check.
    static bool? Hand(Question q)
    {
        if (!Known(q)) return null;
        var s = q.Scope;
        var p = s.Source;
        var flags = p.Offers;
        bool apply = (flags & Offers.ApplyNew) != 0;
        bool keeps = (flags & Offers.Logged) != 0 &&
            (!s.Restart || (flags & Offers.Durable) != 0) && p.Retention > 3 + p.EarlyStart;
        if ((flags & Offers.SkipSeen) == 0 || apply && !keeps) return false;
        if (q.Goal == Goal.AtMostOne) return true;
        return apply && (flags & Offers.Sound) != 0 &&
            (!s.Foreign || s.Implementation == Body.Current && (flags & Offers.Scoped) != 0) &&
            (q.Goal != Goal.Units || q.Effect == q.Target);
    }

    static void Expect(bool value)
    {
        if (!value) throw new Exception("Receiver result mismatch");
    }

    static readonly Scope Good = new(new(All, 4, 0), Body.Current, true, true);
    static readonly Question Start = new(Good, Goal.One, 2, 2);

    static Question[] Check()
    {
        Expect(Domain.Length == 60);
        int count = 0, reuse = 0, unsafeHits = 0;
        var successes = new List<Question>();
        var failures = new List<Question>();
        Evidence slot = default;
        foreach (var body in Enum.GetValues<Body>())
        foreach (bool includeForeign in new[] { true, false })
        foreach (bool restart in new[] { true, false })
        for (int flags = 0; flags <= (int)All; flags++)
        for (int early = 0; early <= 1; early++)
        for (int ttl = 2; ttl <= 6; ttl++)
        {
            var scope = new Scope(new((Offers)flags, ttl, early), body, includeForeign, restart);
            bool? previous = null;
            foreach (var (goal, effect, target) in new[] {
                (Goal.AtMostOne, 2, 2), (Goal.One, 2, 2), (Goal.Units, 7, 7), (Goal.Units, 2, 7) })
            {
                var q = new Question(scope, goal, effect, target);
                var expected = Full(q);
                var actual = Read(q, ref slot, out bool changed);
                Expect(expected != null && actual == expected && Hand(q) == expected && changed == (previous == null));
                if (goal == Goal.One) (expected == true ? successes : failures).Add(q);
                if (!changed) reuse++;
                if (previous == true && !expected!.Value) unsafeHits++;
                previous = actual;
                count++;
            }
        }
        Console.WriteLine($"questions={count}, summaries reused={reuse}, mismatches=0, previous true -> false={unsafeHits}");
        var foreign = Good with { Implementation = Body.IdOnly };
        var unstable = Good with { Source = new(All ^ Offers.Durable, 4, 0) };
        foreach (var (name, a, b) in new[] {
            ("body", Start, Start with { Scope = foreign }),
            ("restart", Start with { Scope = unstable with { Restart = false } }, Start with { Scope = unstable }),
            ("foreign", Start with { Scope = foreign with { Foreign = false } }, Start with { Scope = foreign }),
            ("clock", Start, Start with { Scope = Good with { Source = new(All, 4, 1) } }),
            ("observation", Start with { Goal = Goal.AtMostOne, Scope = foreign }, Start with { Scope = foreign }),
            ("effect", Start with { Goal = Goal.Units }, Start with { Goal = Goal.Units, Effect = 7 }) })
        {
            slot = default;
            Expect(Read(a, ref slot, out _) == true && Full(a) == true);
            Expect(Read(b, ref slot, out var changed) == false && Full(b) == false && changed == (a.Scope != b.Scope));
            Console.WriteLine($"{name}: pass -> fail, recomputed={changed}");
        }
        foreach (var q in new[] { default, Start with { Goal = (Goal)33 },
            Start with { Scope = Good with { Implementation = (Body)33 } },
            Start with { Scope = Good with { Source = new(All, 4, 3) } } })
        {
            Expect(Read(Start, ref slot, out _) == true);
            Expect(Full(q) == null && Hand(q) == null && Read(q, ref slot, out _) == null);
            Expect(Read(Start, ref slot, out var rebuilt) == true && rebuilt);
        }
        Console.WriteLine("unknown=4, discarded and rebuilt=4");
        var others = failures.Where(x => x.Scope.Source.Offers.HasFlag(Offers.ApplyNew)).ToArray();
        var sample = successes.OrderByDescending(q => q == Start).Take(64)
            .Zip(Enumerable.Range(0, 64).Select(i => others[i * others.Length / 64]))
            .SelectMany(pair => new[] { pair.First, pair.Second }).ToArray();
        Expect(sample[0] == Start && sample.Select(q => q.Scope).Distinct().Count() == 128);
        Console.WriteLine($"one-write successes={successes.Count}, performance sample=64 pass + 64 fail, distinct scopes=128");
        return sample;
    }

    static void Main()
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        var original = Check();
        const int size = 128;
        long before = GC.GetAllocatedBytesForCurrentThread();
        var cache = new Evidence[size];
        Console.WriteLine($"slots={size}, array bytes={GC.GetAllocatedBytesForCurrentThread() - before}");
        Console.WriteLine("change,method,median us/batch,allocated B/batch");
        foreach (string change in new[] { "cold", "one-body", "all-goals", "all-bodies" })
        {
            var modified = original.ToArray();
            if (change == "one-body") modified[0] = Start with { Scope = Good with { Implementation = Body.IdOnly } };
            for (int i = 0; i < size; i++)
            {
                var q = original[i];
                var next = q.Scope.Implementation == Body.Current ? Body.IdOnly : Body.Current;
                if (change == "all-bodies") modified[i] = q with { Scope = q.Scope with { Implementation = next } };
                if (change == "all-goals") modified[i] = q with { Goal = Goal.Units, Target = 7 };
            }
            int expected = original.Count(q => Full(q) == true) + modified.Count(q => Full(q) == true);
            const int pairs = 64;
            int Run(int method)
            {
                int passes = 0;
                for (int j = 0; j < pairs * 2; j++)
                {
                    var inputs = j % 2 == 0 ? original : modified;
                    var table = method != 2 ? null : change == "cold" ? new Evidence[size] : cache;
                    for (int k = 0; k < size; k++)
                    {
                        var q = inputs[k];
                        var pass = method switch { 0 => Full(q), 1 => Hand(q), _ => Read(q, ref table![k], out _) };
                        if (pass == true) passes++;
                    }
                }
                return passes;
            }
            double[][] times = [new double[7], new double[7], new double[7]];
            long[][] memory = [new long[7], new long[7], new long[7]];
            for (int round = -1; round < 7; round++)
            for (int order = 0; order < 3; order++)
            {
                int method = (order + round + 3) % 3;
                before = GC.GetAllocatedBytesForCurrentThread();
                var start = Stopwatch.GetTimestamp();
                int result = Run(method);
                var us = Stopwatch.GetElapsedTime(start).TotalMicroseconds;
                var bytes = GC.GetAllocatedBytesForCurrentThread() - before;
                Expect(result == pairs * expected);
                if (round < 0) continue;
                times[method][round] = us / (2 * pairs);
                memory[method][round] = bytes / (2 * pairs);
            }
            string[] names = ["full", "hand", "summary"];
            for (int m = 0; m < 3; m++)
                Console.WriteLine($"{change},{names[m]},{times[m].Order().ElementAt(3):F3},{memory[m].Order().ElementAt(3)}");
        }
    }
}
