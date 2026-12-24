using System.Runtime.CompilerServices;
using Interning;

// Deliberately hostile value equality. The independent model only reads Number.
sealed class Probe(int number) : IInternable<Probe>
{
    internal int Number { get; } = number;
    public override bool Equals(object? obj) => throw new Exception("Called value equality");
    public override int GetHashCode() => throw new Exception("Called value hash");

    public static Probe Normalize(InterningContext context, Probe value)
        => context.GetOrAdd<Probe, Key>(new(value.Number, value));

    internal enum Fault { None, Hash, Match, Build, Null, Wrong }
    internal sealed class Failure : Exception;

    // Test-only fault injection and barrier. Real key comparison is pure.
    internal readonly ref struct Key(int number, Probe? existing = null,
        Fault fault = Fault.None, Barrier? building = null) : IKey<Probe>
    {
        public int Hash => fault == Fault.Hash ? throw new Failure()
            : number is >= 0 and < 100 or <= -1000 ? int.MinValue : number;

        public bool Matches(Probe value) => fault == Fault.Match ? throw new Failure()
            : value.Number == number;

        public Probe Build()
        {
            if (building is not null && !building.SignalAndWait(TimeSpan.FromSeconds(15)))
                throw new TimeoutException("Concurrent builders blocked.");
            return fault switch
            {
                Fault.Build => throw new Failure(),
                Fault.Null => null!,
                Fault.Wrong => new Probe(number + 1),
                _ => existing ?? new Probe(number)
            };
        }
    }

    internal readonly struct OtherKey : IKey<Probe>
    {
        public int Hash => int.MinValue;
        public bool Matches(Probe value) => true;
        public Probe Build() => throw new Failure();
    }
}

sealed class Pair(Probe left, Probe right) : IInternable<Pair>
{
    internal Probe Left { get; } = left;
    internal Probe Right { get; } = right;

    public static Pair Normalize(InterningContext context, Pair value)
    {
        var key = new Key(context.Intern(value.Left), context.Intern(value.Right), value);
        return context.GetOrAdd<Pair, Key>(key);
    }

    private readonly struct Key(Probe l, Probe r, Pair original) : IKey<Pair>
    {
        public int Hash => HashCode.Combine(RuntimeHelpers.GetHashCode(l), RuntimeHelpers.GetHashCode(r));
        public bool Matches(Pair value) => ReferenceEquals(l, value.Left) && ReferenceEquals(r, value.Right);
        public Pair Build() => Matches(original) ? original : new(l, r);
    }
}

class Open : IInternable<Open>
{
    public static Open Normalize(InterningContext context, Open value) => value;
}
