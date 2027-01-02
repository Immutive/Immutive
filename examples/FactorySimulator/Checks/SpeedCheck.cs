using Immutive.StructuralView;

namespace FactorySimulator;

internal static class SpeedCheck
{
    public static void Run()
    {
        var original = Factory.Sample();
        var numeric = Draft.StructureSchema;
        var rates = Draft.StructureFields.Rates;
        var withScale = EqualityComparer<decimal>.Create(
            (a, b) => a == b && a.Scale == b.Scale,
            value => HashCode.Combine(value, value.Scale));
        var precise = numeric.Transform(rates, row => row.WithComparer(rates.Speed, withScale, "speed-scale"));

        foreach (var (schema, input, changed, savedScale) in new[]
        {
            (numeric, 105.00m, true, 2),
            (numeric, 100.00m, false, 0),
            (precise, 100.00m, true, 2)
        })
        {
            var edit = schema.BeginEdit(original);
            edit.EnableHistory(1);
            edit.Fields.Rates.ByKey(1).Speed.Set(input);
            if (edit.HasChanges != changed || edit.CanUndo != changed ||
                !edit.TryBuild(out var next, out _) || Factory.Validate(next).Count != 0)
                throw new InvalidOperationException($"Unexpected edit for {input}, expected change: {changed}");

            // Reusing the numeric comparison here would skip the scale-only save.
            bool save = schema.Compare(original, next).HasChanges;
            if (save != changed || numeric.Compare(original, next).HasChanges != (input != 100m))
                throw new InvalidOperationException($"Unexpected save decision for {input}");
            var saved = save ? Documents.Import(Documents.Export(next)) : original;
            if (saved is null || Factory.Validate(saved).Count != 0 ||
                saved.Rates[0].Speed != input || saved.Rates[0].Speed.Scale != savedScale ||
                original.Rates[0].Speed != 100m || original.Rates[0].Speed.Scale != 0)
                throw new InvalidOperationException($"Expected speed {input} at scale {savedScale}");
        }
        Console.WriteLine("PASS speed edits, history and JSON with numeric and scale-sensitive comparison");
    }
}
