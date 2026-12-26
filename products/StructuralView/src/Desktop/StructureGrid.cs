using System.Globalization;
using Immutive.StructuralView.Inputs;
using Immutive.StructuralView.Editing;

#if WINFORMS
namespace Immutive.StructuralView.WinForms;
#else
namespace Immutive.StructuralView.Wpf;
#endif

/// <summary>Native cell selection over a keyed collection. All operations run on the UI thread.</summary>
public sealed partial class StructureGrid
{
    private StructureEditor.Entry?[][] data = [];
    private Action? detach;
    private Func<EditRange, string, PasteResult>? paste;
    private bool refreshing, committing, queued;
    private long revision;
    private long editing = -1;

    /// <summary>Create a view with independent value formatting, UI language and EditorLabels.* overrides.</summary>
    public static StructureGrid Create<T, F, V>(EditSession<T, F> session, StructureRepeat<T, V> repeat,
        Func<EditMember, EditAccess>? access = null, CultureInfo? culture = null,
        StructureLabels? labels = null, CultureInfo? language = null, EditConversions? conversions = null)
        where T : class where F : IEditFields => CreateWithGroups(session, repeat, [], access, culture, labels, language, conversions);

    /// <summary>Create a grid with grouped columns and optional UI translations.</summary>
    public static StructureGrid CreateWithGroups<T, F, V>(EditSession<T, F> session, StructureRepeat<T, V> repeat,
        IReadOnlyList<EditGroupColumn<T>> columns, Func<EditMember, EditAccess>? access = null, CultureInfo? culture = null,
        StructureLabels? labels = null, CultureInfo? language = null, EditConversions? conversions = null)
        where T : class where F : IEditFields => CreateView(session, repeat, columns, null, access, culture, labels, language, conversions);

    /// <summary>Create a grid from selected rows. Pass a row view to enable interactive headers.
    /// Click to sort, Shift-click to add a key, or use the header menu (Alt+Down in a cell).
    /// Nested groups without a summary become individually addressable leaf columns in a row view.</summary>
    public static StructureGrid CreateView<T, F, V>(EditSession<T, F> session, StructureRepeat<T, V> repeat,
        IReadOnlyList<EditGroupColumn<T>> columns, EditRowView? view,
        Func<EditMember, EditAccess>? access = null, CultureInfo? culture = null,
        StructureLabels? labels = null, CultureInfo? language = null, EditConversions? conversions = null)
        where T : class where F : IEditFields
    {
        ArgumentNullException.ThrowIfNull(session);
        var id = session.RepeatId(repeat);
        culture ??= CultureInfo.CurrentCulture;
        var grid = new StructureGrid { ui = new(language ?? culture, labels), rowView = view };
        if (view != null) grid.EnableHeaders();
        var original = session.Original;
        var formats = columns.Count == 0 ? null : columns.ToDictionary(c => c.Id,
            c => new Func<Func<string, EditCell?>, string>(c.Format));
        void Update(object? sender, EventArgs args)
        {
            // Native controls cannot rebuild their rows inside an edit-ending event.
            // 編集終了イベント中は同じ表の行を作り直せないため、次の UI 処理で再評価する。
            if (grid.InCommit && (view != null || grid.child != null))
            {
                grid.revision++;
                if (!grid.queued)
                {
                    grid.queued = true;
                    grid.AfterEdit(() =>
                    {
                        grid.queued = false;
                        if (grid.detach != null) Update(null, EventArgs.Empty);
                    });
                }
                return;
            }
            bool reset = !ReferenceEquals(original, session.Original);
            if (reset)
            {
                // Draft addresses are only unique within this snapshot.
                grid.opened = null;
                grid.CloseDetail();
                grid.CloseTable();
                original = session.Original;
            }
            var visitor = new StructureEditor.Visitor(access, culture, grid.ui, session.IsSaving, new(session.Problems), id, formats, view, conversions);
            session.Fields.Visit(visitor);
            grid.Render(visitor.Grid, reset);
        }
        Update(null, EventArgs.Empty);
        session.Changed += Update;
        if (view != null) view.Changed += Update;
        grid.detach = () =>
        {
            session.Changed -= Update;
            if (view != null) view.Changed -= Update;
        };
        grid.paste = (range, text) => session.Paste(range, text, e => e is ArgumentException);
        grid.InstallMenu();
        return grid;
    }

    private readonly Immutive.StructuralView.Inputs.DetailBaseline baseline = new();
    private EditorText ui;
    private string Title(StructureEditor.Entry group)
    {
        int count = baseline.Count(group.Address, group.Children!.Select(e => (e.Address, e.DetailState)));
        return group.Label + " · " + ui.ChangedSinceOpen + " " + count;
    }

    private string? opened;
    private StructureEditor? editor;

    /// <summary>Select the target in the current view and open its detail if necessary.</summary>
    public bool TryReveal(EditProblem problem)
    {
        ArgumentNullException.ThrowIfNull(problem);
        if (!HostEnabled || detach == null || refreshing || InCommit || Waiting) return false;
        for (int r = 0; r < data.Length; r++)
        for (int c = 0; c < data[r].Length; c++)
        {
            if (!ColumnVisible(c) || data[r][c] is not { Access.Focusable: true } entry) continue;
            if (entry.Matches(problem))
            {
                ReturnFocus(r, c);
                return true;
            }
            if (!entry.Contains(problem)) continue;
            ReturnFocus(r, c);
            if (entry.Table != null)
                return OpenTable(r, c, entry).TryReveal(problem);
            return OpenCurrentGroup()?.TryReveal(problem) == true;
        }
        return false;
    }

    /// <summary>Open the current group cell. The grid owns the returned editor.</summary>
    public StructureEditor? OpenCurrentGroup()
    {
        var (row, col) = Position();
        if (refreshing || Waiting || At(row, col) is not { Children: { } children, Access.Focusable: true } item) return null;
        if (opened == item.Address) return editor;
        // When switching rows the new selection already owns focus.
        // 別の行を開く場合は、前の詳細を閉じても選択を戻さない。
        opened = null;
        CloseDetail();
        opened = item.Address;
        editor = StructureEditor.Detail();
        editor.Render(children);
        ShowDetail(Title(item), editor);
        return editor;
    }

    private void ClosedDetail()
    {
        baseline.Clear();
        editor?.Dispose();
        editor = null;
        var address = opened;
        opened = null;
        if (address == null || refreshing || detach == null) return;
        for (int r = 0; r < data.Length; r++)
            for (int c = 0; c < data[r].Length; c++)
                if (data[r][c]?.Address == address) { ReturnFocus(r, c); return; }
    }

    private void DetachGrid()
    {
        detach?.Invoke();
        detach = null;
        CloseTable();
        containerGrid = null;
        CloseDetail();
        paste = null;
        rowView = null;
        rowKeys = [];
        data = [];
        revision++;
    }

    private void Render(StructureEditor.TableData table, bool reset = false)
    {
        // A hidden cell must never shift its neighbour into the wrong column.
        // 非表示のセルがあっても、隣の項目を別の列に移動させない。
        var rows = table.Rows;
        // Most rows are already in schema order. Align only sparse rows and keep the visitor's
        // arrays for complete rows instead of looking up every column by scanning each row.
        // 通常行は訪問時の配列を使い、非表示セルで列位置がずれた行だけを整列する。
        var slots = new Dictionary<string, int>(StringComparer.Ordinal);
        var definitions = new List<Field>();
        foreach (var row in rows)
        foreach (var entry in row)
        {
            if (!slots.TryAdd(entry.Id, definitions.Count)) continue;
            string label = rowView != null && entry.Group.Length > 0 && entry.Table == null
                ? entry.Group + "\n" + entry.Label : entry.Label;
            definitions.Add(new(entry.Id, label, entry.Table != null, entry.Children != null, entry.Cell != null,
                entry.Cell?.Unit != null));
        }
        // An empty filter must leave its controls reachable. Never retain entries or restricted labels.
        if (definitions.Count == 0 && table.Projected)
            definitions.AddRange(displayed.Where(f => rowView!.CanQuery(f.Id)));
        var fields = definitions.ToArray();
        bool columnsChanged = !fields.SequenceEqual(displayed);
        var next = new StructureEditor.Entry?[rows.Count][];
        bool rebuild = reset || columnsChanged || rows.Count != data.Length;
        for (int i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            int j = 0;
            while (j < row.Length && j < fields.Length && row[j].Id == fields[j].Id) j++;
            if (j == row.Length && j == fields.Length) next[i] = row;
            else
            {
                var aligned = next[i] = new StructureEditor.Entry?[fields.Length];
                foreach (var entry in row) aligned[slots[entry.Id]] = entry;
            }
            for (j = 0; !rebuild && j < fields.Length; j++)
                if (next[i][j]?.Address != data[i][j]?.Address) rebuild = true;
        }
        refreshing = true;
        revision++;
        try
        {
            if (rebuild && child != null) UnmountTable();
            var selection = rebuild && !reset ? CaptureSelection() : null;
            if (columnsChanged && displayed.Length != 0) CaptureLayout();
            if (columnsChanged) lastHeadings.Clear();
            displayed = fields;
            rowKeys = table.Keys;
            var previous = rebuild ? null : data;
            data = next;
            if (containerGrid != null) PrefixParentRows(table.Headings);
            DisplayRows(fields, previous, columnsChanged, table.Headings);
            if (columnsChanged && settings.Count != 0) RestoreLayout();
            if (rowView != null) RefreshHeaders();
            if (selection != null) RestoreSelection(selection);
            if (child != null)
            {
                if (TablePosition() is { } pos && At(pos.Row, pos.Col) is { Access.Focusable: true, Table: { } inner })
                {
                    child.Render(inner);
                    if (rebuild) MountTable(pos.Row, pos.Col, child);
                }
                else CloseTable();
            }
            if (opened != null)
            {
                var group = rows.SelectMany(r => r).FirstOrDefault(i => i.Address == opened);
                if (group is { Access.Focusable: true, Children: { } children })
                {
                    editor!.Render(children);
                    UpdateTitle(Title(group));
                }
                else CloseDetail();
            }
        }
        finally { refreshing = false; }
    }

    private StructureEditor.Entry? At(int row, int col) =>
        (uint)row < (uint)data.Length && (uint)col < (uint)data[row].Length ? data[row][col] : null;

    private bool Start(int row, int col)
    {
        if (refreshing || Waiting || At(row, col)?.Cell?.Access.CanEdit != true) return false;
        editing = revision;
        return true;
    }

    private void Finish(int row, int col, string text)
    {
        long start = editing;
        editing = -1;
        if (!refreshing && !Waiting && revision == start && At(row, col)?.Cell is { } cell && cell.Text != text)
        {
            committing = true;
            try { cell.Input(text); }
            finally { committing = false; }
        }
    }

    private readonly record struct GridRegion(int Top, int Left, int Bottom, int Right, int[] Order)
    {
        internal bool Matches(GridRegion other) => Top == other.Top && Left == other.Left &&
            Bottom == other.Bottom && Right == other.Right && Order.SequenceEqual(other.Order);
    }

    private GridRegion? Rectangle()
    {
        if (paste == null || refreshing || Waiting || editing >= 0) return null;
        // Clipboard coordinates follow the visible order, not the collection's insertion indices.
        var order = VisibleOrder();
        var positions = new int[displayed.Length];
        Array.Fill(positions, -1);
        for (int i = 0; i < order.Length; i++) positions[order[i]] = i;
        var selected = Selection().Where(p => p.Row >= 0 && (uint)p.Col < (uint)positions.Length && positions[p.Col] >= 0)
            .Select(p => (p.Row, Col: positions[p.Col])).ToHashSet();
        if (selected.Count == 0) return null;
        int top = selected.Min(p => p.Row), bottom = selected.Max(p => p.Row);
        int left = selected.Min(p => p.Col), right = selected.Max(p => p.Col);
        if ((long)(bottom - top + 1) * (right - left + 1) != selected.Count) return null;
        return new(top, left, bottom, right, order);
    }

    /// <summary>Copy the selected rectangle if all its cells permit copying.</summary>
    public string? CopySelection()
    {
        if (Rectangle() is not { } rect) return null;
        var output = new System.Text.StringBuilder();
        try
        {
            for (int i = rect.Top; i <= rect.Bottom; i++)
            {
                if (i != rect.Top) output.Append("\r\n");
                for (int j = rect.Left; j <= rect.Right; j++)
                {
                    if (At(i, rect.Order[j]) is not { } entry || !(entry.Cell?.Access ?? entry.DisplayAccess?.Invoke() ?? default).CanCopy)
                        return null;
                    if (j != rect.Left) output.Append('\t');
                    output.Append(ClipboardText.Encode(entry.Cell?.Text ?? entry.Text,
                        entry.TextValue || entry.Cell?.IsInvalid == true));
                }
            }
            return output.ToString();
        }
        catch (InvalidOperationException) { return null; }
    }

    /// <summary>Apply text to the selection as a single draft operation.</summary>
    public PasteResult PasteSelection(string text) =>
        Rectangle() is { } rect ? PasteAt(rect, text) : PasteResult.Shape;

    private PasteResult PasteAt(GridRegion rect, string text)
    {
        int top = rect.Top, left = rect.Left;
        if (paste == null || At(top, rect.Order[left]) == null) return PasteResult.Shape;
        // Use the source footprint once. Never tile a large selection or clip a protected column.
        // 選択範囲の左上から元の大きさで一度だけ貼り付ける。繰り返しや切り捨ては行わない。
        var inputs = ClipboardText.Decode(text, data.Length - top, rect.Order.Length - left);
        if (inputs == null || inputs.Any(row => row.Count != inputs[0].Count)) return PasteResult.Shape;
        var rows = new List<EditCell[]>();
        for (int i = 0; i < inputs.Count; i++)
        {
            var cells = new EditCell[inputs[i].Count];
            for (int j = 0; j < cells.Length; j++)
            {
                if (At(top + i, rect.Order[left + j])?.Cell is not { } cell) return PasteResult.Denied;
                cells[j] = cell;
            }
            rows.Add(cells);
        }
        return paste(new EditRange(rows), text);
    }

    private bool CanPasteHere() => Rectangle() is { } r && At(r.Top, r.Order[r.Left])?.Cell?.Access.CanEdit == true;

    private void Transfer(bool copy)
    {
        if (!TryTransfer(copy)) System.Media.SystemSounds.Beep.Play();
    }

    private bool TryTransfer(bool copy)
    {
        try
        {
            if (copy)
            {
                if (CopySelection() is not { } value) return false;
                WriteClipboard(value);
                return true;
            }
            // Reading the system clipboard may pump messages. Freeze the selection before the read.
            long before = revision;
            if (Rectangle() is not { } range) return false;
            var text = ReadClipboard();
            return text != null && before == revision && Rectangle() is { } current && range.Matches(current) &&
                PasteAt(range, text) == PasteResult.Applied;
        }
        catch (System.Runtime.InteropServices.ExternalException) { return false; } // Clipboard temporarily busy.
    }
}
