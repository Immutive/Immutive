using System.Runtime.CompilerServices;
using ConfigurationEditor;

namespace HistoryStudy;

internal static class Acceptance
{
    internal static void Check(bool ok, [CallerArgumentExpression(nameof(ok))] string? message = null)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    private static Settings Capacity(Settings state, int value) =>
        Settings.Accept(state.Edit() with { Pool = new(2, value) })!;

    internal static void Run()
    {
        foreach (var policy in Enum.GetValues<Mode>()) Branch(policy);
        foreach (int gap in new[] { 2, 8, 20, 21, 22 })
        {
            var trace = new Trace(Source.Import, 32, gap, gap + 1);
            var plain = Replay.Run(trace, Mode.Off);
            var at = Replay.Run(trace, Enum.Parse<Mode>($"Last{gap}"));
            Check(at.Hits == 1);
            Check(Inspect(at.Book).Roots == Inspect(plain.Book).Roots - (gap <= 20 ? 1 : 0));
            if (gap > 2) Check(Replay.Run(trace, Mode.Last2).Hits == 0);
        }
        foreach (var input in Trace.All().Append(Trace.FollowUp().First()).Concat(Trace.Prefixes()))
        {
            foreach (var mode in Enum.GetValues<Mode>())
            {
                var session = Replay.Run(input, mode);
                Compare(Replay.Run(input, Mode.Off).Book, session.Book);
                if (input.Source == Source.Same) Check(Inspect(session.Book).Roots == 2 && session.Hits == 0);
                if (mode == Mode.Fresh && input.Source is not (Source.Import or Source.Mixed)) Check(session.Hits == 0);
                if (input.Source == Source.Mixed && input.Count == 128 && mode == Mode.Session)
                    Check(session.Hits == 128 - 2 * 28);
                if (input.Gap > 0 && mode == Mode.Session && input.Source != Source.Same)
                    Check(session.Hits == Math.Max(0, input.Count - input.Gap));
            }
        }
        var edits = Inspect(Replay.Run(new(Source.Edit, 32, 2, 64), Mode.Off).Book);
        var imports = Inspect(Replay.Run(new(Source.Import, 32, 2, 64), Mode.Off).Book);
        Check(edits == (21, 32, 32) && imports == (21, 672, 672));
        Check(Inspect(Replay.Run(new(Source.Rename, 32, 2, 64), Mode.Off).Book) == (21, 52, 52));
        Check(!RestoredByIdentity(Mode.Off));
        Check(RestoredByIdentity(Mode.Session));
        Check(RestoredByIdentity(Mode.Last2));
        CheckArraySharing();
        Lifetime();
        Console.WriteLine("PASS history boundaries, saved values, identity, undo/redo, branch, isolation and release");
    }

    private static void Branch(Mode policy)
    {
        var session = new Replay(policy);
        var b = session.Book;
        var original = b.Current;
        var changed = Capacity(original, 11);
        Check(session.Save(changed, false) && b.PlanRuns == 1);
        b.Move(-1);
        Check(b.CanRedo && !session.Save(Documents.Import(Documents.Export(original)), true));
        Check(!session.Save(Documents.Import("{}"u8.ToArray()), true));
        Check(!session.Save(Settings.Accept(original.Edit() with { Pool = new(1, 4) }), false));
        Check(b.CanRedo && b.Current == original);
        b.Move(1);
        Check(b.Current == changed);
        b.Move(-1);
        var renamed = Settings.Accept(original.Edit() with
        {
            Queues = [original.Queues[0] with { Name = "キュー" }, original.Queues[1]]
        })!;
        Check(session.Save(renamed, false) && !b.CanRedo && b.PlanRuns == 1);
        var moved = Settings.Accept(renamed.Edit() with { Queues = [renamed.Queues[1], renamed.Queues[0]] })!;
        Check(session.Save(moved, false) && b.Current.Queues[0].Id == 2 && b.PlanRuns == 2);
        Check(b.DispatchOrder.SequenceEqual(new[] { 2, 2, 2, 1, 1, 1, 1, 1 }));
        b.Move(-1);
        Check(b.Current == renamed && b.PlanRuns == 3 && b.CanRedo);
        Check(session.Save(changed, false) && !b.CanRedo);
    }

    // Read the actual retained entries through the same navigation as the app.
    // Only run after measurements; navigation itself can change PlanRuns.
    private static IEnumerable<Settings> Entries(Revisions book)
    {
        while (book.CanUndo) book.Move(-1);
        yield return book.Current;
        while (book.CanRedo)
        {
            book.Move(1);
            yield return book.Current;
        }
    }

    internal static (int Roots, int Rows, int Names) Inspect(Revisions book)
    {
        var entries = Entries(book).ToArray();
        var rows = entries.SelectMany(s => s.Queues).ToArray();
        var identity = ReferenceEqualityComparer.Instance;
        return (entries.Distinct(identity).Count(), rows.Distinct(identity).Count(),
                rows.Select(x => x.Name).Distinct(identity).Count());
    }

    private static void Compare(Revisions a, Revisions b)
    {
        Check(a.PlanRuns == b.PlanRuns && a.DispatchOrder.SequenceEqual(b.DispatchOrder));
        var left = Entries(a).ToArray();
        var right = Entries(b).ToArray();
        Check(left.Length == right.Length && left.Length <= 21);
        for (int i = 0; i < left.Length; i++)
        {
            var x = left[i];
            var y = right[i];
            Check((x.Pool.Minimum, x.Pool.Capacity, x.Pool.Allocated) ==
                  (y.Pool.Minimum, y.Pool.Capacity, y.Pool.Allocated));
            Check(x.Queues.Select(q => (q.Id, q.Name, q.Slots))
                .SequenceEqual(y.Queues.Select(q => (q.Id, q.Name, q.Slots))));
            Check(Documents.Export(x).SequenceEqual(Documents.Export(y)));
        }
    }

    // The import guard in Workspace uses reference identity. A value that
    // returns to its old state is not evidence of an unchanged revision.
    private static bool RestoredByIdentity(Mode mode)
    {
        var run = new Replay(mode);
        var a = Capacity(run.Book.Current, 11);
        Check(run.Save(a, false));
        Check(run.Save(Capacity(a, 12), false));
        Check(run.Save(Capacity(a, 11), false));
        return ReferenceEquals(a, run.Book.Current);
    }

    private static void CheckArraySharing()
    {
        var state = Documents.Import(new Trace(Source.Edit, 32, 2, 2).Files[0])!;
        var draft = state.Edit();
        Check(draft.Queues != state.Edit().Queues);
        var edit = Draft.StructureSchema.BeginEdit(draft);
        edit.EnableHistory(40);
        for (int i = 2; i <= 3; i++)
        {
            edit.Fields.Pool.Minimum.Set(i);
            Check(edit.CommitAsync((next, _) =>
            {
                Check(next.Queues == draft.Queues);
                return Task.FromResult<Draft?>(next);
            }).GetAwaiter().GetResult());
        }
        // Validate the x64 estimates used by the admission heuristic.
        Check(Allocated(() => new QueueRule(1, "q", 1)) == 32);
        Check(Allocated(() => new string('x', 40)) == 104);
        Check(Allocated(() => new QueueRule[32]) == 280);
        Check(Cache.RowBytes(state) == 4352);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long Allocated(Func<object> build)
    {
        GC.KeepAlive(build());
        long start = GC.GetAllocatedBytesForCurrentThread();
        object value = build();
        long count = GC.GetAllocatedBytesForCurrentThread() - start;
        GC.KeepAlive(value);
        return count;
    }

    private static void Lifetime()
    {
        var state = Pin();
        Collect();
        Check(state.Old.IsAlive);
        state.Session.Drop();
        Collect();
        Check(!state.Old.IsAlive);
        GC.KeepAlive(state.Session);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (Replay Session, WeakReference Old) Pin()
    {
        var session = new Replay(Mode.Session);
        var other = new Replay(Mode.Session);
        var a = Capacity(session.Book.Current, 11);
        session.Save(a, false);
        other.Save(Capacity(other.Book.Current, 11), false);
        Check(!ReferenceEquals(a, other.Book.Current));
        session.Save(Capacity(a, 12), false);
        session.Save(Capacity(a, 11), false);
        Check(ReferenceEquals(a, session.Book.Current)); // A -> B -> A, not a revision token
        for (int i = 13; i <= 35; i++) session.Save(Capacity(a, i), false);
        return (session, new(a));
    }

    internal static void Collect()
    {
        for (int i = 0; i < 3; i++)
        {
            GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
        }
    }
}
