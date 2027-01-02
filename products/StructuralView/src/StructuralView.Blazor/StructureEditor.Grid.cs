using System.Globalization;
using System.Text;
using Immutive.StructuralView.Editing;
using Microsoft.AspNetCore.Components;

namespace Immutive.StructuralView.Blazor;

public partial class StructureEditor<T, TFields>
{
    private readonly Dictionary<string, GridColumns> columnLayouts = new();
    private readonly Dictionary<(EditRowView View, string Id), string> rejectedFilters = new();
    private (GridColumns Layout, string Id)? drag;
    private ChoiceRequest? requestedValues;
    private readonly HashSet<EditRowView> listening = [];

    private void ObserveViews(IReadOnlyList<EditRowView> views)
    {
        foreach (var removed in listening.Where(v => !views.Contains(v)).ToArray())
        {
            removed.Changed -= QueryChanged;
            listening.Remove(removed);
            ClearRejected(removed);
        }
        foreach (var query in views)
            if (listening.Add(query)) query.Changed += QueryChanged;
    }

    private void QueryChanged(object? sender, EventArgs e) => _ = InvokeAsync(() =>
    {
        if (sender is not EditRowView query || !listening.Contains(query)) return;
        ResetRange();
        ClearRejected(query);
        StateHasChanged();
    });

    private void ClearRejected(EditRowView query)
    {
        if (requestedValues?.View == query) requestedValues = null;
        foreach (var key in rejectedFilters.Keys.Where(k => k.View == query).ToArray())
            rejectedFilters.Remove(key);
    }

    private string Summary(EditRowView query, Item column)
    {
        string id = column.Member.Id;
        // An empty host result retains its filters but cannot establish copy access.
        if (!query.CanQuery(id)) return "";
        int priority = query.SortPriority(id);
        string state = priority == 0 ? "" : (priority > 0 ? "↑" : "↓") + Math.Abs(priority);
        if (query.GroupPriority(id) is > 0 and var level) state += $" · {Text.GroupBy} {level}";
        if (Text.FilterSummary(query, id) is { Length: > 0 } filter)
            state += $" · {(column.Converted ? Text.FilterOriginal : Text.Filter)} {filter}";
        return state;
    }

    private GridColumns? ColumnsFor(string address)
    {
        if (!Options.AllowColumnLayout) return null;
        if (!columnLayouts.TryGetValue(address, out var layout))
            columnLayouts[address] = layout = new();
        return layout;
    }

    private void Drop(GridColumns? layout, Item[] columns, string destination)
    {
        if (layout != null && drag is { } from && from.Layout == layout)
        {
            layout.Move(columns, from.Id, destination);
            ResetRange();
        }
        drag = null;
    }

    private void HideChoices() => requestedValues = null;

    private void Browse(EditRowView view, string id)
    {
        if (Browsing(view, id) || !view.CanQuery(id)) HideChoices();
        else requestedValues = new(view, id, Selection:
            view.FilterValues(id).Count == 0 ? null : view.StartSelection(id));
    }

    private void ToggleMultiple(ChoiceRequest request)
    {
        if (requestedValues == request && request.View.CanQuery(request.Id))
            requestedValues = request with
            {
                Selection = request.Selection == null ? request.View.StartSelection(request.Id) : null
            };
    }

    private void ApplyValues(ChoiceRequest request, string browse)
    {
        if (requestedValues != request || request.Selection is not { Count: > 0 } selection ||
            !selection.Uses(Culture) || !request.View.CanQuery(request.Id)) return;
        target = browse;
        if (!request.View.FilterAny(request.Id, selection.Values())) target = null;
    }

    private static void SelectShown(EditRowView.ValueSet selection, EditRowView.ValueChoices choices)
    {
        if (selection.Count + choices.Options.Count(o => !selection.Contains(o.Value)) > EditRowView.ChoiceLimit)
            return;
        foreach (var option in choices.Options)
            selection.Set(option.Value, option.Value == null ? null : option.Expression[1..], true);
    }

    // HTML option labels collapse ASCII whitespace. Keep the search label
    // and equality expression intact and escape only the displayed option.
    private static string OptionLabel(string label)
    {
        StringBuilder? result = null;
        for (int i = 0; i < label.Length; i++)
        {
            string? token = label[i] switch
            {
                '\\' => @"\\",
                '\t' => @"\t",
                '\n' => @"\n",
                '\r' => @"\r",
                '\f' => @"\f",
                ' ' when (i > 0 && label[i - 1] == ' ') ||
                         (i + 1 < label.Length && label[i + 1] == ' ') => @"\s",
                _ => null
            };
            if (token == null) result?.Append(label[i]);
            else (result ??= new StringBuilder(label.Length).Append(label, 0, i)).Append(token);
        }
        return result?.ToString() ?? label;
    }

    private bool Browsing(EditRowView view, string id) =>
        requestedValues?.View == view && requestedValues.Id == id;

    private void SearchChoices(EditRowView view, string id, string? text)
    {
        if (Browsing(view, id) && view.CanQuery(id))
            requestedValues = requestedValues! with { Search = text ?? "" };
    }

    private void Choose(EditRowView view, EditRowView.ValueChoices choices, ChangeEventArgs args, string browse)
    {
        if (!Browsing(view, choices.Id) || !view.CanQuery(choices.Id) || requestedValues!.Search != choices.Search) return;
        if (int.TryParse(args.Value?.ToString(), NumberStyles.None, CultureInfo.InvariantCulture, out int index) &&
            (uint)index < (uint)choices.Options.Count)
        {
            target = browse;
            SetFilter(view, choices.Id, choices.Options[index].Expression);
        }
    }

    private void SetFilter(EditRowView query, string id, string value)
    {
        if (!query.Filter(id, value)) rejectedFilters[(query, id)] = value;
        else rejectedFilters.Remove((query, id));
    }

    private void ResetGrid(EditRowView query, string address)
    {
        columnLayouts.Remove(address);
        ClearRejected(query);
        query.Clear();
        ResetRange();
    }

    private static bool Collapsed(EditRowView? query, object key) =>
        query != null && query.Groups(key).Any(g => g.Collapsed);

    private static string? SortDirection(int priority) => priority switch
    {
        1 => "ascending", -1 => "descending", _ => null
    };

    private static void ToggleGroup(EditRowView query, object key, int level, object id)
    {
        var current = query.Groups(key);
        if (level < current.Count && Equals(current[level].Id, id)) query.ToggleGroup(key, level);
    }

    private void SortColumn(EditRowView query, string id, bool append)
    {
        if (!query.CanQuery(id)) return;
        int priority = query.SortPriority(id);
        query.Sort(id, priority switch { 0 => false, > 0 => true, _ => null }, append);
    }
}
