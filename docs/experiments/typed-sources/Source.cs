using Immutive.Invariants;
using Immutive.StructuralView.Editing;

namespace Trial;

// Short lived. Reading fields and producing diagnostics belong to a single validation pass.
internal sealed record Source(int? Value, IReadOnlyList<EditField<int>> Fields, IReadOnlyList<EditField<int>> Missing)
{
    internal static Source Fixed(int n) => new(n, [], []);
    internal static Source Read(EditField<int> field) => field.TryGetInputValue(out int value)
        ? new(value, [field], []) : new(null, [field], [field]);

    internal static Source Sum(IEnumerable<EditField<int>> operands)
    {
        List<EditField<int>> fields = [];
        List<EditField<int>>? missing = null;
        int sum = 0;
        foreach (var field in operands)
        {
            fields.Add(field);
            if (field.TryGetInputValue(out int n)) sum = checked(sum + n);
            else (missing ??= []).Add(field);
        }
        return new(missing == null ? sum : null, fields, missing is null ? [] : missing);
    }
}

internal sealed class Bound<T>(T? value, IReadOnlyList<Violation> failures,
    (string Name, Source Input)[] inputs) where T : class
{
    internal T? Value => value;
    internal IReadOnlyList<Violation> Failures => failures;
    internal IReadOnlyList<EditField<int>> Missing => [.. inputs.SelectMany(i => i.Input.Missing)];

    internal IEnumerable<EditField<int>> Sources(Violation failure)
    {
        if (!failures.Contains(failure)) throw new ArgumentException("Unknown violation");
        foreach (var member in failure.Members)
        {
            var input = inputs.Single(i => i.Name == member).Input;
            foreach (var field in input.Fields) yield return field;
        }
    }
}
