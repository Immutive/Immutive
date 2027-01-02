using System.Globalization;
using System.Text.Json;
using Immutive.StructuralView.Editing;

namespace Immutive.StructuralView.Blazor;

public partial class StructureEditor<T, TFields>
{
    // Recheck all current permissions, independent of the active tab, page or review mode.
    private Item[] LayoutColumns(GridLayoutTarget target)
    {
        if (!listening.Contains(target.View)) return [];
        var projection = new Projection<T, TFields>(edit, Options, prefix, Text, Culture, elements,
            ProblemText, tab, new(), false, false, null, target);
        if (target.Table == null) return [];
        return Cells(projection).Where(i => i.TableAddress == target.Table.Address)
            .OrderBy(i => i.Style.Order).DistinctBy(i => i.Member.Id).ToArray();
    }

    /// <summary>Save column layout and accepted header conditions as JSON. Returns null when this editor has no available columns for the view. Protect stored filter values like other user input.</summary>
    public string? SaveGridLayout(EditRowView view)
    {
        ArgumentNullException.ThrowIfNull(view);
        var target = new GridLayoutTarget(view);
        var columns = LayoutColumns(target);
        if (columns.Length == 0 || target.Table == null) return null;
        var layout = ColumnsFor(target.Table.Address);
        var saved = new List<GridColumn>();
        foreach (var column in layout?.Ordered(columns) ?? columns)
        {
            string id = column.Member.Id;
            if (!target.Types.TryGetValue(id, out var type)) continue;
            var position = GridColumns.CanMove(column) ? layout?.Position(column) : null;
            bool query = view.CanQuery(id);
            int sort = query ? view.SortPriority(id) : 0;
            int group = query ? view.GroupPriority(id) : 0;
            GridFilter? filter = null;
            if (query)
            {
                var values = view.FilterValues(id);
                var text = view.FilterText(id);
                if (text.Length != 0 || values.Count != 0)
                    filter = new(view.FilterCulture(id).Name, text, values.ToArray());
            }
            if (position != null || sort != 0 || group != 0 || filter != null)
                saved.Add(new(id, type, position, sort, group, filter));
        }
        return JsonSerializer.Serialize(new GridLayout(1, edit.SchemaId, target.Table.Id, saved.ToArray()),
            GridLayoutJson.Default.GridLayout);
    }

    /// <summary>Replace the grid layout and header conditions for a configured view. Return each skipped setting with its saved column ID, or a null ID for a document or table that could not be applied.</summary>
    public IReadOnlyList<(string? ColumnId, string Setting)> RestoreGridLayout(EditRowView view, string json)
    {
        ArgumentNullException.ThrowIfNull(view);
        ArgumentNullException.ThrowIfNull(json);
        GridLayout? document;
        try { document = JsonSerializer.Deserialize(json, GridLayoutJson.Default.GridLayout); }
        catch (Exception error) when (error is JsonException or ArgumentException) { return [(null, "document")]; }
        if (document is not { Version: 1 } || document.Columns.Any(c => c == null || string.IsNullOrEmpty(c.Id)))
            return [(null, "document")];
        var target = new GridLayoutTarget(view);
        var columns = LayoutColumns(target);
        if (columns.Length == 0 || target.Table == null || document.Schema != edit.SchemaId || document.Table != target.Table.Id)
            return [(null, "table")];

        var skipped = new List<(string? ColumnId, string Setting)>();
        var available = columns.ToDictionary(c => c.Member.Id);
        var positions = new List<(Item, GridPosition)>();
        var headers = new List<GridColumn>();
        foreach (var entry in document.Columns.GroupBy(c => c.Id))
        {
            var saved = entry.First();
            var id = saved.Id;
            if (entry.Count() != 1 || !available.TryGetValue(id, out var column) ||
                !target.Types.TryGetValue(id, out var type) || type != saved.Type)
            {
                skipped.Add((id, "column"));
                continue;
            }
            if (saved.Layout is { } position)
            {
                if (Options.AllowColumnLayout && GridColumns.CanMove(column) &&
                    position.Bands.SequenceEqual(column.Bands.Select(b => b.Id)))
                    positions.Add((column, position));
                else skipped.Add((id, "layout"));
            }
            if (view.CanQuery(id) && !target.Failed.Contains(id)) headers.Add(saved);
            else
            {
                if (saved.Sort != 0) skipped.Add((id, "sort"));
                if (saved.Group != 0) skipped.Add((id, "group"));
                if (saved.Filter != null) skipped.Add((id, "filter"));
            }
        }

        if (Options.AllowColumnLayout)
        {
            var restored = new GridColumns();
            restored.Restore(columns, positions, skipped);
            columnLayouts[target.Table.Address] = restored;
        }
        drag = null;
        view.RestoreHeaders(() =>
        {
            foreach (var column in headers.Where(c => c.Sort != 0).OrderBy(c => Math.Abs((long)c.Sort)))
                view.Sort(column.Id, column.Sort < 0, append: true);
            foreach (var column in headers.Where(c => c.Group != 0).OrderBy(c => c.Group))
            {
                if (column.Group > 0) view.GroupBy(column.Id, true);
                else skipped.Add((column.Id, "group"));
            }
            foreach (var column in headers)
            {
                if (column.Filter is not { } filter) continue;
                try
                {
                    if (view.RestoreFilter(column.Id, CultureInfo.GetCultureInfo(filter.Culture), filter.Text, filter.Values))
                        continue;
                }
                catch (CultureNotFoundException) { }
                skipped.Add((column.Id, "filter"));
            }
        });
        return skipped;
    }
}
