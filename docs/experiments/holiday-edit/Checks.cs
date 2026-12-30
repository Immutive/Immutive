using Quartz.Impl.Calendar;
using Move = (System.DateOnly From, System.DateOnly To);

internal static class Checks
{
    static readonly DateOnly A = new(2024, 2, 28), B = A.AddDays(1), C = A.AddDays(2);
    static readonly DateOnly Min = DateOnly.MinValue, Max = DateOnly.MaxValue;
    static readonly TimeZoneInfo East = TimeZoneInfo.CreateCustomTimeZone("east", TimeSpan.FromHours(9), "east", "east");
    static readonly DateTimeOffset Start = new(2024, 2, 27, 15, 0, 0, TimeSpan.Zero); // A, midnight in East

    static void Check(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    static void Shape(Type type, string name)
    {
        var property = type.GetProperty(name);
        Check(type.IsClass && type.IsSealed && type.IsPublic && type.Namespace == "Quartz.Impl.Calendar",
            $"expected public sealed class Quartz.Impl.Calendar.{type.Name}");
        Check(property?.PropertyType == typeof(IReadOnlySet<DateOnly>)
            && property.GetMethod is { IsPublic: true, IsStatic: false }
            && property.SetMethod?.IsPublic != true, $"expected get-only IReadOnlySet<DateOnly> {name}");
    }

    static HolidayCalendar Calendar(params DateOnly[] days)
    {
        var cal = new HolidayCalendar { TimeZone = East };
        foreach (var day in days) cal.AddExcludedDay(day);
        return cal;
    }

    static void View(IReadOnlySet<DateOnly> view, params DateOnly[] dates)
    {
        var expected = dates.Order().ToArray();
        Check(view.Count == dates.Length && view.SequenceEqual(expected),
            $"expected [{string.Join(",", expected)}], got [{string.Join(",", view)}]");
        Check(expected.All(view.Contains) && view.SetEquals(expected), "contains or equality");
    }

    static void Relations(IReadOnlySet<DateOnly> view)
    {
        View(view, A, B);
        DateOnly[][] inputs = [[], [B, B], [B, A, B], [C], [A, C], [A, B, C]];
        var reference = new HashSet<DateOnly> { A, B };
        foreach (var other in inputs)
        {
            Check(view.IsSubsetOf(other) == reference.IsSubsetOf(other)
                && view.IsProperSubsetOf(other) == reference.IsProperSubsetOf(other)
                && view.IsSupersetOf(other) == reference.IsSupersetOf(other)
                && view.IsProperSupersetOf(other) == reference.IsProperSupersetOf(other)
                && view.Overlaps(other) == reference.Overlaps(other)
                && view.SetEquals(other) == reference.SetEquals(other), $"relation to [{string.Join(",", other)}]");
        }
    }

    public static int Run()
    {
        int failures = 0;
        void Test(string label, Action action)
        {
            try { action(); Console.WriteLine($"PASS {label}"); }
            catch (Exception e)
            {
                failures++;
                Console.WriteLine($"FAIL {label} {e.GetType().Name} {e.Message.ReplaceLineEndings(" ")}");
            }
        }

        Test("S0.shape", () => Shape(typeof(HolidayCalendar), "DaysExcluded"));
        Test("S0.live", () =>
        {
            var c = Calendar();
            var view = c.DaysExcluded;
            View(view);
            Check(c.AddExcludedDay(B) && !c.AddExcludedDay(B) && c.AddExcludedDay(A), "add");
            Check(c.IsDayExcluded(A) && !c.IsDayExcluded(A.AddYears(1)) && !view.Contains(C), "date precision");
            Relations(view);
            Check(c.RemoveExcludedDay(A) && !c.RemoveExcludedDay(A) && !c.IsDayExcluded(A), "remove");
            c.AddExcludedDay(Max);
            c.AddExcludedDay(Min);
            View(view, Min, B, Max);
        });
        Test("S0.clone-equality", () =>
        {
            var c = Calendar(B, A);
            c.Description = "source";
            c.CalendarBase = Calendar(C);
            var copy = (HolidayCalendar)c.Clone();
            var peer = Calendar(A, B);
            peer.CalendarBase = Calendar(C);
            Check(copy.Description == "source" && c.Equals(copy) && peer.Equals((object)c)
                && c.GetHashCode() == peer.GetHashCode(), "equal content");
            peer.TimeZone = TimeZoneInfo.Utc;
            Check(!peer.Equals(c), "zone ignored");
            ((HolidayCalendar)copy.CalendarBase!).RemoveExcludedDay(C);
            Check(!c.Equals(copy) && !c.IsTimeIncluded(Start.AddDays(2)), "base alias or ignored");
            copy.CalendarBase = Calendar(C);
            copy.RemoveExcludedDay(A);
            copy.AddExcludedDay(C);
            Check(!copy.Equals(c) && !c.Equals((object)copy), "same count, different dates");
            View(c.DaysExcluded, A, B);
            c.RemoveExcludedDay(B);
            View(copy.DaysExcluded, B, C);
        });
        Test("S0.schedule", () =>
        {
            var c = Calendar(A, C);
            c.CalendarBase = Calendar(B);
            var before = Start.AddTicks(-1);
            Check(c.IsTimeIncluded(before) && c.GetNextIncludedTimeUtc(before) == before, "included instant");
            Check(!c.IsTimeIncluded(Start) && !c.IsTimeIncluded(Start.AddDays(1).AddHours(3))
                && !c.IsDayExcluded(B) && c.IsTimeIncluded(Start.AddDays(3)), "local date or base");
            Check(c.GetNextIncludedTimeUtc(Start.AddHours(12)) == Start.AddDays(3), "walk across base");
        });

#if S1
        void Suite(string label, Edit edit, DateOnly? cutoff = null)
        {
            Test(label + ".null", () => Null("moves", () => edit(Calendar(A), null!)));
            Test(label + ".schedule", () =>
            {
                var c = Calendar(A, B);
                c.CalendarBase = Calendar(A);
                var copy = (HolidayCalendar)c.Clone();
                var view = c.DaysExcluded;
                Check(edit(c, [(B, C), (A, B)]), "chain rejected");
                View(view, B, C);
                View(copy.DaysExcluded, A, B);
                Check(!c.IsDayExcluded(A) && !c.IsTimeIncluded(Start)
                    && c.GetNextIncludedTimeUtc(Start) == Start.AddDays(3), "base and edited dates");
                c.CalendarBase = null;
                Check(c.IsTimeIncluded(Start) && !c.IsTimeIncluded(Start.AddDays(2))
                    && c.Equals(Calendar(B, C)), "edited membership or equality");
            });
            Test(label + ".repeat", () =>
            {
                var c = Calendar(A, B);
                var ok = edit(c, [(A, B), (B, C), (A, B)]);
#if S3
                Check(ok, "identical pair must coalesce");
                View(c.DaysExcluded, B, C);
#else
                Check(!ok, "identical pair must fail");
                View(c.DaysExcluded, A, B);
#endif
            });
            Test(label + ".limits", () =>
            {
                var c = Calendar(Min);
                Check(edit(c, [(Min, Max)]) == (cutoff is null), "minimum source");
                View(c.DaysExcluded, cutoff is null ? Max : Min);
                c = Calendar(Max);
                Check(edit(c, [(Max, Min)]) == (cutoff is null), "minimum target");
                View(c.DaysExcluded, cutoff is null ? Min : Max);
            });
            foreach (var fault in new[] { "ok", "open", "current", "next", "dispose", "invalid", "invalid-next" })
                Test(label + ".stream-" + fault, () => Stream(edit, fault));
            Test(label + ".exhaustive", () => Exhaustive(edit, cutoff));
        }
        Suite("S1", (c, moves) => c.TryReschedule(moves));
#endif
#if S2
        Test("S2.shape", () => Shape(typeof(HolidayRevision), "Days"));
        Test("S2.snapshot", Snapshot);
        Guarded("S2", (c, r, moves) => c.TryReschedule(r, moves));
        void Guarded(string label, Guard edit, DateOnly? cutoff = null)
        {
            Suite(label, (c, m) => edit(c, c.CaptureRevision(), m), cutoff);
            Test(label + ".precedence", () =>
            {
                var c = Calendar(A);
                Null("expected", () => edit(c, null!, null!));
                Null("expected", () => edit(c, null!, [(A, B)]));
                Null("moves", () => edit(c, Calendar(B).CaptureRevision(), null!));
                View(c.DaysExcluded, A);
            });
            Test(label + ".stale", () =>
            {
                var c = Calendar(A);
                var r = Calendar(A).CaptureRevision();
                c.TimeZone = TimeZoneInfo.Utc;
                c.CalendarBase = Calendar(C);
                Check(edit(c, r, [(A, B)]), "equivalent foreign revision");
                bool opened = false;
                var input = new Probe([(B, A)], _ => opened = true);
                Check(!edit(c, r, input) && !opened, "stale read or accepted");
                View(c.DaysExcluded, B);
                c.RemoveExcludedDay(B);
                c.AddExcludedDay(A);
                Check(edit(c, r, [(A, C)]), "restored content");
                View(c.DaysExcluded, C);
                View(r.Days, A);
            });
        }
#endif
#if S3
        Guarded("S3", (c, r, moves) => c.TryReschedule(r, moves, Min), Min);
        Test("S3.lock", () =>
        {
            var c = Calendar(A, B);
            var r = c.CaptureRevision();
            Check(!c.TryReschedule(r, [(B, C), (A, A)], A), "locked self in batch");
            Check(!c.TryReschedule(r, [(A, C)], B), "earlier source");
            Check(!c.TryReschedule(r, [(B, Min)], A), "earlier target");
            Check(c.TryReschedule(r, [], Max), "empty under full lock");
            Check(c.TryReschedule(r, [(B, C), (B, C)], A), "first unlocked day");
            View(c.DaysExcluded, A, C);
        });
        Test("S3.lock-stream", () => Stream((c, m) => c.TryReschedule(c.CaptureRevision(), m, A), "next"));
        Test("S3.lock-exhaustive", () => Exhaustive((c, m) => c.TryReschedule(c.CaptureRevision(), m, A), A));
#endif
        return failures;
    }

#if S1
    delegate bool Edit(HolidayCalendar cal, IEnumerable<Move> moves);

    static void Null(string name, Action call)
    {
        try { call(); }
        catch (ArgumentNullException ex) when (ex.ParamName == name) { return; }
        throw new Exception("expected ArgumentNullException for " + name);
    }

    sealed class Probe(Move[] pairs, Action<string> observe) : IEnumerable<Move>, IEnumerator<Move>
    {
        int index = -1;
        public IEnumerator<Move> GetEnumerator() { observe("open"); return this; }
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
        public Move Current { get { observe("current"); return pairs[index]; } }
        object System.Collections.IEnumerator.Current => Current;
        public bool MoveNext() { observe(index < 0 ? "first" : "next"); return ++index < pairs.Length; }
        public void Reset() => throw new NotSupportedException();
        public void Dispose() => observe("dispose");
    }

    static void Stream(Edit edit, string fault)
    {
        var c = Calendar(A, B);
        var view = c.DaysExcluded;
        bool invalid = fault.StartsWith("invalid", StringComparison.Ordinal);
        var marker = new InvalidOperationException("stream fault");
        int opens = 0, next = 0, disposals = 0;
        var input = new Probe(invalid ? [(C, A), (B, C)] : [(A, C), (B, B)], phase =>
        {
            View(view, A, B);
            View(c.DaysExcluded, A, B);
            Check(c.IsDayExcluded(A) && !c.IsDayExcluded(C), $"published at {phase}");
            if (phase == "open") opens++;
            if (phase == "next") next++;
            if (phase == "dispose") disposals++;
            if (phase == fault || (fault == "invalid-next" && phase == "next")) throw marker;
        });
        try
        {
            var result = edit(c, input);
            Check(fault is "ok" or "invalid", "exception lost");
            Check(result == !invalid && next == 2, $"returned {result}, MoveNext after first {next}");
        }
        catch (Exception e) when (ReferenceEquals(e, marker)) { }
        Check(opens == 1 && disposals == (fault == "open" ? 0 : 1), $"opens {opens}, disposals {disposals}");
        View(view, fault == "ok" ? C : A, B);
        View(c.DaysExcluded, fault == "ok" ? C : A, B);
    }

    // Model each original day as one occupant, moving or stationary. Final slots must be distinct.
    static void Exhaustive(Edit edit, DateOnly? cutoff)
    {
        DateOnly[] days = [A, B, C];
        var pairs = (from x in days from y in days select (From: x, To: y)).ToArray();
        IEnumerable<Move[]> Cases(Move[] prefix)
        {
            yield return prefix;
            if (prefix.Length == 3) yield break;
            foreach (var p in pairs)
                foreach (var batch in Cases([.. prefix, p])) yield return batch;
        }

        for (int mask = 0; mask < 8; mask++)
        {
            var before = days.Where((_, i) => (mask & (1 << i)) != 0).ToArray();
            foreach (var moves in Cases([]))
            {
#if S3
                var requests = moves.Distinct().ToArray();
#else
                var requests = moves;
#endif
                var after = before.SelectMany(d => requests.Where(m => m.From == d)
                    .Select(m => m.To).DefaultIfEmpty(d)).ToArray();
                bool valid = requests.All(m => before.Contains(m.From)
                    && (cutoff is null || (m.From > cutoff && m.To > cutoff)))
                    && after.Length == before.Length && after.Distinct().Count() == after.Length;
                var expected = valid ? after : before;
                try
                {
                    var c = Calendar(before);
                    var view = c.DaysExcluded;
                    Check(edit(c, moves.ToArray()) == valid, $"expected {valid}");
                    View(view, expected);
                    View(c.DaysExcluded, expected);
                    Check(days.All(d => c.IsDayExcluded(d) == expected.Contains(d)), "membership");
                    Check(c.AddExcludedDay(Max) && edit(c, [(Max, Max.AddDays(-1))]), "follow-up");
                    View(view, [.. expected, Max.AddDays(-1)]);
                }
                catch (Exception ex)
                {
                    throw new Exception($"before [{string.Join(",", before)}] moves [{string.Join(",", moves)}] {ex.Message}");
                }
            }
        }
    }
#endif

#if S2
    delegate bool Guard(HolidayCalendar cal, HolidayRevision revision, IEnumerable<Move> moves);

    static void Snapshot()
    {
        var c = Calendar(B, A);
        c.CalendarBase = Calendar(C);
        c.Description = "ignored";
        c.TimeZone = TimeZoneInfo.Utc;
        var r = c.CaptureRevision();
        var view = r.Days;
        var hash = r.GetHashCode();
        IEquatable<HolidayRevision> typed = r;
        var peer = Calendar(A, B).CaptureRevision();
        Check(typeof(HolidayRevision).IsSealed && typed.Equals(peer) && peer.Equals((object)r)
            && peer.GetHashCode() == hash && !typed.Equals(null) && !r.Equals((object)c), "revision identity");
        Check(c.TryReschedule(r, [(A, C)]), "edit");
        Check(!typed.Equals(c.CaptureRevision()), "same count, different content");
        c.RemoveExcludedDay(B);
        c.AddExcludedDay(Max);
        Relations(view);
        if (view is ISet<DateOnly> set)
        {
            try { set.Add(C); } catch (NotSupportedException) { }
            Relations(view);
        }
        if (view is ICollection<DateOnly> writable)
        {
            try { writable.Add(C); } catch (NotSupportedException) { }
            try { writable.Remove(A); } catch (NotSupportedException) { }
            try { writable.Clear(); } catch (NotSupportedException) { }
        }
        Relations(view);
        Relations(r.Days);
        Check(r.GetHashCode() == hash && typed.Equals(peer), "unstable revision");
        View(c.DaysExcluded, C, Max);
    }
#endif
}
