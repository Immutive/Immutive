using System.Diagnostics;
using static Studio.Command;
using static Verdict;
using Command = Studio.Command;

var start = new State(2, 3, 3, 4, 5);
var combined = Studio.Merge(start, Louder, Brighten, parallel: true);
Require(combined.Verdict == Independent && combined.After == start with { Gain = 5, Light = 6 });
Console.WriteLine($"Parallel overlay: {combined.After}");

Example(start, Intro, Talk, Replayed);
Example(start, Intro, Louder, Invariant);
Example(start with { Opening = 0 }, Intro, Louder, ReplyConflict); // a repair changes the other's No to Yes
Example(start with { Song = 4 }, Intro, Talk, ReplyConflict); // disjoint writes, one minute left
Example(start, Intro, Promise, ReplyConflict); // both fit but the singer would hear a new cue
Example(start, Louder, Louder, Replayed);       // same field, two compatible increments
Example(start, Louder, Mute, StateConflict);   // same OK replies, different final gain
Example(start, Louder, Report, ReplyConflict); // only the returned value reads gain
Example(start, Louder, Follow, StateConflict); // only the update reads gain

// Each pair succeeds in isolation. No order can keep all three promises.
Require(Studio.Merge(start, Intro, Song).Verdict == Replayed &&
    Studio.Merge(start, Talk, Song).Verdict == Replayed);
Example(Studio.Run(start, Intro).After, Talk, Song, ReplyConflict);
Console.WriteLine("All three pairs fit; the triple does not.");

CheckPairs();
if (args.Contains("--time")) Measure(start);

static void Example(State start, Command a, Command b, Verdict expected)
{
    var result = Studio.Merge(start, a, b, parallel: true);
    Require(result.Verdict == expected && result == Studio.Merge(start, a, b));
    Console.WriteLine($"{start.Opening + start.Talk + start.Song} min  {a,-8} + {b,-8} => {result.Verdict}");
}

static void CheckPairs()
{
    var commands = Enum.GetValues<Command>();
    int fast = 0, stable = 0, replayed = 0, replyConflicts = 0, stateConflicts = 0;
    for (int o = 1; o <= 8; o++)
    for (int t = 1; t + o <= 9; t++)
    for (int s = 1; s + t + o <= 10; s++)
    for (int gain = 0; gain <= 2; gain++)
    for (int light = 0; light <= 1; light++)
    foreach (var a in commands)
    foreach (var b in commands)
    {
        var start = new State(o, t, s, gain, light);
        var first = Studio.Run(start, a);
        var second = Studio.Run(start, b);
        var ab = Studio.Run(first.After, b);
        var ba = Studio.Run(second.After, a);
        bool changed = ab.Reply != second.Reply || ba.Reply != first.Reply;
        var result = Studio.Merge(start, a, b);
        if (changed || ab.After != ba.After)
        {
            Require(result == new Result(changed ? ReplyConflict : StateConflict, start));
            if (changed) replyConflicts++; else stateConflicts++;
        }
        else
        {
            Require(result.After == ab.After && result.First == first.Reply && result.Second == second.Reply);
            if (result.Verdict == Independent) fast++;
            else if (result.Verdict == Invariant) stable++;
            else { Require(result.Verdict == Replayed); replayed++; }
        }
    }
    Console.WriteLine($"Ordered pairs vs both serial orders: {fast} independent, {stable} by invariant, {replayed} replayed, " +
        $"{replyConflicts} reply conflicts, {stateConflicts} state conflicts");
}

static void Measure(State start)
{
    foreach (bool parallel in new[] { false, true })
    {
        int count = parallel ? 5_000 : 100_000;
        var times = new double[5];
        for (int trial = -1; trial < 5; trial++)
        {
            long begin = Stopwatch.GetTimestamp();
            for (int i = 0; i < count; i++)
                Require(Studio.Merge(start, Louder, Brighten, parallel).After == start with { Gain = 5, Light = 6 });
            if (trial >= 0) times[trial] = Stopwatch.GetElapsedTime(begin).TotalNanoseconds / count;
        }
        Array.Sort(times);
        Console.WriteLine($"Independent commands, Parallel.Invoke={parallel}: {times[2]:N1} ns/pair");
    }
}

static void Require(bool ok)
{
    if (!ok) throw new InvalidOperationException("Unexpected merge decision");
}
