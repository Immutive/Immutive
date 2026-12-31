using Immutive.Interning;

namespace Replay;

internal sealed record Case(string Name, bool Catalog, int Gap = 2, int Window = 8,
    int Epoch = Case.Versions, bool Skew = false, int Changed = Case.Width)
{
    public const int Width = 256, Versions = 24, Count = Width * Versions;
    public static readonly Case[] All =
    [
        new("price", true),
        new("priceHot", true, Skew: true),
        new("priceFar", true, Gap: 16),
        new("priceLong", true, Gap: 16, Window: 24),
        new("priceReset", true, Gap: 16, Epoch: 8),
        new("plan", false),
        new("planFew", false, Changed: 16),
        new("planFar", false, Gap: 16),
        new("planLong", false, Gap: 16, Window: 24),
        new("planReset", false, Gap: 16, Epoch: 8),
    ];

    public int Parents => Width + Changed * (Versions - 1);
    public int Children => Catalog ? Count : Width;
    public int CopiedChars => Catalog ? Count * 24 : Width * 12;
}

internal sealed class Batch(int window)
{
    public object[][] History { get; } = new object[window][];
    public object? Scope;

    public (int Parents, int Children) Distinct()
    {
        var roots = History.SelectMany(x => x).ToArray();
        var children = roots.Select(x => x is Item item ? (object)item.Price : ((Plan)x).Route);
        return (roots.Distinct(ReferenceEqualityComparer.Instance).Count(),
                children.Distinct(ReferenceEqualityComparer.Instance).Count());
    }
}

internal static class Work
{
    private static readonly string[] Text = Enumerable.Range(0, Case.Count)
        .Select(i => i.ToString("D12")).ToArray();

    private static IScope<T>? Create<T>(Arm arm, Func<IScope<T>> locked) where T : class, IInternable<T> =>
        arm switch
        {
            Arm.Off => null,
            Arm.Locked => locked(),
            Arm.Strong => new Generated<T>(InterningContext.CreateStrong()),
            Arm.Weak => new Generated<T>(InterningContext.CreateWeak()),
            _ => throw new ArgumentOutOfRangeException(nameof(arm))
        };

    public static Batch Run(Case test, Arm arm, bool verify = false) =>
        test.Catalog ? Catalogs(test, arm, verify) : Plans(test, arm, verify);

    // Preflight only. Hold every expected representative through this epoch.
    private static void Expect(Dictionary<int, object> seen, int key, object result)
    {
        if (!seen.TryAdd(key, result) && !ReferenceEquals(result, seen[key]))
            throw new InvalidOperationException("More than one live representative.");
    }

    private static Batch Catalogs(Case test, Arm arm, bool verify)
    {
        var result = new Batch(test.Window);
        IScope<Item>? scope = null;
        Dictionary<int, object>? parents = null, children = null;
        for (int step = 0; step < Case.Versions; step++)
        {
            if (step % test.Epoch == 0)
            {
                result.Scope = scope = Create<Item>(arm, static () => new Catalog());
                if (verify) { parents = new(); children = new(); }
            }
            var rows = new Item[Case.Width];
            for (int slot = 0; slot < rows.Length; slot++)
            {
                int id = (step % test.Gap) * Case.Width + slot;
                int child = test.Skew && slot < 240 ? slot % 8 : id;
                // Four representations per code. Ordinary decimal and double
                // equality would lose both scale and the sign of zero.
                int number = child / 4 + 1;
                decimal amount = (child & 1) == 0
                    ? new(number * 10, 0, 0, false, 1) : new(number * 100, 0, 0, false, 2);
                double signal = (child & 2) == 0 ? 0.0 : -0.0;
                var input = new Item(new string(Text[id].AsSpan()),
                    new Price(new string(Text[number].AsSpan()), amount, signal));
                var row = rows[slot] = scope == null ? input : scope.Normalize(input);
                if (!verify) continue;
                if (row.Label != Text[id] || row.Price.Code != Text[number] ||
                    !decimal.GetBits(row.Price.Amount).SequenceEqual(decimal.GetBits(amount)) ||
                    BitConverter.DoubleToInt64Bits(row.Price.Reading) != BitConverter.DoubleToInt64Bits(signal))
                    throw new InvalidOperationException("Price representation lost.");
                if (scope == null) continue;
                Expect(parents!, id, row);
                Expect(children!, child, row.Price);
            }
            result.History[step % test.Window] = rows;
        }
        return result;
    }

    private static Batch Plans(Case test, Arm arm, bool verify)
    {
        var result = new Batch(test.Window);
        IScope<Plan>? scope = null;
        Dictionary<int, object>? parents = null, children = null;
        Plan[] previous = [];
        for (int step = 0; step < Case.Versions; step++)
        {
            if (step % test.Epoch == 0)
            {
                result.Scope = scope = Create<Plan>(arm, static () => new Configuration());
                if (verify) { parents = new(); children = new(); }
            }
            var rows = new Plan[Case.Width];
            for (int slot = 0; slot < rows.Length; slot++)
            {
                var route = step == 0 ? new Route(new string(Text[slot].AsSpan()), slot % 2 == 0)
                                      : previous[slot].Route;
                int revision = slot < test.Changed ? step % test.Gap : 0;
                var input = step > 0 && slot >= test.Changed ? previous[slot]
                    : new Plan(slot, revision + 1, route);
                var row = rows[slot] = scope == null ? input : scope.Normalize(input);
                if (!verify) continue;
                if (row.Key != slot || row.Limit != revision + 1 || row.Route.Host != Text[slot] ||
                    row.Route.Retry != (slot % 2 == 0))
                    throw new InvalidOperationException("Route changed.");
                if (scope == null) continue;
                Expect(parents!, revision * Case.Width + slot, row);
                Expect(children!, slot, row.Route);
            }
            result.History[step % test.Window] = rows;
            previous = rows;
        }
        return result;
    }
}
