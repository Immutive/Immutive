using Immutive.Immutability;
using Immutive.Invariants;
using Interning;
using System.ComponentModel.DataAnnotations;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using static Samples.Check;

namespace Samples;

// The real product requires a single declaration. No modification of emitted code.
[GenerateInvariantFactory, Immutable]
internal sealed partial class Quantity : IInternable<Quantity>
{
    public string Unit { get; }
    [Range(1, 10)] public int Count { get; }

    [Invariant(nameof(Unit), nameof(Count))]
    private static bool Permitted(string unit, int count) => Rules.Permitted(unit, count);

    [Invariant(nameof(Count))]
    private static bool Even(int count) => Rules.Even(count);

    static Quantity IInternable<Quantity>.Normalize(InterningContext c, Quantity value) =>
        c.GetOrAdd<Quantity, Key>(new(value));

    private readonly struct Key(Quantity valid) : IKey<Quantity>
    {
        public int Hash => HashCode.Combine(valid.Unit, valid.Count);
        public bool Matches(Quantity value) => valid.Unit == value.Unit && valid.Count == value.Count;
        public Quantity Build() => valid;
    }

#if BYPASS
    internal static Quantity Bypass() => new Quantity("", -1);
#endif
}

#if SHAPE
[GenerateInvariantFactory]
internal sealed partial class BadShape
{
    public int Value { get; set; }
}
#endif

#if RULE
[GenerateInvariantFactory]
internal sealed partial class BadRule
{
    public int Value { get; }
    [Invariant(nameof(Value))] private static bool Wrong(string value) => false;
}
#endif

// Deliberately adversarial external state, beyond the product's pure-rule contract.
internal static class Rules
{
    internal static bool Open = true;
    internal static bool Fail;
    internal static int Calls;

    public static bool Permitted(string unit, int count)
    {
        Interlocked.Increment(ref Calls);
        if (Fail) throw new FormatException("rule");
        return Open && unit.Length > 0 && count != 4;
    }

    public static bool Even(int count) => count % 2 == 0;
}

// Alternative generator shape, simulated by hand on a distinct model.
// Never attach GenerateInvariantFactory here: that would claim a guard it doesn't have.
[Internable]
internal sealed partial class PreparedQuantity : IInternable<PreparedQuantity>
{
    public string Unit { get; }
    public int Count { get; }

    private PreparedQuantity(string unit, int count) => (Unit, Count) = (unit, count);

    public static bool TryCreateInterned(InterningContext c, string unit, int count,
        [NotNullWhen(true)] out PreparedQuantity? result, out IReadOnlyList<Violation> violations)
    {
        List<Violation>? errors = null;
        if (unit is null)
            (errors ??= []).Add(new("RequiredAttribute", ["Unit"], typeof(PreparedQuantity)));
        if (count < 1 || count > 10)
            (errors ??= []).Add(new("RangeAttribute", ["Count"], typeof(PreparedQuantity)));
        if (unit is not null && !Rules.Permitted(unit, count))
            (errors ??= []).Add(new("Permitted", ["Unit", "Count"], typeof(PreparedQuantity)));
        if (!Rules.Even(count))
            (errors ??= []).Add(new("Even", ["Count"], typeof(PreparedQuantity)));
        if (errors != null)
        {
            result = null;
            violations = errors.AsReadOnly();
            return false;
        }
        result = c.GetOrAdd<PreparedQuantity, Key>(new(unit!, count));
        violations = Array.Empty<Violation>();
        return true;
    }

    public static PreparedQuantity CreateInterned(InterningContext c, string unit, int count) =>
        TryCreateInterned(c, unit, count, out var result, out var errors) ? result : throw new InvariantException(errors);

    static PreparedQuantity IInternable<PreparedQuantity>.Normalize(InterningContext c, PreparedQuantity value) =>
        c.GetOrAdd<PreparedQuantity, Key>(new(value.Unit, value.Count, value));

    private readonly struct Key(string unit, int count, PreparedQuantity? existing = null) : IKey<PreparedQuantity>
    {
        public int Hash => HashCode.Combine(unit, count);
        public bool Matches(PreparedQuantity value) => value.Unit == unit && value.Count == count;
        public PreparedQuantity Build() => existing ?? new PreparedQuantity(unit, count);
    }
}

[Interned]
internal sealed partial class Selection : IInternable<Selection>
{
#if EXPOSE
    public Quantity Size { get; }
#else
    internal Quantity Size { get; }
#endif
    private Selection(Quantity size) => Size = size;

    public static Selection Create(string unit, int count) => Create(InterningContext.DefaultWeak, unit, count);
    public static Selection Create(InterningContext c, string unit, int count)
    {
        // A for the actual generator, B for the parent. Validation executes once per call.
        var size = c.Intern(Quantity.Create(unit, count));
        return c.GetOrAdd<Selection, Key>(new(size));
    }
    public Selection With(InterningContext c, int count) => Create(c, Size.Unit, count);
    public Selection With(int count) => With(InterningContext.DefaultWeak, count);

    static Selection IInternable<Selection>.Normalize(InterningContext c, Selection value)
    {
        var size = c.Intern(value.Size);
        return c.GetOrAdd<Selection, Key>(new(size, ReferenceEquals(size, value.Size) ? value : null));
    }

    private readonly struct Key(Quantity size, Selection? existing = null) : IKey<Selection>
    {
        public int Hash => RuntimeHelpers.GetHashCode(size);
        public bool Matches(Selection value) => ReferenceEquals(size, value.Size);
        public Selection Build() => existing ?? new Selection(size);
    }
}

// Handwritten equivalent of the extra declarations needed for the unmodified IMM analyzer.
[Immutable] internal sealed partial class Price;
[Immutable] internal sealed partial class Item;
[Immutable] internal sealed partial class PreparedQuantity;
[Immutable] internal sealed partial class Selection;

internal static class Invariants
{
    private static string Describe(IEnumerable<Violation> errors) =>
        string.Join("|", errors.Select(x => $"{x.Code}({string.Join(",", x.Members)})"));

    public static void Verify(InterningContext c)
    {
        foreach (var (unit, count, expected) in new (string?, int, string)[]
        {
            (null, -1, "RequiredAttribute(Unit)|RangeAttribute(Count)|Even(Count)"),
            ("", 11, "RangeAttribute(Count)|Permitted(Unit,Count)|Even(Count)"),
            ("kg", 0, "RangeAttribute(Count)"), ("kg", 1, "Even(Count)"), ("kg", 2, ""),
            ("kg", 4, "Permitted(Unit,Count)"), ("kg", 10, ""), ("kg", 11, "RangeAttribute(Count)|Even(Count)")
        })
        {
            var valid = expected.Length == 0;
            Rules.Calls = 0;
            That(Quantity.TryCreate(unit!, count, out var a, out var av) == valid);
            That(PreparedQuantity.TryCreateInterned(c, unit!, count, out var b, out var bv) == valid);
            That(Rules.Calls == (unit is null ? 0 : 2));
            That(Describe(av) == expected && Describe(bv) == expected);
            That((a is not null) == valid && (b is not null) == valid);
            if (valid)
            {
                That(a!.Unit == unit && a.Count == count && b!.Unit == unit && b.Count == count);
                That(ReferenceEquals(b, PreparedQuantity.CreateInterned(c, unit!, count)));
            }
            else
            {
                var x = Throws<InvariantException>(() => Quantity.Create(unit!, count));
                var y = Throws<InvariantException>(() => PreparedQuantity.CreateInterned(c, unit!, count));
                That(x.Message == y.Message && Describe(x.Violations) == expected && Describe(y.Violations) == expected);
            }
        }
        var live = Selection.Create(c, "kg", 2);
        var prepared = PreparedQuantity.CreateInterned(c, "kg", 2);
        var ordinary = Quantity.Create("kg", 2);
        That(!ordinary.Equals(live.Size) && ReferenceEquals(live.Size, c.Intern(ordinary)));
        Rules.Open = false;
        Rules.Calls = 0;
        Throws<InvariantException>(() => Selection.Create(c, "kg", 2));
        Throws<InvariantException>(() => live.With(c, 2));
        That(!PreparedQuantity.TryCreateInterned(c, "kg", 2, out var missing, out var errors));
        That(missing == null && Describe(errors) == "Permitted(Unit,Count)" && Rules.Calls == 3);
        Rules.Fail = true;
        Throws<FormatException>(() => Selection.Create(c, "kg", 2));
        Throws<FormatException>(() => PreparedQuantity.CreateInterned(c, "kg", 2));
        That(Rules.Calls == 5);
        Rules.Fail = false;
        Rules.Open = true;
        That(ReferenceEquals(prepared, PreparedQuantity.CreateInterned(c, "kg", 2)));
        That(ReferenceEquals(live, live.With(c, 10).With(c, 2)));
        That(!ReferenceEquals(live, live.With(2)));
        var automatic = Selection.Create("kg", 2);
        That(ReferenceEquals(automatic, automatic.With(10).With(2)));
        Parallel.For(0, 64, i =>
        {
            if (i % 8 == 0) c.Trim();
            That(ReferenceEquals(live, Selection.Create(c, "kg", 2)));
            That(ReferenceEquals(live, live.With(c, 2)));
        });
    }
}
