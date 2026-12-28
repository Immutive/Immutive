using System.Diagnostics;
using static Verdict;
using static Disclosure;

// Every entry counts, even repeated values. The base is compared by value, not version.
var room = new Room(4, 4);
var red = room.Edit(red: 1);
var blue = room.Edit(blue: 1);
var exact = room.Edit(red: 1, show: Remaining);
Show("Same counter, both fit", room, [red, room.Edit(red: 1)], Safe);
Show("Different counters, both don't fit", room, [room.Edit(red: 2), blue], Conflict);
Show("Remaining seats would change", room, [exact, blue], Conflict);
Show("Every pair fits but the triple fails", room, [red, blue, room.Edit(blue: 1)], Conflict);
Show("Final counts fit but one prefix fails", room,
    [room.Edit(red: 2), blue, room.Edit(red: -1)], Conflict);
Show("Opposite peers still change a reply", room, [exact, blue, room.Edit(blue: -1)], Conflict);
Show("No silent rebase", room, [new Room(3, 4).Edit(red: 1)], DifferentBase);

var near = new Room(0, 8);
var add = near.Edit(red: 1);
var hidden = near.Edit(red: -1, blue: 3, show: YesNo);
Show("Reason changes from Red to Full", near, [near.Edit(red: -1, blue: 3), add], Conflict);
Require(near.Merge([hidden, add], Proof.Bounds).Verdict == Unknown);
Require(near.Merge([hidden, add], Proof.PairSums).Verdict == Safe);
Show("Only No was promised", near, [hidden, add], Safe);
Attempt[] gap = [near.Edit(red: -1, blue: 2, show: YesNo), near.Edit(red: 2)];
Require(near.Merge(gap, Proof.PairSums).Verdict == Unknown);
Show("Jump over the only feasible point", near, gap, Safe);
Show("Reach the feasible point", near, [gap[0], add], Conflict);
Show("Large rejected requests", near,
    [near.Edit(int.MinValue, int.MaxValue), near.Edit(int.MaxValue, int.MaxValue)], Safe);
CheckBatches();
Measure();

static void Show(string name, Room room, Attempt[] edits, Verdict expected)
{
    var merged = room.Merge(edits);
    Require(merged.Verdict == expected);
    if (expected != Safe) Require(merged.After == room);
    Require(Replay(room, edits) == expected && Replay(room, edits, subsets: true) == expected);
    Console.WriteLine($"{name,-42} {merged.Verdict,-13} ({merged.After.Red}, {merged.After.Blue})");
}

// The reference replays every order, checking each observed reply once per transition.
// In subset mode only accepted requests change state. Every denial still has to match
// at every reachable subset, but contributes neither a bit nor a recursive call.
static Verdict Replay(Room room, ReadOnlySpan<Attempt> edits, bool subsets = false)
{
    int bits = 0;
    foreach (var e in edits)
    {
        if (e.Origin != room || e.Reply.Code == Code.Unset) return DifferentBase;
        if (!subsets || e.Reply.Applied) bits++;
    }
    if (bits > 10) throw new ArgumentOutOfRangeException(nameof(edits));
    Span<bool> seen = stackalloc bool[subsets ? 1 << bits : 0];
    seen.Clear();
    return Visit(room.Red, room.Blue, edits, 0, seen) ? Safe : Conflict;

    static bool Visit(int red, int blue, ReadOnlySpan<Attempt> edits, int used, Span<bool> seen)
    {
        if (!seen.IsEmpty)
        {
            if (seen[used]) return true;
            seen[used] = true;
        }
        int bit = 0;
        foreach (ref readonly var e in edits)
        {
            int flag = seen.IsEmpty || e.Reply.Applied ? 1 << bit++ : 0;
            if ((used & flag) != 0) continue;
            long r = (long)red + e.Red, b = (long)blue + e.Blue;
            var reply = Room.Decide(r, b, e.Show);
            if (reply != e.Reply) return false;
            if (flag == 0) continue;
            int nextRed = reply.Applied ? (int)r : red;
            int nextBlue = reply.Applied ? (int)b : blue;
            if (!Visit(nextRed, nextBlue, edits, used | flag, seen)) return false;
        }
        return true;
    }
}

static void CheckBatches()
{
    var random = new Random(1781);
    int valid = 0, undecided = 0, recovered = 0, saved = 0, missedByPairs = 0;
    for (int i = 0; i < 30_000; i++)
    {
        int a = random.Next(11);
        var room = new Room(a, random.Next(11 - a));
        var edits = new Attempt[random.Next(2, 6)];
        for (int j = 0; j < edits.Length; j++)
            edits[j] = room.Edit(random.Next(-3, 4), random.Next(-3, 4), (Disclosure)random.Next(3));

        var expected = Replay(room, edits);
        Require(expected == Replay(room, edits, subsets: true));
        bool ok = expected == Safe;
        var plain = room.Merge(edits, Proof.Bounds);
        var cuts = room.Merge(edits, Proof.PairSums);
        var result = room.Merge(edits);
        Require(result.Verdict == expected);
        if (plain.Verdict != Unknown) Require(plain == result && cuts == result);
        else
        {
            undecided++;
            if (cuts.Verdict != Unknown) { Require(cuts == result); recovered++; }
            else if (ok) saved++;
        }
        if (result.Verdict == Safe)
        {
            valid++;
            Require(ok && result.After.Red == a + edits.Where(e => e.Reply.Applied).Sum(e => e.Red)
                && result.After.Blue == room.Blue + edits.Where(e => e.Reply.Applied).Sum(e => e.Blue));
        }
        else Require(result.After == room);
        if (!ok && PairsFit(room, edits)) missedByPairs++;
    }
    Console.WriteLine($"Replay n=2..5: 30,000 batches, {valid} safe, pairwise misses={missedByPairs}");
    Console.WriteLine($"Bounds unknown={undecided} (exact runs bitset on all of these). " +
        $"Pair sums alone recover {recovered}, still unknown={undecided - recovered} ({saved} safe)");
}

static bool PairsFit(Room room, Attempt[] edits)
{
    for (int i = 0; i < edits.Length; i++)
        for (int j = 0; j < i; j++)
            if (Replay(room, [edits[i], edits[j]]) != Safe) return false;
    return true;
}

static void Require(bool ok)
{
    if (!ok) throw new InvalidOperationException("Merge disagrees with reference or test case.");
}

// Compare verdicts on already observed replies. Exact also constructs the merged room.
static void Measure()
{
    var room = new Room(4, 4);
    var moves = Enumerable.Range(0, 7).Select(i => i % 2 == 0 ?
        room.Edit(1, -1) : room.Edit(-1, 1)).ToArray();
    var near = new Room(0, 8);
    var gap = Enumerable.Repeat(near.Edit(-1, 2, YesNo), 6).Append(near.Edit(2)).ToArray();
    var early = Enumerable.Repeat(room.Edit(blue: 1), 6).Prepend(room.Edit(red: 2)).ToArray();
    foreach (var (name, origin, batch, expected) in new[] {
        ("moves", room, moves, Safe), ("gap", near, gap, Safe), ("early", room, early, Conflict) })
    {
        Time($"{name} / permutation replay", expected == Safe ? 100 : 100_000,
            () => Replay(origin, batch) == expected);
        Time($"{name} / accepted subsets", name == "moves" ? 1_000 : 100_000,
            () => Replay(origin, batch, subsets: true) == expected);
        Time($"{name} / exact", 100_000, () => origin.Merge(batch).Verdict == expected);
    }

    static void Time(string name, int count, Func<bool> run)
    {
        for (int i = 0; i < count / 2; i++) Require(run());
        var times = new double[5];
        long bytes = 0;
        for (int trial = 0; trial < times.Length; trial++)
        {
            long initial = GC.GetAllocatedBytesForCurrentThread();
            long start = Stopwatch.GetTimestamp();
            for (int i = 0; i < count; i++) Require(run());
            times[trial] = Stopwatch.GetElapsedTime(start).TotalNanoseconds / count;
            bytes += GC.GetAllocatedBytesForCurrentThread() - initial;
        }
        Array.Sort(times);
        Console.WriteLine($"n=7 {name,-28} {times[2],9:N1} ns/batch, {bytes / (double)(count * times.Length):N1} B/batch");
    }
}
