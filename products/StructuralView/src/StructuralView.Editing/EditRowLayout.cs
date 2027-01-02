using System.Globalization;

namespace Immutive.StructuralView.Editing;

public partial class EditSession<T, TFields> where T : class
{
    internal string SchemaId => schema.Id;
}

public abstract partial class EditRowView
{
    private bool restoringHeaders;

    // Apply validated header settings as one operation. A subscriber must not see a
    // partially restored filter or recalculate a total between individual columns.
    internal void RestoreHeaders(Action apply)
    {
        var previous = culture;
        restoringHeaders = true;
        try
        {
            filters.Clear();
            sorts.Clear();
            groups.Clear();
            collapsed.Clear();
            apply();
        }
        finally
        {
            culture = previous;
            restoringHeaders = false;
        }
        Notify();
    }

    internal bool RestoreFilter(string id, CultureInfo inputCulture, string expression, string?[] values)
    {
        culture = inputCulture;
        return values.Length == 0 ? expression.Length != 0 && Filter(id, expression)
            : values.Length > 1 && expression.Length == 0 && FilterAny(id, values);
    }
}
