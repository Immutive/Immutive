using DeltaMapper;
using Immutive.StructuralView;
using JetMapper;
using Mapster;
using Mapsicle.Audit;
using Mapsicle.Fluent;

namespace Competitors.Views;

internal static class SingleLine
{
    private sealed class AmountProfile : DeltaMapper.Profile
    {
        public AmountProfile() => CreateMap<InvoiceLine, Amount>()
            .ForMember(a => a.Total, o => o.MapFrom(x => x.Quantity * x.UnitPrice));
    }

    internal sealed record Method(string Name, Func<InvoiceLine, int> Read,
        Func<InvoiceLine, InvoiceLine, (int Before, int After)?> Pair);

    public static IEnumerable<Method> Cases()
    {
        yield return new(ViewCases.Baseline, x => (int)ViewCases.Amount.Read(x).Root.Children[0].Value!,
            (left, right) => ViewCases.Amount.Compare(left, right).Changes.SingleOrDefault() switch
            {
                null => null,
                { Kind: StructureChangeKind.Modified, Before.Value: int a, After.Value: int b } => (a, b),
                _ => throw new InvalidOperationException("金額以外の変更があります。")
            });

        var config = new TypeAdapterConfig();
        config.NewConfig<InvoiceLine, Amount>().Map(a => a.Total, x => x.Quantity * x.UnitPrice);
        yield return Project("Mapster", config.GetMapFunction<InvoiceLine, Amount>());
        yield return Project("Mapperly", LineMapper.Project);

        var delta = DeltaMapper.MapperConfiguration.Create(c => c.AddProfile<AmountProfile>()).CreateMapper();
        yield return new("DeltaMapper", x => delta.Map<InvoiceLine, Amount>(x).Total, (left, right) =>
        {
            // Patch は変換先を書き換えるので毎回作り直す。
            var result = delta.Patch(right, delta.Map<InvoiceLine, Amount>(left));
            if (!result.HasChanges) return null;
            return result.Changes.Single() is { PropertyName: nameof(Amount.Total), From: int a, To: int b }
                ? (a, b) : throw new InvalidOperationException("DeltaMapper");
        });

        var audit = new Mapsicle.Fluent.MapperConfiguration(c =>
            c.CreateMap<InvoiceLine, Amount>().ForMember(a => a.Total, o => o.MapFrom(x => x.Quantity * x.UnitPrice)))
            .CreateMapper();
        Amount Map(InvoiceLine line) => audit.Map<Amount>(line) ?? throw new InvalidOperationException("Mapsicle");
        yield return new("Mapsicle.Audit", x => Map(x).Total, (left, right) =>
        {
            var result = audit.MapAndDetectChanges(right, Map(left));
            if (!result.HasChanges) return null;
            return result.Changes.Single() is { PropertyName: nameof(Amount.Total), OldValue: int a, NewValue: int b }
                ? (a, b) : throw new InvalidOperationException("Mapsicle.Audit");
        });

        static Amount Build(InvoiceLine line) => line.Builder().MapTo<Amount>()
            .Set(a => a.Total, x => x.Quantity * x.UnitPrice).Create();
        yield return new("JetMapper", x => Build(x).Total, (left, right) =>
        {
            var result = DiffMapper.FindDifferences(Build(left), Build(right));
            if (!result.HasDifferences) return null;
            return result.Differences.Single() is { PropertyName: nameof(Amount.Total), SourceValue: int a, TargetValue: int b }
                ? (a, b) : throw new InvalidOperationException("JetMapper");
        });
    }

    private static Method Project(string name, Func<InvoiceLine, Amount> map) =>
        new(name, x => map(x).Total, (left, right) =>
        {
            int a = map(left).Total, b = map(right).Total;
            return a == b ? null : (a, b);
        });
}
