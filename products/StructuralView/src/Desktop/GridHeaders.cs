using Immutive.StructuralView.Editing;

#if WINFORMS
using HeaderMenu = System.Windows.Forms.ContextMenuStrip;
namespace Immutive.StructuralView.WinForms;
#else
using HeaderMenu = System.Windows.Controls.ContextMenu;
namespace Immutive.StructuralView.Wpf;
#endif

public sealed partial class StructureGrid
{
    private sealed record Field(string Id, string Label, bool Table, bool Summary, bool Input, bool Converted);
    private Field[] displayed = [];
    private EditRowView? rowView;
    private List<object> rowKeys = [];

    // Column slots index data and bindings. Only the native display order determines clipboard coordinates.
    // 列番号はバインド先を表し、表示矩形はネイティブの並び順から求める。
    private int[] VisibleOrder() => Enumerable.Range(0, displayed.Length)
        .Where(ColumnVisible).OrderBy(i => Columns[i].DisplayIndex).ToArray();

    // Expose visible positions, never raw keys that a policy may have hidden.
    // 親行からの表示位置を示し、非表示の可能性があるキーは見出しに転記しない。
    private void PrefixParentRows(List<string?> headings)
    {
        var ancestors = new Stack<int>();
        for (var parent = containerGrid; parent != null; parent = parent.containerGrid)
            if (parent.TablePosition() is { } position) ancestors.Push(position.Row + 1);
        string prefix = string.Join(" / ", ancestors) + " / ";
        for (int row = 0; row < headings.Count; row++) headings[row] = prefix + (row + 1);
    }

    private readonly Dictionary<string, ColumnSettings> settings = [];
    private readonly List<string> order = [];

    private void CaptureLayout()
    {
        var slots = Enumerable.Range(0, displayed.Length).OrderBy(i => Columns[i].DisplayIndex).ToArray();
        foreach (int i in slots) settings[displayed[i].Id] = SettingsFor(i);
        // Preserve the places of temporarily unavailable columns.
        var remaining = slots.Select(i => displayed[i].Id).ToHashSet();
        int next = 0;
        for (int i = 0; i < order.Count; i++)
            if (remaining.Contains(order[i])) order[i] = displayed[slots[next++]].Id;
        while (next < slots.Length) order.Add(displayed[slots[next++]].Id);
    }

    private void RestoreLayout()
    {
        // A newly permitted column keeps its schema position among columns with saved settings.
        var slots = displayed.Index().ToDictionary(pair => pair.Item.Id, pair => pair.Index);
        var previous = new Queue<string>(order.Where(slots.ContainsKey));
        for (int destination = 0; destination < displayed.Length; destination++)
        {
            string id = displayed[destination].Id;
            if (settings.ContainsKey(id)) id = previous.Dequeue();
            int index = slots[id];
            Columns[index].DisplayIndex = destination;
            if (settings.TryGetValue(id, out var value)) ApplySettings(index, value);
        }
        if (Columns.Count != 0 && VisibleOrder().Length == 0) SetVisible(0, true);
    }

    private sealed record GridSelection(string? Current, HashSet<string> Addresses);
    private GridSelection? CaptureSelection()
    {
        if (data.Length == 0) return null;
        var (row, col) = Position();
        var addresses = new HashSet<string>();
        foreach (var cell in Selection())
            if (At(cell.Row, cell.Col) is { } entry) addresses.Add(entry.Address);
        return new(At(row, col)?.Address, addresses);
    }

    private void RestoreSelection(GridSelection previous)
    {
        // Never select the shape now occupying the old indices, or silently shrink a rectangle.
        if (previous.Addresses.Count == 0 && previous.Current == null) return;
        var selected = new List<(int Row, int Col)>();
        (int Row, int Col)? current = null;
        for (int row = 0; row < data.Length; row++)
        for (int col = 0; col < displayed.Length; col++)
        {
            if (At(row, col) is not { Access.Focusable: true } item) continue;
            if (item.Address == previous.Current && ColumnVisible(col)) current = (row, col);
            if (previous.Addresses.Contains(item.Address) && ColumnVisible(col)) selected.Add((row, col));
        }
        if (selected.Count != previous.Addresses.Count) selected.Clear();
        SelectCells(current, selected);
    }

    private bool Ready => HostEnabled && rowView != null && detach != null && !refreshing && !Waiting && editing < 0;

    private string FilterLabel(Field field) => field.Converted ? ui.FilterOriginal : ui.Filter;

    private readonly Dictionary<string, string> customHeadings = [];
    private readonly Dictionary<string, string> lastHeadings = [];

    private string SortIndicator(int priority) =>
        (priority > 0 ? "↑" : "↓") + Math.Abs(priority) + " " + (priority > 0 ? ui.Ascending : ui.Descending);

    private string Heading(int index, string current)
    {
        var field = displayed[index];
        var id = field.Id;
        // A host may replace or flatten a caption using a native column property.
        // Remember the host's text separately from our own sort, group and filter indicators.
        if (lastHeadings.TryGetValue(id, out var last) && current != last)
        {
            if (current == field.Label) customHeadings.Remove(id);
            else customHeadings[id] = current;
        }
        string label = customHeadings.GetValueOrDefault(id, field.Label);
        if (rowView != null && rowView.CanQuery(id))
        {
            int priority = rowView.SortPriority(id);
            // Native accessible names use the header text. A reader may skip the arrow.
            // 矢印を発話しない読み上げでも、並びの向きと優先順位が分かるようにする。
            if (priority != 0) label += " " + SortIndicator(priority);
            if (rowView.GroupPriority(id) is > 0 and var level) label += " · " + ui.GroupBy + " " + level;
            if (ui.FilterSummary(rowView, id) is { Length: > 0 } condition) label += " · " + FilterLabel(field) + " " + condition;
        }
        return lastHeadings[id] = label;
    }

    // With no matches the current cell disappears. Keep the active filter reachable by keyboard.
    private int HeaderTarget()
    {
        int current = Position().Item2;
        if ((uint)current < (uint)displayed.Length && ColumnVisible(current)) return current;
        var visible = VisibleOrder();
        return visible.FirstOrDefault(i => ui.FilterSummary(rowView!, displayed[i].Id).Length != 0,
            visible.Length == 0 ? -1 : visible[0]);
    }

    private void CycleSort(int index, bool append)
    {
        if (!Ready || (uint)index >= (uint)displayed.Length || !CanSort(index)) return;
        var id = displayed[index].Id;
        if (!rowView!.CanQuery(id)) return;
        rowView.Sort(id, rowView.SortPriority(id) switch { 0 => false, > 0 => true, _ => null }, append);
    }

    private bool ToggleRow(int index)
    {
        if (!Ready || (uint)index >= (uint)rowKeys.Count || rowView!.Groups(rowKeys[index]).Count == 0) return false;
        rowView.ToggleGroup(rowKeys[index]);
        return true;
    }

    private void Populate(HeaderMenu menu, int index)
    {
        ApplyMenuTheme(menu);
        if (!Ready || rowView is not { } view || (uint)index >= (uint)displayed.Length) return;
        var field = displayed[index];
        var id = field.Id;
        long stamp = revision;
        bool Valid() => Ready && stamp == revision;
        void Add(string name, string label, Action run) =>
            AddCommand(menu, name, label, () => { if (Valid()) run(); });

        if (view.CanQuery(id))
        {
            if (CanSort(index))
            {
                Add("Ascending", ui.Ascending, () => view.Sort(id, false));
                Add("Descending", ui.Descending, () => view.Sort(id, true));
                Add("ThenAscending", ui.ThenBy + " · " + ui.Ascending, () => view.Sort(id, false, true));
                Add("ThenDescending", ui.ThenBy + " · " + ui.Descending, () => view.Sort(id, true, true));
                int priority = view.SortPriority(id);
                if (priority != 0)
                    Add("ClearSort", ui.ClearSort + " · " + SortIndicator(priority), () => view.Sort(id, null, true));
            }
            // Dismiss an obsolete menu without applying its input or inviting another retry.
            // 表が更新済みなら、古い条件の適用も再入力の案内もせずに閉じる。
            AddFilter(menu, FilterLabel(field), view.FilterText(id), text => !Valid() || view.Filter(id, text));
            if (ui.FilterSummary(view, id).Length > 0) Add("ClearFilter", ui.ClearFilter, () => view.Filter(id, null));
            int level = view.GroupPriority(id);
            Add("Group", level == 0 ? ui.GroupBy : ui.Ungroup, () => view.GroupBy(id, level == 0));
            int row = Position().Item1;
            if (level != 0 && (uint)row < (uint)rowKeys.Count && level <= view.Groups(rowKeys[row]).Count)
            {
                var key = rowKeys[row];
                Add("ToggleGroup", ui.ToggleGroup, () => view.ToggleGroup(key, level - 1));
            }
        }

        // Calculated fields, keys, summaries and nested tables are not input columns.
        if (CanArrange)
        {
            var visible = VisibleOrder();
            int position = Array.IndexOf(visible, index);
            if (position > 0 && MayMove(index, visible[position - 1]))
                Add("MoveLeft", ui.MoveLeft, () => Columns[index].DisplayIndex = Columns[visible[position - 1]].DisplayIndex);
            if (position >= 0 && position + 1 < visible.Length && MayMove(index, visible[position + 1]))
                Add("MoveRight", ui.MoveRight, () => Columns[index].DisplayIndex = Columns[visible[position + 1]].DisplayIndex);
            if (field.Input && visible.Length > 1)
                Add("HideColumn", ui.HideColumn, () => SetVisible(index, false));
            for (int j = 0; j < displayed.Length; j++)
            {
                int target = j;
                if (displayed[j].Input && !ColumnVisible(j))
                    Add("ShowColumn" + j, ui.ShowColumn + " · " + customHeadings.GetValueOrDefault(displayed[j].Id, displayed[j].Label), () => SetVisible(target, true));
            }
        }
        Add("ClearGrid", ui.ClearGrid, view.Clear);
    }
}
