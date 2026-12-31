using System.Collections.Immutable;
using System.Threading.Channels;

namespace Trial;

public readonly record struct Snapshot<S>(long Version, S State) where S : notnull;
public readonly record struct Receipt<S>(long Version, S State, string? Error) where S : notnull
{
    private readonly bool initialized = true;
    public bool Accepted => initialized && Error is null;
}
public readonly record struct Batch<C>(long Version, ImmutableArray<C> Commands) where C : notnull;

// One writer at a time. The receiving side takes ownership of a whole nonempty batch.
// This is an in-memory, unbounded work queue. No fan-out, durable delivery or execution here.
public sealed class Instance<S,E,C> where S : notnull where E : notnull where C : notnull
{
    private readonly Machine<S,E,C> machine;
    private readonly Lock gate = new();
    private readonly Channel<Batch<C>> outgoing = Channel.CreateUnbounded<Batch<C>>(
        new UnboundedChannelOptions { SingleWriter = true, AllowSynchronousContinuations = false });
    private Snapshot<S> current;
    private bool deciding;

    internal Instance(Machine<S,E,C> machine)
    {
        this.machine = machine;
        current = new(0, machine.Initial);
    }

    public Snapshot<S> Snapshot { get { lock (gate) return current; } }

    public Receipt<S> Handle(E input)
    {
        lock (gate)
        {
            if (deciding) throw new InvalidOperationException("A rule cannot call Handle recursively.");
            deciding = true;
            try
            {
                var before = current;
                var step = machine.Step(before.State, input);
                if (!step.Accepted) return new(before.Version, before.State, step.Error);
                long version = checked(before.Version + 1);
                // Snapshot and all writers use gate. No observable intermediate state.
                // Publishing is the linearization point of a command-producing input.
                // The channel is never completed, so TryWrite cannot fail in normal operation.
                if (!step.Commands.IsEmpty && !outgoing.Writer.TryWrite(new(version, step.Commands)))
                    throw new InvalidOperationException("Command channel unavailable");
                current = new(version, step.State);
                return new(version, step.State, null);
            }
            finally { deciding = false; }
        }
    }

    public bool TryRead(out Batch<C> batch) => outgoing.Reader.TryRead(out batch);
    public ValueTask<Batch<C>> ReadAsync(CancellationToken token = default) => outgoing.Reader.ReadAsync(token);
    public IAsyncEnumerable<Batch<C>> Commands(CancellationToken token = default) => outgoing.Reader.ReadAllAsync(token);
}
