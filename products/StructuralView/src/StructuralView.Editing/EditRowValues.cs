using System.Globalization;

namespace Immutive.StructuralView.Editing;

public abstract partial class EditRowView
{
    internal const int ChoiceLimit = 100;
    internal CultureInfo FilterCulture(string id) => filters[id].Culture;

    /// <summary>Return the accepted inputs for a multiple selection. For a single condition or no filter, return an empty list and use FilterText.</summary>
    public IReadOnlyList<string?> FilterValues(string id) => filters.GetValueOrDefault(id)?.Values ?? [];

    // Compare typed values. Searching for .00 can change the label from 10 to
    // 10.00, but both represent one choice and must have one checked state.
    internal sealed class ValueSet(CultureInfo culture)
    {
        private readonly SortedSet<(object? Value, string? Text)> items =
            new(Comparer<(object? Value, string? Text)>.Create((a, b) => Compare(a.Value, b.Value, culture)));

        internal int Count => items.Count;
        internal bool Uses(CultureInfo current) => culture.Equals(current);
        internal string?[] Values() => items.Select(x => x.Text).ToArray();
        internal bool Contains(object? value) => items.Contains((value, null));
        internal void Clear() => items.Clear();
        internal void Set(object? value, string? text, bool selected)
        {
            if (!selected) items.Remove((value, null));
            else if (Count < ChoiceLimit) items.Add((value, text));
        }
    }

    internal ValueSet? StartSelection(string id)
    {
        if (!CanQuery(id)) return null;
        if (!filters.TryGetValue(id, out var filter) || !filter.Culture.Equals(culture)) return new(culture);
        if (filter.Values != null) return ReadValues(id, filter.Values);
        if (filter.Text == "null") return ReadValues(id, [null]);
        if (filter.Text.StartsWith('=')) return ReadValues(id, [filter.Text[1..]]);
        return new(culture);
    }

    private ValueSet? ReadValues(string id, IReadOnlyList<string?> inputs)
    {
        if (inputs.Count > ChoiceLimit || !CanQuery(id)) return null;
        var values = new ValueSet(culture);
        foreach (var input in inputs)
        {
            if (input == null) values.Set(null, null, true);
            else
            {
                var (ok, value) = columns![id].Read(input, culture);
                if (!ok) return null;
                values.Set(value, input, true);
            }
        }
        return values;
    }

    /// <summary>Match any of up to 100 exact values in one column. Pass null elements for missing values and an empty list to clear. A single distinct value uses FilterText. Invalid input returns false and keeps the previous condition.</summary>
    public bool FilterAny(string id, IReadOnlyList<string?> inputs)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        if (inputs.Count == 0) return Filter(id, "");
        if (ReadValues(id, inputs) is not { } parsed) return false;
        var values = parsed.Values();
        if (values.Length == 1) return Filter(id, values[0] is { } text ? "=" + text : "null");
        filters[id] = new("", parsed.Contains, culture, Array.AsReadOnly(values));
        Notify();
        return true;
    }
}
