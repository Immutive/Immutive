using System.Diagnostics;
using System.Text.Json;
using Immutive.StateMachines;
using Immutive.StateMachines.Verification;
using static Trial.ReportCommand;
using static Trial.DeviceCommand;

namespace Trial;

static class Checks
{
    [Flags] enum Bits { Read = 1, Write = 2 }
    enum Alias { One, Same = One }
    internal static void Run(bool measure)
    {
        var empty = Machine.Define<int,ReportCommand,int>(0);
        var local = empty.On(EditA, _ => true, count => count+1);
        var zero = local.On(Publish, _ => true, count => count, effect: _ => 0);
        Require(!empty.Enabled(0).Any() && local.Enabled(0).SequenceEqual([EditA]));
        Require(!local.Step(0, Publish).Accepted && zero.Step(0, Publish).Effect.Value == 0);
        Require(!zero.Step(0, (ReportCommand)42).Accepted && zero.Inputs.Count == 4);
        Require(zero.Explore(2).Always(_ => true).Verdict == Verdict.Inconclusive);
        Throws<ArgumentException>(() => zero.On(EditA, _ => true, s => s));
        Throws<ArgumentException>(() => zero.On((ReportCommand)42, _ => true, s => s));
        Throws<ArgumentException>(() => Machine.Define<int,Alias,int>(0));
        Throws<ArgumentException>(() => Machine.Define<int,Bits,int>(0));
        Throws<ArgumentNullException>(() => empty.On(EditA, _ => true, s => s, null!));
        Throws<ArgumentException>(() => Intent<string>.Send(null!));
        Throws<InvalidOperationException>(() => _ = zero.Step(0, EditA).Effect.Value);
        Throws<InvalidOperationException>(() => _ = zero.Step(0, EditB).Effect);
        foreach (var intent in new[]{ Intent<string>.Local, Intent<string>.Send("draft") })
            Require(JsonSerializer.Deserialize<Intent<string>>(JsonSerializer.Serialize(intent)) == intent);

        var reports = Samples.Reports;
        var edited = Follow(reports, Approve, EditB);
        Require(!reports.Step(edited, Publish).Accepted);
        var device = Samples.Device;
        var waiting = Follow(device, Prepare, Cancel, Prepare);
        Require(!device.Step(waiting, Ready1).Accepted && !device.Step(waiting, Start).Accepted);
        Require(device.Step(Follow(device, Prepare, Cancel, Prepare, Ready2), Start).Effect.Value.Ticket == 2);
        Compare(reports, Baseline.Reports, 6, measure);
        Compare(device, Baseline.Device, 9, measure);

        // Negative control: mixing a real callback into planning issues sends during exploration.
        int sent = 0;
        var bad = Machine.Define<int,ReportCommand,int>(0)
            .On(Publish, n => n == 0, n => n + 1, effect: _ => ++sent);
        _ = bad.Enabled(0).ToArray();
        _ = bad.Explore(2);
        Require(sent == 2);
        Console.WriteLine("Impure projection: Enabled and Explore each invoked the callback (counter only).");
        Throws<ArgumentException>(() => Machine.Define<int,ReportCommand,int>(-1, n => n >= 0));
        var invalid = Machine.Define<int,ReportCommand,int>(0, n => n >= 0)
            .On(Publish, _ => true, _ => -1, effect: _ => throw new Exception("invalid target projected"));
        Require(!invalid.Step(0, Publish).Accepted && !invalid.Step(-1, Publish).Accepted);
        Require(!invalid.Enabled(0).Any());
        // A second cancellation exhausts this deliberately finite input model.
        var stuck = device.Explore(9).CanReachFromEveryState(s => s.Mode == Mode.Running);
        Require(stuck.Verdict == Verdict.Violated && stuck.Trace.SequenceEqual([Prepare, Cancel, Prepare, Cancel]));
        Console.WriteLine($"Bounded tickets exhausted: {string.Join(" -> ", stuck.Trace)}");
    }

    static S Follow<S,I,E>(Spec<S,I,E> spec, params I[] inputs)
        where S:notnull where I:struct,Enum where E:notnull
    {
        var state = spec.Initial;
        foreach (var input in inputs)
        {
            var step = spec.Step(state, input);
            Require(step.Accepted && step.Effect.Kind == IntentKind.Local);
            state = step.State;
        }
        return state;
    }

    static void Compare<S,I,E>(Spec<S,I,E> spec, StateMachine<S,I,Intent<E>> baseline, int states, bool measure)
        where S:notnull where I:struct,Enum where E:notnull
    {
        var graph = spec.Explore(states);
        var pairs = new List<(S State,I Input)>();
        var verdict = graph.EveryStep((before, input, actual) =>
        {
            pairs.Add((before, input));
            var expected = baseline.Step(before, input);
            return actual.Equals(expected) && spec.Enabled(before).Contains(input) == expected.Accepted &&
                (!expected.Accepted || spec.KindOf(input) == expected.Effect.Kind);
        });
        Require(Equals(spec.Initial, baseline.Initial) && graph.StateCount == states &&
            pairs.Count == states * spec.Inputs.Count && verdict.Verdict == Verdict.Satisfied);
        Console.WriteLine($"{typeof(S).Name}: {states} states, {pairs.Count} observations match handwritten decisions.");
        if (!measure) return;
        var cases = pairs.ToArray();
        int expectedCount = pairs.Count(pair => baseline.Step(pair.State, pair.Input).Accepted);
        foreach (var (label,machine) in new[]{ ("switch", baseline), ("spec", spec.Compile()) })
        {
            var times = new double[51];
            var bytes = new long[51];
            const int rounds = 4000;
            for (int k = -5; k < times.Length; k++)
            {
                int count = 0;
                long start = Stopwatch.GetTimestamp();
                long allocated = GC.GetAllocatedBytesForCurrentThread();
                for (int n = 0; n < rounds; n++)
                    foreach (var pair in cases)
                        if (machine.Step(pair.State, pair.Input).Accepted) count++;
                long total = GC.GetAllocatedBytesForCurrentThread() - allocated;
                var elapsed = Stopwatch.GetElapsedTime(start);
                Require(count == rounds * expectedCount);
                if (k < 0) continue;
                times[k] = elapsed.TotalNanoseconds / (cases.Length * rounds);
                bytes[k] = total;
            }
            Array.Sort(times);
            Array.Sort(bytes);
            Console.WriteLine(FormattableString.Invariant($"{typeof(S).Name} {label} p50={times[25]:F1} p95={times[48]:F1} ns/step; {bytes[25]} bytes/batch"));
        }
    }

    static void Require(bool ok) { if (!ok) throw new InvalidOperationException("Unexpected result"); }
    static void Throws<T>(Action test) where T:Exception
    {
        try { test(); }
        catch (T) { return; }
        throw new InvalidOperationException(typeof(T).Name);
    }
}
