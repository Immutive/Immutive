using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using Interning;

namespace Samples;

// Optional probe. User-observable work belongs in preparation, never in Build.
internal sealed class Policy
{
    public bool Open { get; set; } = true;
    public decimal Surcharge { get; set; }
    public string Trace { get; private set; } = "";
    public void Record(string step) => Trace += Trace.Length == 0 ? step : "," + step;
}

[Internable]
internal sealed partial class Price : IInternable<Price>
{
    public string Code { get; }
    public decimal Amount { get; }
    public double Bias { get; }

    private Price(string code, decimal amount, double bias) => (Code, Amount, Bias) = (code, amount, bias);

    // Deliberately weak business equality.
    public override bool Equals(object? obj) => obj is Price other && Code == other.Code;
    public override int GetHashCode() => Code.GetHashCode(StringComparison.Ordinal);

    private static bool Prepare(string code, decimal amount, double bias, Policy? policy, out Key key)
    {
        policy?.Record("name");
        ArgumentNullException.ThrowIfNull(code);
        var name = code.Trim();
        policy?.Record("amount");
        var total = policy is null ? amount : amount + policy.Surcharge;
        key = new Key(name, total, bias);
        return policy?.Open != false && name.Length > 0 && total >= 0 && double.IsFinite(bias);
    }

    public static Price Create(string code, decimal amount, double bias) =>
        Prepare(code, amount, bias, null, out var key) ? key.Build() : throw new ArgumentException();

    public static bool TryCreateInterned(InterningContext context, string code, decimal amount, double bias,
        Policy? policy, [NotNullWhen(true)] out Price? value)
    {
        value = Prepare(code, amount, bias, policy, out var key) ? context.GetOrAdd<Price, Key>(key) : null;
        return value != null;
    }

    public static Price CreateInterned(InterningContext context, string code, decimal amount, double bias,
        Policy? policy = null) =>
        TryCreateInterned(context, code, amount, bias, policy, out var value) ? value : throw new ArgumentException();

    static Price IInternable<Price>.Normalize(InterningContext c, Price value) =>
        c.GetOrAdd<Price, Key>(new(value.Code, value.Amount, value.Bias, value));

    private readonly struct Key(string code, decimal amount, double bias, Price? existing = null) : IKey<Price>
    {
        public int Hash
        {
            get
            {
                Span<int> x = stackalloc int[4];
                decimal.GetBits(amount, x);
                return HashCode.Combine(code, x[0], x[1], x[2], x[3], BitConverter.DoubleToInt64Bits(bias));
            }
        }

        public bool Matches(Price value)
        {
            Span<int> x = stackalloc int[4], y = stackalloc int[4];
            decimal.GetBits(amount, x);
            decimal.GetBits(value.Amount, y);
            return code == value.Code && x.SequenceEqual(y) &&
                BitConverter.DoubleToInt64Bits(bias) == BitConverter.DoubleToInt64Bits(value.Bias);
        }

        public Price Build() => existing ?? new Price(code, amount, bias);
    }
}

[Internable]
internal sealed partial class Item : IInternable<Item>
{
    public string? Label { get; }
    public Price Cost { get; }

    private Item(string? label, Price cost) => (Label, Cost) = (label, cost);

    private static void Validate(string? label, Price cost)
    {
        ArgumentNullException.ThrowIfNull(cost);
        if (label?.Length > 64) throw new ArgumentException(nameof(label));
    }

    public static Item Create(string? label, Price cost)
    {
        Validate(label, cost);
        return new Item(label, cost);
    }

    public static Item CreateInterned(InterningContext c, string? label, Price cost)
    {
        Validate(label, cost);
        return c.GetOrAdd<Item, Key>(new(label, c.Intern(cost)));
    }

    static Item IInternable<Item>.Normalize(InterningContext c, Item value)
    {
        var cost = c.Intern(value.Cost);
        return c.GetOrAdd<Item, Key>(new(value.Label, cost, ReferenceEquals(value.Cost, cost) ? value : null));
    }

    private readonly struct Key(string? label, Price cost, Item? existing = null) : IKey<Item>
    {
        public int Hash => HashCode.Combine(label, RuntimeHelpers.GetHashCode(cost));
        public bool Matches(Item value) => label == value.Label && ReferenceEquals(cost, value.Cost);
        public Item Build() => existing ?? new Item(label, cost);
    }
}
