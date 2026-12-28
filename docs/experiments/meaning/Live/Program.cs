using System.Numerics;
using static Extra;

var show = new Rundown(end: 10, cue: 7, announce: false);
var requests = Opening | Talk | Song;
Console.WriteLine($"All three: {show.Explain(requests)}");
foreach (var plan in show.Options(requests, pinned: Song))
{
    var t = Ticket.TryCreate(show, plan)!;
    var rehearsed = Flow.Start(t).Sound().Picture().GoLive().Finish();
    Console.WriteLine($"{plan}: singer at {rehearsed.Start} min, finish at {rehearsed.Timeline.Final} min");
}
var promised = new Rundown(end: 10, cue: 7, announce: true);
Console.WriteLine("Keep the singer's original cue: " + string.Join(" / ", promised.Options(requests, Song)));

#if NEGATIVE
var source = Ticket.TryCreate(show, None)!;
_ = Flow.Start(source).Sound().GoLive();
_ = new Flow.Plan<Flow.P2, Flow.P1>(source);
_ = Flow.Start(source).Picture().Sound().GoLive().Finish(source);
#endif

CheckPlans();
CheckReviews();
if (args.Contains("--scale")) Scale.Run();
if (args is ["--export" or "--embed", var path]) Export.Write(path, args[0] == "--embed");

static void Require(bool ok, string why)
{
    if (!ok) throw new InvalidOperationException(why);
}

static void CheckPlans()
{
    int plans = 0, choices = 0, overruled = 0, missed = 0;
    for (int end = 8; end <= 11; end++)
    for (int cue = 5; cue <= 7; cue++)
    foreach (bool promise in new[] { false, true })
    {
        var rules = new Rundown(end, cue, promise);
        for (int w = 0; w < 8; w++)
        {
            var wanted = (Extra)w;
            bool expected = Oracle.Safe(end, cue, promise, w);
            var t = Ticket.TryCreate(rules, wanted);
            Require((rules.Explain(wanted) == 0) == expected && rules.Draft(wanted).Valid == expected &&
                (t != null) == expected, $"Merge {end}, {cue}, {promise}, {w}");
            var actual = rules.Apply(wanted, out var failure);
            if (actual != null && !expected) overruled++;
            if (!expected && w == 7 && new[] { 3,5,6 }.All(m => Oracle.Safe(end, cue, promise, m))) missed++;
            int start = 5 + BitOperations.PopCount((uint)(w & 3));
            int finish = 8 + BitOperations.PopCount((uint)w);
            // Apply commits one tentative extension at a time in rundown order.
            // The first failed edit can hit the end before a later edit would hit the cue.
            Violation? first = null;
            int elapsed = 5, total = 8;
            for (int part = 1; part <= 4 && first == null; part <<= 1)
            {
                if ((w & part) == 0) continue;
                if (part != 4) elapsed++;
                total++;
                if (elapsed > cue) first = new Violation(1, elapsed);
                else if (total > end) first = new Violation(2, total);
            }
            Require((actual != null) == (start <= cue && finish <= end) && failure == first &&
                (actual == null || actual.Final == finish), $"Bad timeline {end}/{cue}/{w}");
            if (t != null)
            {
                Require(t.Start == start && t.Timeline.Final == finish, "Bad schedule");
                for (int i = 0; i < 3; i++)
                {
                    int old = Rundown.Minutes(wanted, (Extra)(1 << i));
                    int room = i == 2 ? end - finish : Math.Min(cue - start, end - finish);
                    Require(t.Timeline.AllowedAt(i).Max == old + room, "Bad edit window");
                }
            }
            plans++;
            for (int p = 0; p <= w; p++)
            {
                if ((p & ~w) != 0) continue;
                var pinned = (Extra)p;
                int answers = Oracle.Best(end, cue, promise, w, p);
                int found = 0;
                foreach (var pick in rules.Options(wanted, pinned))
                {
                    int bit = 1 << (int)pick;
                    Require((found & bit) == 0, "Duplicate plan");
                    found |= bit;
                }
                Require(found == answers, $"Options {end}, {cue}, {promise}, {w}, {p}");
                var permit = rules.Permit(wanted, pinned);
                Require((permit == null) == (answers == 0), "Conflict in pinned edits");
                if (permit is { } area)
                {
                    int free = (int)area.Free;
                    Require((answers & (1 << (p | free))) != 0 &&
                        area.Count == (ulong)BitOperations.PopCount((uint)answers), "Wrong permission set");
                    int common = 7, union = 0;
                    for (int m = 0; m < 8; m++)
                        if ((answers & (1 << m)) != 0) { common &= m; union |= m; }
                    Require((int)area.Common == (common & ~p) && (int)area.Union == (union & ~p),
                        "Permissions confused intersection with union");
                    for (int sub = free; ; sub = (sub - 1) & free)
                    {
                        Require(Oracle.Safe(end, cue, promise, p | sub), "Unsafe partial grant");
                        if (sub == 0) break;
                    }
                }
                choices++;
            }
        }
    }
    Console.WriteLine($"{plans} merges, {choices} repair + permission queries match replay. " +
        $"Timeline alone misses {overruled}, pair checks miss {missed}.");
}

static void CheckReviews()
{
    var rules = new Rundown(11, 7, false);
    Ticket Get(int i) => Ticket.TryCreate(rules, (Extra)i)!;
    int tests = 0;
    for (int a = -1; a < 8; a++)
    for (int b = -1; b < 8; b++)
    for (int i = 0; i < 8; i++)
    {
        Review checkedBy = default;
        if (a >= 0) checkedBy = checkedBy.Sound(Get(a));
        if (b >= 0) checkedBy = checkedBy.Picture(Get(b));
        var current = Get(i);
        bool sound = a >= 0 && (i & 4) == (a & 4) &&
            BitOperations.PopCount((uint)(i & 3)) == BitOperations.PopCount((uint)(a & 3));
        bool picture = b >= 0 && (i & 1) == (b & 1);
        int next = sound && picture ? 4 : (sound ? 0 : 1) | (picture ? 0 : 2);
        Require(checkedBy.Next(current) == next &&
            ReferenceEquals(checkedBy.Rehearse(current), next == 4 ? current : null), "Stale approval");
        tests++;
    }
    try { _ = rules.Permit((Extra)8, None); throw new Exception("Unknown extension accepted"); }
    catch (ArgumentOutOfRangeException) { }
    var first = Get(1);
    var later = Get(2);
    var oldChecks = new Review().Sound(first).Picture(first);
    Require(oldChecks.Retained(later) == 1 && oldChecks.Rehearse(later) == null, "Changed cut");
    Require(oldChecks.Retained(Get(5)) == 2, "Changed song length");
    Require(ReferenceEquals(Flow.Start(first).Picture().Sound().GoLive().Finish(), first), "Lost ticket");
    Require(Flow.Next(7) == 0, "Unexpected live action");
    foreach (int invalid in new[] { -1, 4, 5, 6, 8 })
    {
        try { _ = Flow.Next(invalid); throw new Exception("Invalid state accepted"); }
        catch (ArgumentOutOfRangeException) { }
    }
    var ten = new Rundown(10, 7, false);
    var withSong = Ticket.TryCreate(ten, Opening | Song)!;
    var swap = Exchange.Find(withSong, Song).Single();
    Require(swap == new Exchange((int)(Talk | Song), 1, true), "Missed atomic exchange");
    Require(Exchange.Find(withSong, Opening | Song).Count() == 0, "Lost pin");
    Require(Exchange.Find(withSong, Opening).Single() ==
        new Exchange((int)(Opening | Talk), 2, false), "Picture can survive a sequential edit");
    Console.WriteLine($"{tests} receipt combinations agree. Opening -> Talk keeps Sound only, atomically.");
}
