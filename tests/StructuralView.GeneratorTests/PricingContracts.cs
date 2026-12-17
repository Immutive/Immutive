using Microsoft.CodeAnalysis;

internal static class PricingContracts
{
    private static string Client(string extra = "") => $$"""
        using System;
        using System.Linq;
        using Immutive.StructuralView;

        namespace GeneratedSample;
        [GenerateStructureSchema("plans")]
        public sealed record Plan(Service Base, Service[] Extras);
        public sealed record Service(int Price);
        [GenerateStructureSchema("prices")]
        public sealed record Prices(int Tax);

        public static class Probe
        {
            public static void Run()
            {
                var plans = Plan.StructureSchema;
                var core = Plan.StructureFields.Base.Source;
                var extras = Plan.StructureFields.Extras.Source;
                var view = Prices.StructureSchema;
                static Prices Calculate(Service item) => new(item.Price / 5);
                static Prices Fixed(Plan plan) => Calculate(plan.Base);

                var single = plans.Extend(core, view, Fixed, out var fixedPrice);
                var options = plans.Extend(extras, view, Calculate, out var extraPrice);
                var tax = Prices.StructureFields.Tax;
                var plan = new Plan(new(40), [new(15), new(35)]);
                var one = single.Select(core.Get(fixedPrice.Get(tax)));
                var many = options.Select(extras.All().Get(extraPrice.Get(tax)));
                if (one.Read(plan).Values.Single().Value is not 8 ||
                    many.Read(plan).Values.Select(v => v.Value).ToArray() is not [3, 7])
                    throw new Exception("Wrong pricing input.");

                // To combine the two branches, give the second calculation its own ID.
                // 一つの定義で両方の枝を使うには追加の ID を分ける。
                StructureField<Prices, int> fee = null!;
                var fees = StructureSchema.Define<Prices>("extra-prices",
                    b => fee = b.Scalar(nameof(Prices.Tax), p => p.Tax));
                var combined = single.Extend(extras, fees, Calculate, out var otherPrice);
                var both = combined.Select(core.Get(fixedPrice.Get(tax)),
                    extras.All().Get(otherPrice.Get(fee)));
                if (both.Read(plan).Values.Select(v => v.Value).ToArray() is not [8, 3, 7])
                    throw new Exception("Distinct extension IDs should coexist.");
                try
                {
                    single.Extend(extras, view, Calculate, out _);
                    throw new Exception("Duplicate extension ID accepted.");
                }
                catch (ArgumentException) { }

                var calculate = Calculate;
                _ = plans.ExtendAll(view, calculate, out _);
                _ = plans.ExtendAll<Service, Prices>(view, Calculate, out _);
                _ = plans.ExtendAll(view, (Service item) => Calculate(item), out _);
                _ = plans.ExtendShared(extras.Element, view, Calculate, out _);
                {{extra}}
            }
        }
        """;

    internal static void Verify(Func<string, (Compilation, GeneratorDriverRunResult)> generate, Action<string, bool> execute)
    {
        execute(Client(), true);
        var (compilation, result) = generate(Client("""
            _ = plans.Extend(core, view, Calculate, out _);
            _ = plans.Extend(extras, view, Fixed, out _);
            _ = plans.ExtendAll(view, Calculate, out _);
            """));
        var errors = compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
        if (!result.Diagnostics.IsEmpty || !errors.Select(d => d.Id).SequenceEqual(["CS1503", "CS1503", "CS0411"]) ||
            errors.Select(d => d.Location.GetLineSpan().StartLinePosition.Line).Distinct().Count() != 3)
            throw new Exception("Check the rejected method groups.\n" + string.Join("\n", result.Diagnostics.Concat(errors)));
    }
}
