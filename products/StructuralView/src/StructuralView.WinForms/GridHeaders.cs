using System.Windows.Forms;

namespace Immutive.StructuralView.WinForms;

public sealed partial class StructureGrid
{
    private void EnableHeaders()
    {
        AllowUserToOrderColumns = true;
        ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize;
        ColumnDisplayIndexChanged += (_, _) => PlaceTable();
    }

    private bool HostEnabled => Enabled;
    private bool CanArrange => AllowUserToOrderColumns;
    private bool MayMove(int from, int to) => Columns[from].Frozen == Columns[to].Frozen;
    private bool CanSort(int index) => Columns[index].SortMode == DataGridViewColumnSortMode.Programmatic;
    private bool ColumnVisible(int index) => Columns[index].Visible;
    private void SetVisible(int index, bool visible) => Columns[index].Visible = visible;
    private readonly record struct ColumnSettings(int Width, float Weight, bool Visible, DataGridViewCellStyle? Style);

    private ColumnSettings SettingsFor(int i)
    {
        var column = Columns[i];
        return new(column.Width, column.FillWeight, column.Visible,
            column.HasDefaultCellStyle ? new DataGridViewCellStyle(column.DefaultCellStyle) : null);
    }

    private void ApplySettings(int index, ColumnSettings value)
    {
        var column = Columns[index];
        if (column.InheritedAutoSizeMode == DataGridViewAutoSizeColumnMode.Fill) column.FillWeight = value.Weight;
        else column.Width = value.Width;
        if (value.Style != null) column.DefaultCellStyle = value.Style;
        SetVisible(index, value.Visible);
    }

    private void SelectCells((int Row, int Col)? current, List<(int Row, int Col)> selected)
    {
        CurrentCell = current is { } pos ? Rows[pos.Row].Cells[pos.Col] : null;
        ClearSelection();
        foreach (var cell in selected) Rows[cell.Row].Cells[cell.Col].Selected = true;
    }

    private void RefreshHeaders()
    {
        for (int i = 0; i < displayed.Length; i++)
        {
            string heading = Heading(i, Columns[i].HeaderText);
            if (Columns[i].HeaderText != heading) Columns[i].HeaderText = heading;
            if (Columns[i].HeaderCell is SortHeader header)
            {
                string id = displayed[i].Id;
                header.ActionText = rowView!.CanQuery(id) ? rowView.SortPriority(id) switch
                {
                    0 => ui.Ascending,
                    > 0 => ui.Descending,
                    _ => ui.ClearSort
                } : "";
            }
        }
    }

    // The native provider advertises Invoke but sorts only in Automatic mode.
    // Programmatic では既定の Invoke がソートしないため、クリックと同じ行ビューを操作する。
    private sealed class SortHeader : DataGridViewColumnHeaderCell
    {
        internal string ActionText { get; set; } = "";
        protected override AccessibleObject CreateAccessibilityInstance() => new SortAction(this);

        private sealed class SortAction(SortHeader header) : DataGridViewColumnHeaderCellAccessibleObject(header)
        {
            public override string DefaultAction => Owner is SortHeader
            {
                DataGridView: StructureGrid { Enabled: true, ColumnHeadersVisible: true, IsDisposed: false, Disposing: false },
                OwningColumn: { Visible: true, SortMode: DataGridViewColumnSortMode.Programmatic }
            } cell ? cell.ActionText : "";

            public override void DoDefaultAction()
            {
                if (Owner?.DataGridView is not StructureGrid { IsHandleCreated: true, IsDisposed: false, Disposing: false } grid)
                    return;
                if (grid.InvokeRequired)
                {
                    try { grid.BeginInvoke(DoDefaultAction); }
                    catch (InvalidOperationException) when (grid.IsDisposed || grid.Disposing || !grid.IsHandleCreated) { }
                    return;
                }
                // A queued request may outlive a permission change or a column rebuild.
                if (Owner.OwningColumn is { } column && column.HeaderCell == Owner &&
                    grid.Enabled && grid.ColumnHeadersVisible && column.Visible)
                    grid.CycleSort(column.Index, false);
            }
        }
    }

    /// <inheritdoc/>
    protected override void OnColumnHeaderMouseClick(DataGridViewCellMouseEventArgs e)
    {
        base.OnColumnHeaderMouseClick(e);
        if (e.Button == MouseButtons.Left) CycleSort(e.ColumnIndex, ModifierKeys.HasFlag(Keys.Shift));
    }

    /// <inheritdoc/>
    protected override void OnRowHeaderMouseClick(DataGridViewCellMouseEventArgs e)
    {
        base.OnRowHeaderMouseClick(e);
        if (e.Button == MouseButtons.Left) ToggleRow(e.RowIndex);
    }

    private readonly List<ContextMenuStrip> headerMenus = [];

    private void ClearHeaderMenus()
    {
        foreach (var menu in headerMenus) menu.Dispose();
        headerMenus.Clear();
    }

    private void InstallHeaderMenus()
    {
        foreach (DataGridViewColumn column in Columns)
        {
            var menu = new ContextMenuStrip();
            headerMenus.Add(menu);
            column.HeaderCell.ContextMenuStrip = menu;
            // WinForms closes a drop-down before the item's Click. Let Submit close it on success.
            // 適用時の自動終了だけを止め、条件を受理できたときに Submit から閉じる。
            bool applying = false;
            menu.ItemClicked += (_, e) => applying = e.ClickedItem?.Name == "ApplyFilter";
            menu.Closing += (_, e) =>
            {
                if (applying && e.CloseReason == ToolStripDropDownCloseReason.ItemClicked) e.Cancel = true;
                applying = false;
            };
            menu.Opening += (_, e) =>
            {
                var old = menu.Items.Cast<ToolStripItem>().ToArray();
                menu.Items.Clear();
                foreach (var item in old) item.Dispose();
                Populate(menu, column.Index);
                e.Cancel = menu.Items.Count == 0;
            };
        }
    }

    private static void AddCommand(ContextMenuStrip menu, string name, string label, Action run) =>
        menu.Items.Add(new ToolStripMenuItem(label, null, (_, _) => run()) { Name = name });

    private void AddFilter(ContextMenuStrip menu, string label, string previous, Func<string, bool> apply)
    {
        var input = new ToolStripTextBox
        {
            Name = "Filter", Text = previous, AccessibleName = label, ToolTipText = ui.FilterHelp
        };
        menu.Items.Add(input);
        var error = new ToolStripLabel(ui.InvalidFilter) { Name = "FilterError", Visible = false };
        menu.Items.Add(error);
        // Drop-downs measure non-command items by their existing bounds, even while hidden.
        // 初回のメニュー幅に、まだ非表示のエラー文もホストのフォントで含める。
        error.Size = error.GetPreferredSize(System.Drawing.Size.Empty);
        input.TextChanged += (_, _) =>
        {
            error.Visible = false;
            input.AccessibleDescription = null;
            input.ToolTipText = ui.FilterHelp;
        };
        void Submit()
        {
            if (apply(input.Text)) menu.Close();
            else
            {
                input.AccessibleDescription = input.ToolTipText = ui.InvalidFilter;
                error.Visible = true;
                input.Focus();
                input.SelectAll();
            }
        }
        input.KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Enter) return;
            e.SuppressKeyPress = true;
            Submit();
        };
        AddCommand(menu, "ApplyFilter", ui.Apply + " · " + label, Submit);
    }
}
