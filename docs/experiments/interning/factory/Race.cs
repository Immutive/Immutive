using Interning;
using static Samples.Check;

namespace Samples;

// Instrumented build, separate from production-shaped factories. Two misses must
// be inside Build together. A build inside a pool lock fails the rendezvous.
internal sealed record Race(int Value)
{
    private readonly struct Key(int input, Barrier? rendezvous, bool wrong) : IKey<Race>
    {
        public int Hash => input;
        public bool Matches(Race value) => value.Value == input;
        public Race Build()
        {
            if (rendezvous != null && !rendezvous.SignalAndWait(TimeSpan.FromSeconds(10)))
                throw new TimeoutException("Concurrent miss");
            return new Race(wrong ? -1 : input);
        }
    }

    public static void Check(InterningContext c)
    {
        Throws<InvalidOperationException>(() => c.GetOrAdd<Race, Key>(new(2, null, true)));
        That(c.Inspect<Race>().Entries == 0);
        using var gate = new Barrier(2);
        Task<Race> Miss() => Task.Factory.StartNew(() => c.GetOrAdd<Race, Key>(new(2, gate, false)),
            CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        var first = Miss();
        var second = Miss();
        That(Task.WaitAll([first, second], TimeSpan.FromSeconds(15)));
        That(first.Result.Value == 2 && ReferenceEquals(first.Result, second.Result));
        That(ReferenceEquals(first.Result, c.GetOrAdd<Race, Key>(new(2, null, true))));
    }
}
