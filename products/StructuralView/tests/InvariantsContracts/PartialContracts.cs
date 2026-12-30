#if !INVARIANTS_1_0
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using Immutive.Invariants;

namespace InvariantsContracts;

[GenerateInvariantFactory(GeneratePartial = true, GenerateRules = true)]
internal sealed partial class Allocation
{
    [Range(1, 64)] public int? Count { get; }
    public string Name { get; }
    public int Capacity { get; }
    public bool Enabled { get; }

    [Invariant(nameof(Count), Code = "RangeAttribute")]
    private static bool Nonzero(int? count) => count != 0;

    [Invariant(nameof(Name))]
    private static bool Named(string name) => name.Length > 0;

    [Invariant(nameof(Count), nameof(Capacity))]
    private static bool Fits(int? count, int capacity)
    {
        PartialContracts.Calls++;
        return count is null || count <= capacity;
    }
}

[GenerateInvariantFactory(GeneratePartial = true)]
internal sealed partial record Bounds
{
    [Range(int.MinValue, int.MaxValue)] public int __slot0 { get; }
    public int missing { get; }
    public int errors { get; }
    public int result { get; }
    public int violations { get; }

    [Invariant(nameof(missing))]
    private static bool Guard(int n) => n != 0 ? n > 0 : throw new ArithmeticException();
}

internal static class PartialContracts
{
    internal static int Calls;
    private static void Check(bool ok)
    {
        if (!ok) throw new Exception("Partial input contract");
    }

    internal static void Run()
    {
        Check(Allocation.Rules[0].DeclaredRange == (1, 64) &&
            Allocation.Rules.Skip(1).All(r => r.DeclaredRange == null));
        // Compare every presence mask, including a property no rule reads.
        foreach (var count in new int?[] { null, 0, 1, 8, 64, 65 })
        foreach (var name in new[] { null, "", "Queue" })
        for (int mask = 0; mask < 16; mask++)
        {
            var p = new Allocation.Partial();
            var missing = new List<string>();
            if ((mask & 1) != 0) p = p with { Count = count }; else missing.Add("Count");
            if ((mask & 2) != 0) p = p with { Name = name }; else missing.Add("Name");
            if ((mask & 4) != 0) p = p with { Capacity = 8 }; else missing.Add("Capacity");
            if ((mask & 8) != 0) p = p with { Enabled = default }; else missing.Add("Enabled");

            var expected = new List<string>();
            if ((mask & 1) != 0 && count is < 1 or > 64) expected.Add("RangeAttribute:Count:1");
            if ((mask & 2) != 0 && name == null) expected.Add("RequiredAttribute:Name:");
            if ((mask & 1) != 0 && count == 0) expected.Add("RangeAttribute:Count:");
            if ((mask & 2) != 0 && name == "") expected.Add("Named:Name:");
            if ((mask & 5) == 5 && count > 8) expected.Add("Fits:Count,Capacity:");
            Calls = 0;
            var (model, failures, absent) = p.Evaluate();
            Check(Calls == ((mask & 5) == 5 ? 1 : 0));
            Check(absent.SequenceEqual(missing));
            Check(failures.Select(v => $"{v.Code}:{string.Join(",", v.Members)}:{v.DeclaredRange?.Minimum}")
                .SequenceEqual(expected));
            Check((model != null) == (mask == 15 && expected.Count == 0));
            if (model != null) Check(model.Count == count && model.Name == name && !model.Enabled && model.Capacity == 8);
            Check(absent is not IList<string> { IsReadOnly: false } && failures is not IList<Violation> { IsReadOnly: false });
        }

        var first = new MeasurementRange.Partial { Lower = -1 };
        var error = first.Evaluate().Violations.Single();
        Check(error.DeclaredRange == (0, 1000) &&
            error.GetMessage(CultureInfo.GetCultureInfo("ja")) == "下限は0～1000です。" &&
            error.GetMessage(CultureInfo.GetCultureInfo("en")) == "Minimum must be between 0 and 1000.");
        Check((first with { Lower = 3, Upper = 2 }).Evaluate().Violations.Single().Code == "Ordered");
        Check((first with { Lower = 1, Upper = 2 }).Evaluate().Model is { Lower: 1, Upper: 2 });
        Check(first.Evaluate().Missing.SequenceEqual(["Upper"]));
        var bounds = new Bounds.Partial { __slot0 = int.MinValue };
        Check(bounds.Evaluate().Violations.Count == 0);
        try
        {
            (bounds with { missing = default }).Evaluate();
            throw new Exception("Explicit default must run the guard");
        }
        catch (ArithmeticException) { }
    }
}
#endif
