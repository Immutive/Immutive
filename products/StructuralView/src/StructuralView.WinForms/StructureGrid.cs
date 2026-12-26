using System.Drawing;
using System.Windows.Forms;

namespace Immutive.StructuralView.WinForms;

public sealed partial class StructureGrid : DataGridView
{
    private StructureGrid()
    {
        AllowUserToAddRows = AllowUserToDeleteRows = AllowUserToOrderColumns = false;
        ClipboardCopyMode = DataGridViewClipboardCopyMode.Disable;
        SelectionMode = DataGridViewSelectionMode.CellSelect;
        RowHeadersVisible = false;
        AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        Scroll += (_, _) => PlaceTable();
        ColumnWidthChanged += (_, _) => PlaceTable();
        RowHeightChanged += (_, _) => PlaceTable();
        Resize += (_, _) => PlaceTable();
        FontChanged += (_, _) => ApplyHost();
        DefaultCellStyleChanged += (_, _) => ApplyHost();
        RowsDefaultCellStyleChanged += (_, _) => ApplyHost();
        AlternatingRowsDefaultCellStyleChanged += (_, _) => ApplyHost();
        GridColorChanged += (_, _) => ApplyHost();
        BackgroundColorChanged += (_, _) => ApplyHost();
        // A native edit or host override invalidates the last rendered snapshot for that row.
        // ネイティブ編集やアプリ側の上書きがあった行は次回必ず同期する。
        void Changed(int row)
        {
            if (!refreshing && row >= 0) modifiedRows.Add(row);
        }
        CellValueChanged += (_, e) => Changed(e.RowIndex);
        CellErrorTextChanged += (_, e) => Changed(e.RowIndex);
        CellToolTipTextChanged += (_, e) => Changed(e.RowIndex);
        CellStateChanged += (_, e) =>
        {
            if (e.StateChanged == DataGridViewElementStates.ReadOnly) Changed(e.Cell.RowIndex);
        };
    }

    /// <inheritdoc/>
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            DetachGrid();
            ClearHeaderMenus();
            defaultMenu?.Dispose();
            defaultMenu = null;
        }
        base.Dispose(disposing);
    }

    private ContextMenuStrip? defaultMenu;

    private void InstallMenu()
    {
        var menu = defaultMenu = new ContextMenuStrip();
        ToolStripMenuItem Add(string id, string label, string shortcut, Action action)
        {
            var item = new ToolStripMenuItem(label, null, (_, _) => action())
                { Name = id, ShortcutKeyDisplayString = shortcut };
            menu.Items.Add(item);
            return item;
        }
        var copy = Add("Copy", ui.Copy, "Ctrl+C", () => Transfer(true));
        var pasteItem = Add("Paste", ui.Paste, "Ctrl+V", () => Transfer(false));
        if (containerGrid != null)
        {
            var restore = Add("Restore", ui.Restore, "", () => RestoreCurrent()?.Invoke());
            menu.Opening += (_, _) => restore.Enabled = RestoreCurrent() != null;
        }
        menu.Items.Add(new ToolStripSeparator());
        Add("SelectAll", ui.SelectAll, "Ctrl+A", SelectAll);
        if (rowView != null) Add("ClearGrid", ui.ClearGrid, "", () => rowView?.Clear());
        menu.Opening += (_, _) =>
        {
            copy.Enabled = CopySelection() != null;
            pasteItem.Enabled = CanPasteHere();
        };
        ApplyMenuTheme(menu);
        ContextMenuStrip = menu;
    }

    /// <inheritdoc/>
    protected override void OnCellMouseDown(DataGridViewCellMouseEventArgs e)
    {
        if (e.Button == MouseButtons.Right && e.RowIndex >= 0 && e.ColumnIndex >= 0 && !IsCurrentCellInEditMode)
        {
            var cell = Rows[e.RowIndex].Cells[e.ColumnIndex];
            if (!cell.Selected)
            {
                ClearSelection();
                CurrentCell = cell;
                cell.Selected = true;
            }
        }
        base.OnCellMouseDown(e);
    }

    private Form? detailWindow;
    private (int, int) Position() => CurrentCell is { } cell ? (cell.RowIndex, cell.ColumnIndex) : (-1, -1);
    private void ShowDetail(string title, StructureEditor control)
    {
        var window = new Form { Text = title, Width = 580, Height = 330, ShowInTaskbar = false };
        detailWindow = window;
        control.StateColors = colors;
        ApplyHost();
        control.Dock = DockStyle.Fill;
        window.Controls.Add(control);
        window.FormClosed += (_, _) => { detailWindow = null; ClosedDetail(); };
        if (FindForm() is { } owner) window.Show(owner);
        else window.Show();
    }
    private void UpdateTitle(string title)
    {
        if (detailWindow != null) detailWindow.Text = title;
    }
    private void CloseDetail() => detailWindow?.Close();
    private void ReturnFocus(int row, int col)
    {
        CurrentCell = Rows[row].Cells[col];
        Focus();
    }

    /// <inheritdoc/>
    protected override void OnCellClick(DataGridViewCellEventArgs e)
    {
        base.OnCellClick(e);
        if (e.RowIndex >= 0 && e.ColumnIndex >= 0 && Position() == (e.RowIndex, e.ColumnIndex))
            Activate();
    }

    private Panel? inlinePanel;
    private DataGridViewCell? expanded;
    private int oldHeight, oldWidth;

    private void MountTable(int row, int col, StructureGrid grid)
    {
        var title = TableTitle(row, col);
        var panel = new Panel { AccessibleName = title };
        grid.AccessibleName = title;
        grid.Dock = DockStyle.Fill;
        var close = new Button { Text = $"{title} · {ui.Close}", Dock = DockStyle.Top, AutoSize = true };
        close.Click += (_, _) => CloseTable(true);
        panel.Controls.Add(grid);
        panel.Controls.Add(close);
        oldHeight = Rows[row].Height;
        oldWidth = Columns[col].MinimumWidth;
        Rows[row].Height = Math.Max(oldHeight, LogicalToDeviceUnits(182));
        Columns[col].MinimumWidth = Math.Max(oldWidth, LogicalToDeviceUnits(288));
        expanded = Rows[row].Cells[col];
        inlinePanel = panel;
        Controls.Add(panel);
        ApplyHost();
        panel.BringToFront();
        PlaceTable();
    }

    private void PlaceTable()
    {
        if (expanded is not { RowIndex: >= 0, ColumnIndex: >= 0 } cell || inlinePanel == null) return;
        // Clip to the parent cell, including when the user scrolls it out of view.
        // 表をスクロールしたときも親セルの可視範囲内にだけ子表を表示する。
        var rect = GetCellDisplayRectangle(cell.ColumnIndex, cell.RowIndex, true);
        inlinePanel.Visible = rect.Width > 2 && rect.Height > 2;
        if (rect.Width > 2 && rect.Height > 2) inlinePanel.Bounds = System.Drawing.Rectangle.Inflate(rect, -1, -1);
    }

    private void UnmountTable()
    {
        if (inlinePanel == null || expanded == null) return;
        var cell = expanded;
        expanded = null;
        foreach (var grid in inlinePanel.Controls.OfType<StructureGrid>().ToArray()) inlinePanel.Controls.Remove(grid);
        inlinePanel.Dispose();
        inlinePanel = null;
        if (cell.OwningRow != null) cell.OwningRow.Height = oldHeight;
        if (cell.OwningColumn != null) cell.OwningColumn.MinimumWidth = oldWidth;
    }

    private void AfterEdit(Action action) => BeginInvoke(action);

    private bool rowHeadings;

    private readonly HashSet<int> modifiedRows = [];
    private bool displayComplete;

    // Compare only the rendered snapshot. Live bindings, access and diagnostics have
    // already been refreshed for every row, including those with unchanged text.
    // 表示に使う値だけを比較する。権限・診断・操作対象は全行で再評価済み。
    private static bool SameDisplay(StructureEditor.Entry? before, StructureEditor.Entry? after) =>
        before?.Text == after?.Text && before?.Access == after?.Access &&
        (before?.Cell == null) == (after?.Cell == null) &&
        before?.Original == after?.Original && before?.Error == after?.Error && before?.Warning == after?.Warning;

    private void DisplayRows(Field[] fields, StructureEditor.Entry?[][]? previousRows, bool columnsChanged, List<string?> headings)
    {
        bool rebuild = previousRows == null;
        if (!displayComplete) previousRows = null;
        displayComplete = false;
        if (rebuild)
        {
            CancelEdit();
            Rows.Clear();
            if (columnsChanged)
            {
                ClearHeaderMenus();
                Columns.Clear();
                foreach (var field in fields)
                {
                    DataGridViewColumn column = field.Summary || field.Table
                        ? new DataGridViewButtonColumn()
                        : new DataGridViewTextBoxColumn { SortMode = DataGridViewColumnSortMode.NotSortable };
                    if (rowView != null && column is DataGridViewTextBoxColumn)
                    {
                        column.HeaderCell = new SortHeader();
                        column.SortMode = DataGridViewColumnSortMode.Programmatic;
                    }
                    column.HeaderText = field.Label;
                    Columns.Add(column);
                }
                if (rowView != null) InstallHeaderMenus();
            }
            if (data.Length > 0) Rows.Add(data.Length);
            ClearSelection();
        }
        if (EditingControl is TextBox text && CurrentCell is { } current)
            text.ShortcutsEnabled = At(current.RowIndex, current.ColumnIndex)?.Cell?.Access.CanCopy == true;
        bool clearHeadings = rowHeadings && !rebuild;
        RowHeadersVisible = rowHeadings = headings.Any(h => !string.IsNullOrEmpty(h));
        if (rowHeadings)
            RowHeadersWidthSizeMode = DataGridViewRowHeadersWidthSizeMode.AutoSizeToDisplayedHeaders;
        // Revoking permission can leave the rows in the same order. Clear the native header
        // values too, even when the host or an accessibility client reveals them again.
        // 権限変更で行を作り直さないときも、非表示になった見出しの値を残さない。
        if (rowHeadings || clearHeadings)
            for (int i = 0; i < headings.Count; i++) Rows[i].HeaderCell.Value = headings[i];
        for (int i = 0; i < data.Length; i++)
        {
            var before = modifiedRows.Contains(i) ? null : previousRows?[i];
            for (int j = 0; j < fields.Length; j++)
            {
                var entry = data[i][j];
                if (before != null && SameDisplay(before[j], entry)) continue;
                var cell = Rows[i].Cells[j];
                cell.ReadOnly = entry?.Cell == null || !entry.Access.CanEdit;
                cell.Value = entry?.Text;
                cell.ToolTipText = entry?.Hint ?? "";
                cell.ErrorText = entry?.Error ?? "";
                if (!rebuild) InvalidateCell(cell);
            }
        }
        modifiedRows.Clear();
        displayComplete = true;
    }

    /// <inheritdoc/>
    protected override void OnCellBeginEdit(DataGridViewCellCancelEventArgs e)
    {
        base.OnCellBeginEdit(e);
        if (!e.Cancel) e.Cancel = !Start(e.RowIndex, e.ColumnIndex);
    }

    /// <inheritdoc/>
    protected override void OnCellEndEdit(DataGridViewCellEventArgs e)
    {
        base.OnCellEndEdit(e);
        if (refreshing || At(e.RowIndex, e.ColumnIndex) == null) { editing = -1; return; }
        var cell = Rows[e.RowIndex].Cells[e.ColumnIndex];
        Finish(e.RowIndex, e.ColumnIndex, cell.Value?.ToString() ?? "");
        if (At(e.RowIndex, e.ColumnIndex) is { } entry) cell.Value = entry.Text;
    }

    /// <inheritdoc/>
    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        // Commands from a child editor must never act on the parent selection.
        // 子表から伝播したキーで親の選択範囲を操作しない。
        if (inlinePanel?.ContainsFocus == true) return false;
        if (Ready && keyData == (Keys.Alt | Keys.Down) && HeaderTarget() is >= 0 and var index &&
            Columns[index].HeaderCell.ContextMenuStrip is { } menu)
        {
            var bounds = GetCellDisplayRectangle(index, -1, true);
            menu.Show(this, bounds.Left, bounds.Bottom);
            return true;
        }
        if (!IsCurrentCellInEditMode && keyData == Keys.Enter && Activate()) return true;
        if (!IsCurrentCellInEditMode && keyData == Keys.Escape && containerGrid != null)
        {
            containerGrid.CloseTable(true);
            return true;
        }
        if (!IsCurrentCellInEditMode && keyData is (Keys.Control | Keys.C) or (Keys.Control | Keys.V)
            or (Keys.Control | Keys.Insert) or (Keys.Shift | Keys.Insert))
        {
            Transfer(keyData is (Keys.Control | Keys.C) or (Keys.Control | Keys.Insert));
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    /// <inheritdoc/>
    protected override void OnEditingControlShowing(DataGridViewEditingControlShowingEventArgs e)
    {
        base.OnEditingControlShowing(e);
        if (e.Control is TextBox text)
            text.ShortcutsEnabled = CurrentCell is { } c && At(c.RowIndex, c.ColumnIndex)?.Access.CanCopy == true;
    }

    private IEnumerable<(int Row, int Col)> Selection() =>
        SelectedCells.Cast<DataGridViewCell>().Select(c => (c.RowIndex, c.ColumnIndex));

    private static string? ReadClipboard() => Clipboard.ContainsText() ? Clipboard.GetText() : null;
    private static void WriteClipboard(string text) => Clipboard.SetText(text);
}
