using Immutive.Invariants;
using Immutive.StructuralView.Editing;

namespace Trial;

// Short lived. Reading fields and producing diagnostics belong to a single validation pass.
// Delay packaging single-operand inputs until a diagnostic actually needs them.
internal readonly struct Source
{
    private readonly EditField<int>? operand;
    private readonly List<EditField<int>>? fields, missing;
    internal int? Value { get; }

    private Source(int? value, EditField<int>? operand = null, List<EditField<int>>? fields = null,
        List<EditField<int>>? missing = null)
    {
        Value = value;
        this.operand = operand;
        this.fields = fields;
        this.missing = missing;
    }

    internal IReadOnlyList<EditField<int>> Fields =>
        operand != null ? [operand] : fields != null ? fields : [];
    internal IReadOnlyList<EditField<int>> Missing =>
        Value.HasValue ? [] : operand != null ? [operand] : missing ?? throw new InvalidOperationException();
    internal static Source Fixed(int n) => new(n);
    internal static Source Read(EditField<int> operand) =>
        new(operand.TryGetInputValue(out int value) ? value : null, operand);

    internal static Source Sum(IEnumerable<EditField<int>> operands)
    {
        List<EditField<int>> fields = [];
        List<EditField<int>>? missing = null;
        int sum = 0;
        foreach (var operand in operands)
        {
            fields.Add(operand);
            if (operand.TryGetInputValue(out int n)) sum = checked(sum + n);
            else (missing ??= []).Add(operand);
        }
        return new(missing == null ? sum : null, fields: fields, missing: missing);
    }
}

internal readonly struct Bound<T>(T? value, IReadOnlyList<Violation> failures,
    (string Name, Source Input)[] inputs) where T : class
{
    internal T? Value => value;
    internal IReadOnlyList<Violation> Failures => failures;
    internal IReadOnlyList<EditField<int>> Missing => [.. inputs.SelectMany(i => i.Input.Missing)];

    // Index into the current result. A descriptor can be identical across calls and sessions.
    internal IEnumerable<EditField<int>> Sources(int index)
    {
        foreach (var member in failures[index].Members)
        {
            int n = 0;
            while (n < inputs.Length && inputs[n].Name != member) n++;
            if (n == inputs.Length) throw new InvalidOperationException("Unknown member");
            var fields = inputs[n].Input.Fields;
            for (int i = 0; i < fields.Count; i++) yield return fields[i];
        }
    }
}
