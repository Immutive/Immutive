using Immutive.StructuralView;
using Mapster;
using Mapsicle.Audit;
using Mapsicle.Fluent;

namespace Competitors.Views;

internal static class FourAmounts
{
    private readonly record struct Edit(string Field, int Before, int After);

    public static void Run()
    {
        var schema = StructureSchema.Define<InvoiceLine>("quote", b =>
        {
            b.Scalar(nameof(Summary.Cases), x => x.Quantity / 12);
            b.Scalar(nameof(Summary.Excess), x => Math.Max(0, x.Quantity * x.UnitPrice - 100));
            b.Scalar(nameof(Summary.PriceBand), x => x.UnitPrice / 10);
            b.Scalar(nameof(Summary.Total), x => x.Quantity * x.UnitPrice);
        });
        var config = new TypeAdapterConfig();
        config.NewConfig<InvoiceLine, Summary>()
            .Map(a => a.Cases, x => x.Quantity / 12)
            .Map(a => a.Excess, x => Math.Max(0, x.Quantity * x.UnitPrice - 100))
            .Map(a => a.PriceBand, x => x.UnitPrice / 10)
            .Map(a => a.Total, x => x.Quantity * x.UnitPrice);
        var map = config.GetMapFunction<InvoiceLine, Summary>();
        var audit = new MapperConfiguration(c => c.CreateMap<InvoiceLine, Summary>()
            .ForMember(a => a.Cases, o => o.MapFrom(x => x.Quantity / 12))
            .ForMember(a => a.Excess, o => o.MapFrom(x => Math.Max(0, x.Quantity * x.UnitPrice - 100)))
            .ForMember(a => a.PriceBand, o => o.MapFrom(x => x.UnitPrice / 10))
            .ForMember(a => a.Total, o => o.MapFrom(x => x.Quantity * x.UnitPrice))).CreateMapper();

        var before = new InvoiceLine(7, 8, 6);
        Case("none", new(7, 6, 8), []);
        Case("first", new(7, 12, 4), [new("Cases", 0, 1)]);
        Case("last", new(7, 8, 7), [new("Total", 48, 56)]);
        Case("all", new(7, 12, 15), [new("Cases", 0, 1), new("Excess", 0, 80),
            new("PriceBand", 0, 1), new("Total", 48, 180)]);

        void Case(string scenario, InvoiceLine after, Edit[] expected)
        {
            Register(ViewCases.Baseline, (a, b) => schema.Compare(a, b).HasChanges, schema.Compare,
                result => result.Changes, Decode);
            Project("Mapster", map);
            Project("Mapperly", LineMapper.Summarize);
            ChangeDetectionResult<Summary> Audit(InvoiceLine a, InvoiceLine b) =>
                audit.MapAndDetectChanges(b, audit.Map<Summary>(a) ?? throw new InvalidOperationException("Mapsicle"));
            Register("Mapsicle.Audit", (a, b) => Audit(a, b).HasChanges, Audit, result => result.Changes, Decode);

            void Project(string name, Func<InvoiceLine, Summary> project) =>
                Register(name, (a, b) => project(a) != project(b), (a, b) => Compare(project(a), project(b)),
                    list => list, edit => edit);

            void Register<T, TChange>(string method, Func<InvoiceLine, InvoiceLine, bool> any,
                Func<InvoiceLine, InvoiceLine, T> compare, Func<T, IEnumerable<TChange>> changes,
                Func<TChange, Edit> decode)
            {
                var saved = compare(before, after);
                var found = changes(saved).Select(decode).ToArray();
                var reverse = changes(compare(after, before)).Select(decode);
                int wanted = Checksum(expected, x => x);
                if (!found.OrderBy(x => x.Field, StringComparer.Ordinal).SequenceEqual(expected) ||
                    !reverse.OrderBy(x => x.Field, StringComparer.Ordinal)
                        .SequenceEqual(expected.Select(x => new Edit(x.Field, x.After, x.Before))) ||
                    any(before, after) != (expected.Length != 0) || any(after, before) != (expected.Length != 0) ||
                    Full() != wanted || Reuse() != wanted || !changes(saved).Select(decode).SequenceEqual(found) ||
                    method == ViewCases.Baseline && !found.SequenceEqual(expected))
                    throw new InvalidOperationException($"項目名または変更前後の金額が一致しません。{method} / {scenario}");

                int Full() => Checksum(changes(compare(before, after)), decode);
                int Reuse() => Checksum(changes(saved), decode);
                Bench.Measure("four-any", 1, scenario, method, () => any(before, after));
                Bench.Measure("four-full", 1, scenario, method, Full);
                Bench.Measure("four-reuse", 1, scenario, method, Reuse);
            }
        }
    }

    private static Edit Decode(StructureChange change) =>
        change is { Kind: StructureChangeKind.Modified, Before.Value: int a, After.Value: int b }
            && change.Path[0].MemberId is string field
            ? new(field, a, b) : throw new InvalidOperationException("StructuralView");

    private static Edit Decode(PropertyChange change) =>
        change is { ChangeType: ChangeType.Modified, OldValue: int a, NewValue: int b }
            ? new(change.PropertyName, a, b) : throw new InvalidOperationException("Mapsicle.Audit");

    private static List<Edit> Compare(Summary a, Summary b)
    {
        List<Edit> changes = [];
        if (a.Cases != b.Cases) changes.Add(new(nameof(a.Cases), a.Cases, b.Cases));
        if (a.Excess != b.Excess) changes.Add(new(nameof(a.Excess), a.Excess, b.Excess));
        if (a.PriceBand != b.PriceBand) changes.Add(new(nameof(a.PriceBand), a.PriceBand, b.PriceBand));
        if (a.Total != b.Total) changes.Add(new(nameof(a.Total), a.Total, b.Total));
        return changes;
    }

    // 計測前の判定は項目名と値の全組で行い、計測中は列挙した項目名と新旧値を集計する。
    private static int Checksum<T>(IEnumerable<T> changes, Func<T, Edit> decode)
    {
        int sum = 0;
        foreach (var change in changes)
        {
            var edit = decode(change);
            sum += edit.Field[0] * 31 + edit.Before * 17 + edit.After;
        }
        return sum;
    }
}
